using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Microsoft.Playwright;

namespace Jellyfin.Plugin.Sso.E2eTests;

/// <summary>
/// A real Pocket ID v3 behind nginx for TLS, with groups, users and a public PKCE client
/// created through its admin API. Pocket ID is passkey-first; the browser signs in here
/// with a one-time access token issued by that same API, which exercises Pocket ID's real
/// OIDC discovery, authorization interaction, PKCE exchange and <c>groups</c> claim without
/// having to emulate WebAuthn. The plugin's own session bridge and group mapping are what
/// these tests are about, and the token is the same server-side session a passkey produces.
/// </summary>
internal sealed class PocketIdProvider : IRealIdentityProvider
{
    private static readonly string Image =
        TestImages.Resolve("E2E_POCKET_ID_IMAGE", "docker.io/pocketid/pocket-id:v3.4.0");

    private static readonly string ProxyImage =
        TestImages.Resolve("E2E_NGINX_IMAGE", "nginx:1.27-alpine");

    private const string StaticApiKey = "pocket-id-e2e-static-key-0123456789";
    private const string UserGroupMedia = "media";
    private const string UserGroupAdmin = "jellyfin-admins";
    private const string UserGroupKids = "kids";

    // Pocket ID needs at least 16 bytes; this fixed test value is not used outside this container.
    private static readonly string EncryptionKey = Convert.ToBase64String(
        System.Text.Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef"));

    private readonly IContainer _pocketId;
    private readonly IContainer _proxy;
    private readonly INetwork _network;
    private readonly HttpClient _api;
    private readonly Dictionary<string, string> _userIds = new(StringComparer.Ordinal);

    private PocketIdProvider(
        IContainer pocketId,
        IContainer proxy,
        INetwork network,
        HttpClient api,
        string authority)
    {
        _pocketId = pocketId;
        _proxy = proxy;
        _network = network;
        _api = api;
        Authority = authority;
    }

    public string Name => "Pocket ID";

    public string Authority { get; }

    public string ClientId => "jellyfin-e2e-client";

    public string GroupsClaim => "groups";

    /// <summary>Pocket ID releases the groups claim only when the groups scope is requested.</summary>
    public string[] Scopes => ["openid", "profile", "email", "groups"];

    /// <summary>Pocket ID puts groups in the ID token when the groups scope is granted.</summary>
    public bool GroupsFromUserInfo => false;

    public string? ServerBaseUrl => null;

    public RealIdentityUser MemberUser { get; } = new("pocketid-member", [UserGroupMedia]);

    public RealIdentityUser AdminUser { get; } = new("pocketid-admin", [UserGroupAdmin]);

    public RealIdentityUser KidUser { get; } = new("pocketid-kid", [UserGroupKids]);

    /// <summary>
    /// Any visible element from the sign-in card: Pocket ID always lands on its interaction
    /// page first, and <see cref="SignInAsync"/> completes the sign-in from there.
    /// </summary>
    public string LoginFormSelector => "main";

    public static async Task<PocketIdProvider> StartAsync(
        TestCertificate certificate, string workDirectory, string redirectUri)
    {
        var port = TestCertificate.FreePort();
        var authority = $"https://{TestCertificate.HostName}:{port}";
        var directory = Path.Combine(workDirectory, "pocket-id");
        Directory.CreateDirectory(directory);

        await File.WriteAllTextAsync(Path.Combine(directory, "nginx.conf"), NginxConf(port));

        var network = new NetworkBuilder().Build();
        await network.CreateAsync();

        var pocketId = new ContainerBuilder(Image)
            .WithNetwork(network)
            .WithNetworkAliases("pocket-id")
            // The health wait probes the published port; nginx reaches the alias internally.
            .WithPortBinding(0, 1411)
            .WithEnvironment("APP_URL", authority)
            .WithEnvironment("ENCRYPTION_KEY", EncryptionKey)
            .WithEnvironment("STATIC_API_KEY", StaticApiKey)
            .WithEnvironment("TRUST_PROXY", "true")
            // The Jellyfin under test is plain HTTP; production must use HTTPS.
            .WithEnvironment("ALLOW_INSECURE_CALLBACK_URLS", "true")
            .WithEnvironment("ANALYTICS_DISABLED", "true")
            .WithEnvironment("VERSION_CHECK_DISABLED", "true")
            .WithEnvironment("ICON_LIBRARY_URL", "disabled")
            .WithEnvironment("FIDO_MDS_URL", "disabled")
            .WithEnvironment("FIDO_CMDS_URL", "disabled")
            // Pocket ID's /healthz answers 204 No Content; Testcontainers treats only 200 as
            // success unless the accepted status is stated.
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r
                .ForPort(1411)
                .ForPath("/healthz")
                .ForStatusCode(HttpStatusCode.NoContent)))
            .Build();

        await pocketId.StartAsync();

        // Started second on purpose: nginx resolves its upstream once, at startup, and
        // exits if the name is not there yet.
        var proxy = new ContainerBuilder(ProxyImage)
            .WithNetwork(network)
            .WithPortBinding(port, port)
            .WithBindMount(Path.Combine(directory, "nginx.conf"), "/etc/nginx/nginx.conf", AccessMode.ReadOnly)
            .WithBindMount(certificate.CertificatePath, "/etc/nginx/tls.crt", AccessMode.ReadOnly)
            .WithBindMount(certificate.PrivateKeyPath, "/etc/nginx/tls.key", AccessMode.ReadOnly)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("start worker process"))
            .Build();

        await proxy.StartAsync();
        await HostNetwork.SettleAsync();

        var api = JellyfinEnvironment.TrustingClient();
        api.BaseAddress = new Uri(authority);
        api.DefaultRequestHeaders.Add("X-API-Key", StaticApiKey);
        var provider = new PocketIdProvider(pocketId, proxy, network, api, authority);
        await provider.BootstrapAsync(redirectUri);
        return provider;
    }

    /// <summary>
    /// Pocket ID's default sign-in is a passkey. The test signs in at the login-code page
    /// with a one-time access token for the user, then returns to the interaction the
    /// provider opened for Jellyfin's authorization request so the real OIDC flow resumes.
    /// </summary>
    public async Task SignInAsync(IPage page, RealIdentityUser user)
    {
        if (!_userIds.TryGetValue(user.Username, out var userId))
        {
            throw new InvalidOperationException($"Pocket ID test user '{user.Username}' does not exist.");
        }

        var current = new Uri(page.Url);
        var target = current.AbsolutePath == "/login"
            ? QueryValue(current, "redirect") ?? "/settings"
            : current.PathAndQuery;

        var token = await CreateOneTimeTokenAsync(userId);

        // The code page would otherwise ask whether to stay signed in after exchanging the
        // token, and wait for a click. A fresh context has no stored choice, so record one.
        await page.EvaluateAsync("localStorage.setItem('keep-signed-in', 'false')");

        var codeUrl = $"{Authority}/login/alternative/code"
            + $"?code={Uri.EscapeDataString(token)}"
            + $"&redirect={Uri.EscapeDataString(target)}";
        await BrowserSupport.GotoAsync(page, codeUrl);
        await page.Locator("#login-code")
            .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
        await page.Locator("form button[type='submit']").ClickAsync();
    }

    public async Task<string> DiagnosticsAsync()
    {
        var pocketId = await _pocketId.GetLogsAsync();
        var proxy = await _proxy.GetLogsAsync();
        return $"pocket-id:\n{pocketId.Stdout}\n{pocketId.Stderr}\nnginx:\n{proxy.Stderr}";
    }

    public async ValueTask DisposeAsync()
    {
        _api.Dispose();
        await _proxy.DisposeAsync();
        await _pocketId.DisposeAsync();
        await _network.DisposeAsync();
        await HostNetwork.SettleAsync();
    }

    private async Task BootstrapAsync(string redirectUri)
    {
        var groupIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in new[] { UserGroupMedia, UserGroupAdmin, UserGroupKids })
        {
            var group = await PostAsync("/api/admin/user-groups", new JsonObject
            {
                ["name"] = name,
                ["friendlyName"] = name,
            });
            groupIds[name] = RequiredString(group, "id");
        }

        await CreateUserAsync(MemberUser, groupIds);
        await CreateUserAsync(AdminUser, groupIds);
        await CreateUserAsync(KidUser, groupIds);

        await PostAsync("/api/admin/clients", new JsonObject
        {
            ["id"] = ClientId,
            ["name"] = "Jellyfin",
            ["callbackURLs"] = new JsonArray { redirectUri },
            ["isPublic"] = true,
            ["pkceEnabled"] = true,
            // A first-party household application: no consent page between Pocket ID and
            // the login Jellyfin asked for.
            ["skipConsent"] = true,
            ["tokenSigningAlg"] = "RS256",
        });
    }

    private async Task CreateUserAsync(RealIdentityUser user, Dictionary<string, string> groupIds)
    {
        var groups = new JsonArray();
        foreach (var group in user.Groups)
        {
            groups.Add(groupIds[group]);
        }

        var created = await PostAsync("/api/admin/users", new JsonObject
        {
            ["username"] = user.Username,
            ["email"] = $"{user.Username}@example.com",
            ["emailVerified"] = true,
            ["firstName"] = "Test",
            ["userGroupIds"] = groups,
        });
        _userIds[user.Username] = RequiredString(created, "id");
    }

    private async Task<string> CreateOneTimeTokenAsync(string userId)
    {
        var created = await PostAsync(
            $"/api/admin/users/{Uri.EscapeDataString(userId)}/one-time-access-token",
            new JsonObject { ["ttl"] = "15m" });
        return RequiredString(created, "token");
    }

    private async Task<JsonNode> PostAsync(string path, JsonNode body)
    {
        using var response = await _api.PostAsJsonAsync(path, body);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"Pocket ID {path} answered {(int)response.StatusCode}: {detail}");
        }

        return JsonNode.Parse(await response.Content.ReadAsStringAsync())
            ?? throw new InvalidOperationException($"Pocket ID {path} returned no JSON.");
    }

    private static string RequiredString(JsonNode node, string property)
        => node[property]?.GetValue<string>()
            ?? throw new InvalidOperationException($"Pocket ID response omitted {property}.");

    private static string? QueryValue(Uri uri, string name)
    {
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (Uri.UnescapeDataString(parts[0]) == name)
            {
                return parts.Length == 2
                    ? Uri.UnescapeDataString(parts[1].Replace('+', ' '))
                    : string.Empty;
            }
        }

        return null;
    }

    private static string NginxConf(int port) => $$"""
        events {}

        error_log /dev/stdout notice;

        http {
          server {
            listen {{port}} ssl;
            ssl_certificate     /etc/nginx/tls.crt;
            ssl_certificate_key /etc/nginx/tls.key;

            location / {
              proxy_pass http://pocket-id:1411;
              proxy_set_header Host $http_host;
              proxy_set_header X-Forwarded-Proto https;
              proxy_set_header X-Forwarded-Host $http_host;
              proxy_set_header X-Forwarded-For $remote_addr;
              proxy_set_header X-Real-IP $remote_addr;
            }
          }
        }
        """;
}

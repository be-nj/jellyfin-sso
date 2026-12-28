namespace Jellyfin.Plugin.Sso.E2eTests;

/// <summary>
/// Pocket ID v3, a passkey-first provider whose <c>groups</c> claim is released only for
/// the groups scope. The container is provisioned through its admin API; the browser logs
/// in with a one-time access token, which yields the same session a passkey does.
/// </summary>
[Collection(JellyfinCollection.Name)]
[Trait("Category", "RealIdp")]
public sealed class PocketIdTests : RealIdentityProviderTests
{
    public PocketIdTests(JellyfinEnvironment env)
        : base(env)
    {
    }

    internal override async Task<IRealIdentityProvider> StartProviderAsync(JellyfinEnvironment env)
        => await PocketIdProvider.StartAsync(
            env.Certificate, env.WorkDirectory, $"{env.BaseUrl}/sso/oidc/callback/{ProviderId}");
}

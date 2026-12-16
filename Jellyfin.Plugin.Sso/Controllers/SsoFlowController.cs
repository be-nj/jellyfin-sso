using Duende.IdentityModel.Client;
using Jellyfin.Plugin.Sso.Configuration;
using Jellyfin.Plugin.Sso.Oidc;
using Jellyfin.Plugin.Sso.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Sso.Controllers;

/// <summary>
/// A controller that can send a browser to an identity provider.
///
/// Two of them do: a login and a self-service link are the same request at the provider
/// and differ only in what the plugin writes into the state it keeps. So the request
/// itself is built in one place, and what the two endpoints do with the failures — which
/// are worded for different readers — stays with each of them.
/// </summary>
public abstract class SsoFlowController : SsoControllerBase
{
    private readonly PendingStateStore _states;

    private protected SsoFlowController(PendingStateStore states, OidcClientFactory oidc)
    {
        _states = states;
        Oidc = oidc;
    }

    private protected OidcClientFactory Oidc { get; }

    /// <summary>What a flow answers when there is no usable public address.</summary>
    private protected const string NoPublicAddressMessage =
        "Single sign-on is not set up completely: an administrator has to enter the address "
        + "people open Jellyfin at under Public address in the SSO settings. No login can "
        + "start until then.";

    /// <summary>
    /// The refusal when a flow would have to build its redirect URI from the request, or
    /// null when it may start.
    ///
    /// The redirect URI is where the provider delivers the code. Without a public address
    /// it can only come from the request's <c>Host</c> and <c>X-Forwarded-*</c> headers,
    /// which whoever sends the request writes: a login started with a forged host hands a
    /// victim an authorize URL that asks the provider to send their code to that host. A
    /// provider that matches redirect URIs exactly refuses it, one with a wildcard or a
    /// lenient match does not, and nothing on this side could tell the two apart. So no
    /// address, no login.
    /// </summary>
    private protected IActionResult? RefuseWithoutPublicAddress(ILogger logger)
    {
        if (!At.PublicAddressMissing && !At.PublicAddressInvalid)
            return null;

        logger.LogWarning(
            "SSO: refused to start a login because no valid public address is configured. "
            + "Set Public address in the plugin settings to the address people open Jellyfin at.");
        return PlainText.ServerError(NoPublicAddressMessage);
    }

    /// <summary>
    /// Issues the state for a new flow and builds the provider's authorize URL for it.
    /// Throws <see cref="PendingStateStore.TooManyPendingLoginsException"/> when the store
    /// is full, and <see cref="InvalidOperationException"/> when the provider cannot be
    /// reached or is configured wrongly — or when there is no public address to build the
    /// redirect URI from, which callers check first with
    /// <see cref="RefuseWithoutPublicAddress"/>.
    /// </summary>
    private protected async Task<string> AuthorizeUrlAsync(
        ProviderConfig provider,
        CancellationToken ct,
        string? quickConnectCode = null,
        Guid? linkUserId = null)
    {
        // Never from the request's headers; see RefuseWithoutPublicAddress.
        if (At.PublicAddressMissing || At.PublicAddressInvalid)
            throw new InvalidOperationException(NoPublicAddressMessage);

        var redirectUri = At.CallbackUri(provider.Id);

        // The state travels through the provider and back, so it is not proof of who
        // started the login — anyone can hold one and hand it to somebody else. The cookie
        // is: it goes to this browser and comes back only from this browser.
        var browserId = PendingStateStore.BrowserId(Cookies.Value(SsoCookies.PendingLogin));
        Cookies.RememberPendingLogin(browserId);

        var (state, pending) = _states.Issue(
            provider.Id, redirectUri, browserId, quickConnectCode, linkUserId);

        var disco = await Oidc.GetDiscoveryDocumentAsync(provider, ct).ConfigureAwait(false);

        return new RequestUrl(OidcClientFactory.NavigableAuthorizeEndpoint(disco.AuthorizeEndpoint
            ?? throw new InvalidOperationException("Discovery document has no authorize endpoint.")).AbsoluteUri)
            .CreateAuthorizeUrl(
                clientId: provider.ClientId,
                responseType: "code",
                scope: string.Join(' ', provider.EffectiveScopes()),
                redirectUri: redirectUri,
                state: state,
                nonce: pending.Nonce,
                codeChallenge: PendingStateStore.CodeChallenge(pending.CodeVerifier),
                codeChallengeMethod: "S256");
    }

    /// <summary>The state this browser started, consumed, or null when it does not match.</summary>
    private protected PendingStateStore.PendingState? ConsumePendingLogin(string state)
        => _states.Consume(state, Cookies.Value(SsoCookies.PendingLogin));
}

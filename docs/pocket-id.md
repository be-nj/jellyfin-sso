# Pocket ID setup

[Documentation index](README.md) · [README](../README.md)

Written against Pocket ID 3.4. Pocket ID is a passkey-first OIDC provider: the browser
signs in with a passkey, and **Administration → OIDC Clients** holds the application.

1. **Groups**: **Administration → User Groups → Add group**. Make one group per level of
   access, for example `media` and `jellyfin-admins` (a group name must be at least two
   characters).
2. **Client**: **Administration → OIDC Clients → Add OIDC Client**:
   - *Name*: `Jellyfin`
   - *Callback URL*: the redirect URI the plugin's provider card printed,
     `https://<your-jellyfin>/sso/oidc/callback/<providerId>`
   - *Is public*: on; *PKCE*: on (Pocket ID enables it for public clients). The plugin
     sends no client secret, so there is nothing to copy into its configuration.
   - *Back-channel logout URL* (optional but recommended): the URL the provider card
     prints, `https://<your-jellyfin>/sso/oidc/backchannel-logout/<providerId>`. Pocket
     ID posts a signed logout token there when the user's Pocket ID session ends or loses
     access to the client, and the plugin ends the Jellyfin session. Plain HTTP is accepted
     only for confidential clients; use HTTPS.
   - *Access*: add the groups that may use Jellyfin under **Allowed user groups**. An
     account outside them is refused at Pocket ID before the plugin sees it.
3. **Provider card** in Jellyfin:
   - *Issuer URL*: Pocket ID's base URL, `https://<your-pocket-id>`.
   - *Client ID*: the client's ID from the **OIDC Clients** list.
   - *Scopes*: `openid profile email groups`. Pocket ID releases the `groups` claim only
     when the groups scope is requested; the default scopes alone carry no groups.
   - *Groups claim name*: `groups`, *Fetch groups from userinfo endpoint*: off (Pocket ID
     puts the groups in the ID token).
   - *Create an account at first login*: on when the client is restricted to the household
     groups; off if you prefer to link every account by hand.
   - *Enabled*: on, **Save**. No restart.

Who may use Jellyfin is decided in two independent places: the client's *Allowed user
groups* in Pocket ID, and the plugin's *Refuse logins that match no mapping*. Keep both on
for a closed household.

Native clients cannot show a passkey prompt. Use Quick Connect through the plugin's own
approval page: the TV shows a six-character code, a phone opens
`https://<your-jellyfin>/sso/oidc/start/qc`, signs in with Pocket ID, enters the code and
approves it. Turning on *Type the Quick Connect code in* on the plugin's **Providers** tab
makes that page ask for the code instead of carrying it in the link.

Keep one Jellyfin administrator with a local password and leave it unlinked, so a Pocket ID
outage does not lock everyone out. Pocket ID subjects are opaque and stable, so Jellyfin
links are keyed by the subject and survive username changes in Pocket ID.

**Tested in CI** against Pocket ID 3.4.0 (`docker.io/pocketid/pocket-id:v3.4.0`), using
its one-time access-token login so the real discovery, authorization interaction, PKCE
exchange and groups claim are exercised without a WebAuthn emulator.

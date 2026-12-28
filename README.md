<div align="center">

<img src="docs/img/stack.svg" alt="Authentik, Keycloak and Authelia sign users in to Jellyfin" width="560">

# Jellyfin SSO Authentication

**Log in to Jellyfin with the account you already have — and let your identity provider's
groups decide who sees which libraries.**

[![Tests](https://github.com/be-nj/jellyfin-sso/actions/workflows/test.yml/badge.svg)](https://github.com/be-nj/jellyfin-sso/actions/workflows/test.yml)
[![Release](https://img.shields.io/github/v/release/be-nj/jellyfin-sso?logo=github&color=success)](https://github.com/be-nj/jellyfin-sso/releases)
[![Jellyfin](https://img.shields.io/badge/Jellyfin-12.0%2B-00A4DC?logo=jellyfin&logoColor=white)](https://jellyfin.org)
[![License](https://img.shields.io/github/license/be-nj/jellyfin-sso?color=blue)](LICENSE)

[Install](#install) · [Set it up](#set-it-up) · [Documentation](docs/README.md) ·
[Troubleshooting](docs/troubleshooting.md)

</div>

---

OpenID Connect single sign-on for Jellyfin — for households already running
[Authentik](docs/authentik.md), [Keycloak](docs/keycloak.md),
[Authelia](docs/authelia.md) or [Pocket ID](docs/pocket-id.md).

- **Sign in through your provider.** Authorization code with PKCE. A public client
  stores no secret; a confidential one reads its secret from an environment variable or
  a file, never from the plugin's configuration.
- **Groups decide access** — libraries, Live TV, downloads, deletion, collections,
  subtitles, lyrics, parental rating, admin — reapplied on every SSO login, except for
  the accounts you exclude from the sync and for a provider you tell to leave permissions
  alone because it sends no groups.
- **Accounts created at first login** where you switch that on for a provider, existing
  ones [linked explicitly](docs/linking.md) — or no account at all, if you ask the plugin
  to refuse logins that match no group.
- **Phones and TVs** via Jellyfin's [Quick Connect](docs/clients.md).
- **Profile pictures from the provider**, if you want them — off by default, because an
  avatar somebody chose here is theirs.
- **Several providers at once**, each with its own login button — plain, or painted in
  the provider's colour.
- **Optional single logout** that ends the provider's session too, and **back-channel
  logout** so a session ended at the provider ends in Jellyfin as well.
- **Lockout guards** — the last administrator is never demoted.
- **A limit on the anonymous endpoints**, so the parts of a login that cannot ask for a
  token are not free to hammer.

## What it looks like

<div align="center">

<img src="docs/img/login-flow.gif" alt="Two logins: Jellyfin's login page, the button, Authentik's form, a home screen with Parents and Family — then a sign-out and a second account that sees Kids and Family instead" width="680">

</div>

Two accounts on one server: the first opens Parents and Family, the second Kids and
Family. Not a mock-up — a test run against a real Authentik in a container, recorded by
`make demo`, which fails if any step of either login does not happen.
[Sharper](docs/img/login-flow.mp4) · the same login through
**[Keycloak](docs/img/login-flow-keycloak.gif)** ([mp4](docs/img/login-flow-keycloak.mp4))
and **[Authelia](docs/img/login-flow-authelia.gif)** ([mp4](docs/img/login-flow-authelia.mp4)).

## How it is tested

Against real software wherever it can be. The unit tests stand in for Jellyfin's own
services with substitutes, and the account writes run against a real SQLite database
with Jellyfin's schema; everything from the end-to-end tier down is a real server. Every
pull request and every push to `main` runs the first four rows; a change that touches
only Markdown skips the heavy ones.

| | |
|---|---|
| **966 unit tests** | Token validation, permissions, lockout guards, revocation races, account writes, markup, the served pages |
| **247 end-to-end tests** | Throwaway Jellyfin container, an OIDC provider built for the suite, real browser — 34 of them check the harness's own reading of a browser console, of the host's network, of a failed image pull and of the browser's address, and need none of that |
| **Every Jellyfin 12.x** | The same build against the oldest server the catalog offers it to and the two newest, on every pull request — and against every 12.x there is in the weekly run |
| **19 real-provider logins** | Authentik, Keycloak, Authelia and Pocket ID, through their own forms — including the misconfigurations their guides warn about |
| **Mutation testing** | Weekly. Stryker breaks the code to see whether the tests notice: 69 % in the last run, floor 65 % — over the files the unit suite can reach, which is most of the plugin but not the controllers |
| **CodeQL** | Every alert fixed, or dismissed with a written reason |
| **OIDC conformance** | The OpenID Foundation suite, run by hand against a real server, the suite playing the provider: 36 modules of the login and back-channel logout plans ([the first run](docs/reviews/2026-11-06-oidc-conformance.md)), run again on 11 November with three cold-cache discovery checks ([the rerun](docs/reviews/2026-11-10-code-security-review.md#oidc-conformance-rerun)). By hand, so not on every change |
| **Weekly upstream run** | The same tests again, against the newest Jellyfin and the newest Authentik, Keycloak, Authelia and Pocket ID |

That provider is a provider, not a stub: discovery document, JWKS, authorization code
with PKCE, token and userinfo endpoints, RSA-signed tokens, HTTPS with a certificate the
container has to trust. Everything the plugin touches is the real protocol — a wrong
signature fails there exactly as it fails against Keycloak. Two things it does not have:
it is this repository's own code rather than somebody else's product, and it never
authenticates anybody. There is no login form and no user directory; `/authorize`
redirects straight back with a code for whichever identity the test named, which is what
keeps the end-to-end tests fast and deterministic. Logging in for real — a form, a password, a
provider nobody here controls — is what the nineteen real-provider logins do, in containers
running Authentik, Keycloak, Authelia and Pocket ID. The clips above are those containers too.

The provider guides are the configuration those containers get. What the plugin trusts,
and which test holds each claim: [threat model](docs/threat-model.md).

## In the apps

Jellyfin's API has no idea what SSO is, so no client can send you to your provider by
itself. What a client can do is one of two things — and a few can do neither.

| | Apps |
|---|---|
| **In the app.** The app loads the server's own web client, so the provider button is on the login page and the provider opens where you are | **Jellyfin for Android** ✔, **Jellyfin Desktop**, LG (webOS), any browser |
| **Quick Connect.** The app shows a six-character code; you sign in at your provider on a phone, confirm that the code on the page is the one on the device, and the app lets itself in | **Jellyfin Android TV** ✔, **Findroid** ✔, **Streamyfin** ✔, **Finamp** ✔, **Moonfin** ✔, **Wholphin** ✔, Samsung (Tizen), Swiftfin, plezy, Switchfin, Blink, Jellyfin for Roku, Jellyfin for Kodi |
| **Neither.** A username and a password, and nothing else — an SSO account cannot sign in at all | tsukimi |

✔ means driven by hand — in an emulator against a throwaway server with this plugin
installed, or on a real television; the rest is read from the clients' own sources. Nobody publishes install
figures for Jellyfin clients, so this is not a ranking: it is the apps that the ecosystem
lists name, plus the ones with the most stars, plus everything that turned up while
checking. [The full list, and what each check did](docs/clients.md).

*Quick Connect* is the whole answer for native apps, and it is less of a compromise than
it sounds: the login happens on a device with a keyboard and a password manager, once per
device, and no password is ever typed into a television.
`https://<your-jellyfin>/sso/oidc/start/qc?code=<the-code>` is the address that does it.
The page it ends on shows the code again and asks before it lets the device in, because
a link carrying somebody else's code would otherwise sign them in as you.

## Compared with the other plugins

Four plugins do this job, and **your Jellyfin version decides two of them away**: this
one and K0lin's are for Jellyfin 12, the other two for 10.11 — though Ezeqielle's is on
its way over
([PR #28](https://github.com/Ezeqielle/jellyfin-plugin-oidc/pull/28), ten lines; what
holds it is publishing both ABIs from one manifest rather than stranding everyone on
10.11, not the code).

The other three: [**K0lin**](https://github.com/K0lin/jellyfin-plugin-sso) (the active
fork), [**Ezeqielle**](https://github.com/Ezeqielle/jellyfin-plugin-oidc),
[**9p4**](https://github.com/9p4/jellyfin-plugin-sso) (the original, archived).

All four sign in over OpenID Connect, take several providers at once, create the account
at first login, check the ID token against the provider's keys, read groups from userinfo
if asked, and map groups to libraries and Live TV. The rest, grouped — and read it
knowing that a comparison written in one project's repository tends to list the things
that project happened to build:

<table>
<thead>
<tr>
<th align="left">&nbsp;</th>
<th>This one</th>
<th>K0lin</th>
<th>Ezeqielle</th>
<th>9p4</th>
</tr>
</thead>
<tbody>
<tr><th colspan="5" align="left">Reach</th></tr>
<tr><td align="left">Jellyfin</td><td align="center"><strong>12</strong></td><td align="center"><strong>12</strong></td><td align="center">10.11</td><td align="center">10.11</td></tr>
<tr><td align="left">SAML as well as OIDC</td><td align="center">○</td><td align="center">●</td><td align="center">○</td><td align="center">●</td></tr>
<tr><td align="left">Admin page in other languages</td><td align="center">○</td><td align="center">●</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">A ready-made example stack to try</td><td align="center">○</td><td align="center">○</td><td align="center">●</td><td align="center">○</td></tr>
<tr><th colspan="5" align="left">Accounts</th></tr>
<tr><td align="left">Keyed by the provider's subject</td><td align="center">●</td><td align="center">◐</td><td align="center">○</td><td align="center">◐</td></tr>
<tr><td align="left">Users link their own account</td><td align="center">●</td><td align="center">●</td><td align="center">○</td><td align="center">●</td></tr>
<tr><td align="left">Refuse the login when no role matches</td><td align="center">●</td><td align="center">●</td><td align="center">◐</td><td align="center">●</td></tr>
<tr><td align="left">Accounts exempt from the group sync</td><td align="center">●</td><td align="center">○</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">Last administrator never demoted</td><td align="center">●</td><td align="center">◐</td><td align="center">○</td><td align="center">○</td></tr>
<tr><th colspan="5" align="left">What the groups grant</th></tr>
<tr><td align="left">Downloads</td><td align="center">●</td><td align="center">●</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">Parental rating</td><td align="center">●</td><td align="center">○</td><td align="center">●</td><td align="center">○</td></tr>
<tr><td align="left">Deletion, collections, subtitles, lyrics</td><td align="center">●</td><td align="center">○</td><td align="center">◐</td><td align="center">○</td></tr>
<tr><td align="left">Transcoding, remote access</td><td align="center">○</td><td align="center">○</td><td align="center">●</td><td align="center">○</td></tr>
<tr><td align="left">A fallback role, and a priority between them</td><td align="center">○</td><td align="center">○</td><td align="center">●</td><td align="center">○</td></tr>
<tr><td align="left">Nested claim path (<code>realm_access.roles</code>)</td><td align="center">●</td><td align="center">●</td><td align="center">●</td><td align="center">●</td></tr>
<tr><th colspan="5" align="left">Sessions, hardening, comfort</th></tr>
<tr><td align="left">Single logout at the provider</td><td align="center">●</td><td align="center">○</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">Back-channel logout</td><td align="center">●</td><td align="center">○</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">Rate limit on the anonymous endpoints</td><td align="center">●</td><td align="center">○</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">An audit trail of its own</td><td align="center">○</td><td align="center">●</td><td align="center">○</td><td align="center">○</td></tr>
<tr><td align="left">Quick Connect for phones and TVs</td><td align="center">●</td><td align="center">○</td><td align="center">●</td><td align="center">○</td></tr>
<tr><td align="left">Login button placed for you</td><td align="center">●</td><td align="center">○</td><td align="center">●</td><td align="center">◐</td></tr>
<tr><td align="left">Profile picture from the provider</td><td align="center">◐</td><td align="center">◐</td><td align="center">●</td><td align="center">◐</td></tr>
</tbody>
</table>

● yes · ◐ partly · ○ not found in its sources. Where it says ◐: K0lin and 9p4 match a
name claim against a link table, which an administrator keeps and users can add to from
their own linking page; K0lin's administrator guard is a setting you turn on; 9p4's
button is a snippet you paste into the login disclaimer; K0lin and 9p4 fetch a picture
from an address template you fill in from claims;
Ezeqielle maps deletion, collections and subtitles but not lyrics, and can refuse
accounts it did not create rather than refusing by role; the picture here is off until
you switch it on, as is refusing a login that matches no mapping. Quick Connect means a
flow of the plugin's own: K0lin's and 9p4's READMEs say their logins work with clients
that use Jellyfin's Quick Connect after a web sign-in, which is Jellyfin's feature, not
theirs. Checked against each project's `main` on 11 November 2026; an earlier version of
this table had self-service linking, nested claims and pictures wrong for both forks.

### Where they come from

Not a feature question, and not a ranking — the same handful of numbers, taken the
same way for each of the four, this one included.

| | Since | Latest | ★ | Licence | Written by AI | Tests |
|---|---|---|---:|---|---|---|
| **This one** | 2026-09 | v1.12.26 · 2026-11 | 5 | MIT → GPLv3 | **204 of 246** commits | 966 + 270 |
| K0lin | 2026-06 | v5.1.1 · 2026-09 | 187 | GPL-3.0 | none from an AI | about 78 |
| Ezeqielle | 2026-05 | v1.0.10 · 2026-09 | 40 | GPL-3.0 | 33 of 82 | 16 |
| 9p4 | 2022-01 | v4.0.0.4 · archived | 1,448 | GPL-3.0 | none from an AI | none |

*Written by AI* counts commits carrying a `Co-Authored-By: Claude` trailer, here up to
`4061035` on 10 November 2026: Claude Opus 5 throughout here, Opus 4.6 to 5 in
Ezeqielle's. Four commits here came from GitHub's Copilot agent instead, one of them with
a Claude trailer as well. K0lin's co-author trailers are Renovate's and K0lin's own, none
an AI's, which is why that cell says what it says rather than "none". Stars as of
11 November 2026. *Tests* counts unit + end-to-end cases, every case
the suites hold. Only this one is mutation tested (69 %, floor 65, over the files the unit suite reaches) and scanned by CodeQL.

### What that means for this one

- **Youngest and least used** — one star, one household. The others have users who are
  not their authors.
- **Almost all of it was typed by an LLM**, Claude Opus 5: the code, the tests, the
  threat model, this table. "No trailers" above means exactly that — not that no AI was
  involved. What the number does not say is that every change was asked for, read and
  sent back by a person, and that the corrections run in that direction too: the
  Keycloak guide's closing paragraph was wrong until a question about it was asked, and
  the sentence describing what *Refuse logins that match no mapping* revokes was wrong
  until somebody read it properly. Treat the figure as "who held the keyboard", not "who
  decided".
- **No person outside has read it.** On 5 November 2026 something outside did: GitHub's
  Copilot was pointed at the repository and filed eight findings, and all eight were real
  — two of them invariants the threat model asserts, which held only as long as nobody
  logged in at the same moment as somebody else
  ([the review](docs/reviews/2026-11-05-outside-review.md)). Three were in code written
  that morning. That is a second reader rather than a second pair of eyes, and the
  difference matters, but "nobody outside" is no longer the honest word.

  The day after, the OpenID Foundation's conformance suite was run against it — not a
  reader at all, but the other side of the protocol, sending the responses the
  specification says a client must refuse and recording what this one did with them. It
  found three more, including a required claim that nothing checked and that neither of
  this repository's own fake providers had ever minted, so no test here could have caught
  it ([the run](docs/reviews/2026-11-06-oidc-conformance.md)). Thirty-six modules, five
  findings, all five now closed — the last of them needed a setting rather than a fix, so
  it was filed, analysed and then built. Both plans were then run again against the fixed
  plugin, because a fix checked only by the tests written to close it is checked by
  whoever misread the specification in the first place: eight of eight on the logout side,
  and on the login side the twenty-three modules that apply to this client, with the
  missing claim now refused by name in the server's own log.

  On 10 November another AI pass reviewed the code for security and found seven more,
  three of them serious: a one-time login secret or a Quick Connect approval fetched
  before a back-channel logout or an unlink still worked after it; a profile-picture
  update could write an older copy of the account back over an administrator's change;
  and a first login that failed halfway could leave a local account without a password.
  Its fix for the first one was then checked in turn and had made things worse in a new
  place — one lock around every Jellyfin login on the server, so a flood of password
  attempts could hold a back-channel logout until the provider gave up on it. That was
  rebuilt before any of it was released
  ([the review, the check of it, and the fixes](docs/reviews/2026-11-10-code-security-review.md)).
  Two passes by models reading each other's work found what one pass missed, which is
  an argument for a reader of a different kind, not for more of the same.

  The rest still stands: CodeQL, the test matrix and mutation testing are not a reviewer,
  and the documents under `docs/reviews/` were written by the model that wrote the code. Counting
  approving pull-request reviews would say little either way: 9p4 has none across 56,
  which measures push rights rather than reading.
- **No SAML**, and only Authentik, Keycloak, Authelia and Pocket ID are set up and tested.
  There is a guide for [Tinyauth](docs/tinyauth.md) and one for [Google](docs/google.md)
  as well,
  each written against a login walked by hand; neither is in the test matrix, and each
  page says what that costs.

If that is disqualifying — it reasonably might be — K0lin's is the active fork on
Jellyfin 12.

Not a fork, by the way: 30 of this plugin's 1,092 significant lines also appear in 9p4's
sources, all `using` directives, Jellyfin CSS classes and one-line properties. Hence MIT
sources where the forks are GPL-3.0 ([the binary is GPLv3 either way](#license)).

## Install

Dashboard → **Plugins → Repositories → +**, name it `SSO Authentication`, URL:

```
https://raw.githubusercontent.com/be-nj/jellyfin-sso/main/manifest.json
```

Then **Plugins → Catalog → Authentication → SSO Authentication → Install**, and restart.

- Needs **Jellyfin 12.0 or newer** — an empty catalog means yours is older
  ([table](docs/requirements.md#jellyfin-version)).
- The same file is served from this repository itself, so you can read it before you
  trust it, and the release ZIP it points to carries
  [build provenance](https://github.com/be-nj/jellyfin-sso/attestations).
- Shorter to type, same file: `jf.be-nj.net/m.json`.
- The catalog offers the five newest versions. Older ones stay downloadable from the
  [releases page](https://github.com/be-nj/jellyfin-sso/releases).
- Building it yourself: [CONTRIBUTING.md](CONTRIBUTING.md).

> ### Before you switch
>
> - **Existing accounts, history and favourites stay.**
> - **An SSO user can no longer sign in with a Jellyfin password** — unless you exclude
>   that account from the sync, which leaves its password login alone.
> - **Keep one local administrator** with a password — your way back in when the provider
>   is down.
> - **Permissions are rewritten from the groups on every login**, over anything you set by
>   hand ([unless the user is excluded](docs/configuration.md#safety)).
> - **Anyone your provider lets through gets an account** — unless you switch on refusing
>   logins that match no group mapping. A name that already exists here is refused until
>   you link it. Gate it at the provider either way.
>
> Reversible: [uninstall path](docs/recovery.md#uninstalling).

## Set it up

Authentik as the example; [Keycloak](docs/keycloak.md), [Authelia](docs/authelia.md) and
[Pocket ID](docs/pocket-id.md) differ in steps 4 and 5. Half an hour the first time.

1. **Back up Jellyfin's config, server stopped** —
   [two commands](docs/recovery.md#backup-and-restore). A copy taken while it runs is not
   a backup.
2. **Install the plugin** ([above](#install)) and restart.
3. **Add a provider**, display name only, **Save**. Dashboard → **Plugins → SSO
   Authentication → Providers → + Add Provider**. It starts disabled and prints the
   **Redirect URI** you need next.

   <a href="docs/img/provider-card.png"><img src="docs/img/provider-card.png" alt="The provider card in the plugin's configuration page" width="440"></a>

   Use **the address your household uses** when you open the dashboard — the redirect URI
   is built from it ([why](docs/requirements.md#one-address-for-jellyfin-used-everywhere)).
4. **Create the application at your provider**, public client, with that redirect URI:
   [Authentik](docs/authentik.md) (needs a *Signing Key*), [Keycloak](docs/keycloak.md),
   [Authelia](docs/authelia.md), [Pocket ID](docs/pocket-id.md). Note the **Client ID**
   and the **issuer URL**.
5. **Finish the provider card**: issuer URL, client id, **Create an account at first
   login**, **Enabled**, **Save**. No restart
   ([every field](docs/configuration.md#providers)). A new provider creates no accounts
   until you tick that box; leave it off for a provider that lets in everybody it knows.
6. **Map a group**: **Group Mappings → + Add Mapping**, group name exactly as the provider
   spells it, tick libraries, **Save**. No mapping means people sign in and see nothing
   ([permissions](docs/configuration.md#group-mappings)).
7. **Test with a throwaway account**, not your own: `/sso/oidc/start` in a private window,
   signed in as a spare user from that group. Their Jellyfin account appears on the spot
   — or the login is refused with *no account for this sign-in*, if step 5's box is off.
8. **Link your existing accounts.** The first SSO login for a name that already exists is
   refused until an administrator links it ([how](docs/linking.md#manual-linking)), or
   until its owner links it from their own profile while self-service linking is on
   ([how](docs/linking.md)). Leave one administrator unlinked.

Errors: [Troubleshooting](docs/troubleshooting.md). Locked out:
[If something goes wrong](docs/recovery.md).

## Documentation

| | |
|---|---|
| [Requirements and versions](docs/requirements.md) | Which build fits which Jellyfin, addresses, reachability |
| [Authentik](docs/authentik.md) · [Keycloak](docs/keycloak.md) · [Authelia](docs/authelia.md) · [Pocket ID](docs/pocket-id.md) | The work on the provider's side |
| [Tinyauth](docs/tinyauth.md) | A fifth provider, guided but not in the test matrix |
| [Google](docs/google.md) | No groups, and it admits whoever it knows: how to use it anyway |
| [Configuration reference](docs/configuration.md) | Every field on the plugin page |
| [Linking accounts](docs/linking.md) | The IdP subject, manual and self-service linking |
| [Login button and logout](docs/login-and-logout.md) | Branding button, signing out of the provider too |
| [Phones, tablets and TVs](docs/clients.md) | Quick Connect, and why there is no QR code yet |
| [Troubleshooting](docs/troubleshooting.md) · [If something goes wrong](docs/recovery.md) | Errors, lockout, backup and restore, uninstalling |
| [Security notes](docs/security.md) · [Glossary](docs/glossary.md) | What is validated and stored; the vocabulary in plain words |

## Contributing

- **Issues and patches:** <https://github.com/be-nj/jellyfin-sso/issues> — attach the
  Jellyfin log around the failed login, your provider and the plugin version.
- **Building, the test tiers, releases:** [CONTRIBUTING.md](CONTRIBUTING.md) ·
  **decisions:** [docs/adr/](docs/adr/) · **reviews:** [docs/reviews/](docs/reviews/)
- **Roadmap:** active revocation (today group changes apply at the next login); QR-code
  login and the device-code grant, both needing changes in the Jellyfin apps.

## License

The sources are [MIT](LICENSE).

The built plugin is GPLv3. It links `Jellyfin.Controller` and `Jellyfin.Model`, which
Jellyfin publishes under `GPL-3.0-only`, so the DLL in the release zip carries those
terms — as every Jellyfin plugin's does, whatever its own sources say. Copy the code
under MIT; pass the plugin on under GPLv3.

# Contributing

Everything about building, testing and releasing the plugin lives here, so the README can
stay about installing it and [docs/](docs/README.md) about running it.

Taking part means following the [Code of Conduct](CODE_OF_CONDUCT.md). Bug reports and
feature requests have issue forms that ask for what is needed to act on them; security
problems go through a [private advisory](SECURITY.md) instead.

## Layout

- Source: `Jellyfin.Plugin.Sso/`
- Config UI: `Configuration/configPage.html` + `configPage.js` (ES module loaded via
  `data-controller="__plugin/SSO Authentication.js"`).
- `make build` / `make publish` / `make deploy`.

### Tests

```bash
make test        # dotnet test tests/Jellyfin.Plugin.Sso.Tests -c Release --logger trx
```

Every project restores from a committed `packages.lock.json`, and CI restores in locked
mode, so a package version or content hash that differs from the reviewed one fails the
build instead of slipping in. Changing a package reference locally updates the lock file;
commit it with the change.

Tests live under `tests/`; everything a run produces (binaries, obj, TRX results) goes to
`tests/runs/`, which is gitignored. They cover the security-relevant paths: ID token
validation (signature, issuer, audience, lifetime, nonce, `alg=none`), the ephemeral
secret bridge (single use, no empty password, no cross-user use), PKCE state handling, and
the provisioning and permission rules (never adopt an account by username, revoke access
when groups disappear).

### End-to-end tests

```bash
make e2e
```

A throwaway Jellyfin container is started from the image matching the pinned
`Jellyfin.Controller` version, with the **release ZIP** installed as a plugin — so the
artifact users download is the one under test. Alongside it runs an OIDC provider written
for this suite (a small ASP.NET host in the test process, serving HTTPS with a self-signed
certificate the container is made to trust) — real discovery, JWKS, PKCE code exchange and
RSA-signed tokens, with no login form, because the test says who logs in next instead of
typing it. The browser hop is driven by Playwright.

Three conventions for the browser tests, each of them something that went wrong first:

- **A context comes from `TracedContext`**, which records a Playwright trace named after
  the test — every action with the DOM around it, the console, the network — into
  `tests/runs/playwright`, which CI uploads when a job fails. A screenshot shows the end
  state; a failure that only happens in CI needs the way there.
- **Wait for a condition, never for a duration.** The one flat `WaitForTimeoutAsync` left
  on a test path reported "still on the login page" about logins that were merely slower
  than its guess. Pauses in `SignInForTheRecordingAsync` are the exception, because the
  demo video wants them.
- **Read a page after it has settled, not while it navigates.** Wait for the condition that
  means the work is done — the web client holding a session, say — and read `localStorage`
  afterwards. An evaluate that lands inside a navigation fails with "execution context was
  destroyed", and only sometimes.

A test that makes the fake provider misbehave puts it back through
`JellyfinEnvironment.ResetAsync`, which calls `ResetBehaviour`; a knob added without a line
there is a knob that leaks into the next class.

One tier up, the suite starts **real identity providers** in containers — Keycloak from a
realm file and Authelia from a generated config — and signs in through their own login
forms in the browser. That is the only way to prove the groups really arrive in the claims
and that the plugin copes with providers nobody here controls. These tests carry the trait
`Category=RealIdp` and run as their own CI job:

```bash
make e2e E2E_FILTER='--filter "Category=RealIdp"'
```

Both found real bugs the scripted provider could not: Keycloak rejects an unknown `groups`
scope, and Authelia keeps the profile claims out of the ID token, which used to leave the
new Jellyfin user named after the opaque subject.

Covered there: the plugin loads in a real server, the redirect and PKCE code exchange, JIT
provisioning, group-to-library permissions applied through Jellyfin's own user policy,
Jellyfin minting an access token for the ephemeral secret, the username-collision refusal,
and the localStorage handoff into the web client. The admin page is driven too — it is
plain JavaScript inside Jellyfin's dashboard, where only a browser notices a typo — so a
mapping edited in the UI is read back through the API. Screenshots and page dumps of
failed browser runs land in `tests/runs/playwright/`.

`make e2e` runs inside the .NET SDK image (no local SDK needed) and talks to the host's
Docker daemon; it needs Docker and about 1 GB for the Jellyfin image.

Two rules for a new browser test, both bought with flaky runs:

- **Never wait a hand-written number for something jellyfin-web does.** Use
  `BrowserSupport.WebClientTimeout`, and `BrowserSupport.WaitForSignedInAsync` for the
  session handoff. A fixed thirty seconds held on an idle laptop and failed three times in
  two days under load — the web client has to fetch and execute its bundle before anything
  a test looks for exists, and none of that is the plugin's work.
- **Never read the server log straight after the response that should have written to it.**
  Use `JellyfinEnvironment.WaitForServerLogAsync`. The server hands the line to its logger,
  which writes it when it writes it, and Docker passes it on when asked — three steps that
  have nothing to do with the answer the test already has.

What both have in common: the reason a wait is needed is that the thing being waited for is
somebody else's work. A test that reads instead of waiting is asserting that the machine was
not busy.

Both suites run on every push and pull request, and again before a release is published —
except when a change is Markdown, something under `docs/`, or `scripts/demo-clip.sh` and
nothing else, which `scripts/changed-code.sh` decides. The jobs still run and still
report; they skip their own expensive steps. Anything that cannot be read as a change —
a force push, a new branch, a filter that fell over — counts as code and runs everything.

Every one of those runs pins its containers — the Jellyfin tag follows the pinned
`Jellyfin.Controller`, and the four providers are pinned next to the `TestImages.Resolve`
calls that name them. That is on purpose: a provider shipping a breaking release on a
Tuesday must not turn that week's pull requests into a mystery. The price is that the
suite only proves the plugin worked with the versions it was written against.

Pocket ID's login is a passkey by default; the test signs in through its real login-code
page using a one-time access token created through the admin API. That keeps the real
discovery document, PKCE exchange, groups claim and session cookie in the test while
leaving WebAuthn emulation to Pocket ID's own suite.

So the pins are lifted once a week. The `Upstream` workflow runs the same tests against
the newest Jellyfin image and the newest Authentik, Keycloak, Authelia and Pocket ID, on
Monday at 05:00 UTC and on demand, and nothing in it is a required check. "Newest" is each
project's own moving tag — `latest` — for Jellyfin, Keycloak, Authelia and Pocket ID.
authentik has
none that can be used: `ghcr.io/goauthentik/server` publishes no `latest`, and its
`stable` was last built in February 2022, so the run asks the GitHub releases API for
authentik's newest version and pins that. All four images are pulled before the tests
start, so a reference this repository got wrong fails by name instead of arriving as a
test failure. A failure opens an issue —
or comments on the one already open — with a link to the run, whose job summary lists the
digest of every image it pulled, because "the latest Keycloak broke it" is only useful
with the bytes named. The issue is not closed automatically: it is closed by whoever
established what changed, the same as any other finding here. The same thing locally:

```bash
E2E_KEYCLOAK_IMAGE=quay.io/keycloak/keycloak:latest \
  make e2e E2E_FILTER='--filter "Category=RealIdp"'
```

### Conformance tests

```bash
E2E_STACK_MINUTES=90 make stack     # in one terminal: a server to test
tests/conformance/setup.sh          # in another: the suite
python3 -I tests/conformance/drive.py && python3 -I tests/conformance/run_all.py
```

The OpenID Foundation's conformance suite, run against the plugin as a relying party: the
suite plays the identity provider, each module answers in one specific broken way, and
what the plugin did with it is the result. Run by hand like the real-provider tier — it
wants two container stacks and about twenty-five minutes — and documented in
[tests/conformance/README.md](tests/conformance/README.md), which also lists the four
things the harness has to get right, each of them learned by getting it wrong.

Worth running after anything that touches token validation, the discovery document, or
the logout endpoints. What it found the first time is in
[docs/reviews/2026-11-06-oidc-conformance.md](docs/reviews/2026-11-06-oidc-conformance.md).

### Google, by hand

```bash
make google     # then open the address tests/runs/google/ready.json names, and sign in
```

A complete login against Google, clicked by a person: Google cannot be started in a
container and its login form is not for a script to drive. The harness does everything
around the click — a throwaway Jellyfin on a fixed port so the redirect URI can be
registered beforehand, the client secret handed over as a file — and writes what Google
sent to `tests/runs/google/result.json`. It needs a Google OAuth client and a credentials
file that is never committed; [tests/google/README.md](tests/google/README.md) has both.

### Cutting a release

**Not every merge is a release.** Every version shows up in the catalog as an update
somebody has to read and install, and eight of them in November — two on one day — asked
that of every operator more often than the changes were worth. Fixes collect on `main` and
go out together, about every two weeks. A release sooner is for something an operator
should not wait for: a security fix that holds without any change to the setup, a login
that no longer works, or settings that are lost. A finding that needs a hostile provider
the operator configured, or a mapping set up in a particular way, can wait for the next
regular one.

```bash
git tag v1.12.1 && git push origin v1.12.1
```

#### What a release body has to contain

**The bullet list comes first, and every line links to its pull request.** One line per
change, in plain language, with the PR number and the issue number where there is one:

```markdown
## Changes

- The last two administrators can no longer both be demoted by two logins at once (#198, #207)
- Quick Connect works again on a server with more than one provider (#201, #207)
- A failed unlink no longer leaves sessions nobody can end (#203, #207)
```

Prose after that, and only where somebody has to decide something: an upgrade that cannot
wait, a setting that has to change, a behaviour that is now different. The release bodies
of 1.12.17 and 1.12.18 are each a thousand words of reasoning, and a page that long buries
the one thing its reader came for — whether to update now, and what they get if they do.
The reasoning is worth writing; it belongs in [a review](docs/reviews/) or in the pull
request, both of which the bullet links reach in one click.

Two rules of thumb. If the bullet list does not fit on a phone screen, the release is too
large, not the notes. And if a change cannot be stated in one line, that line should say
what an operator notices and link to where it is explained — not try to explain it.

### The catalog text is a different text

`CHANGELOG.md` holds one short section per version, and that is what Jellyfin shows in
**Plugins → Catalog**: jellyfin-web renders the field as Markdown inside a collapsed
accordion per version, so it is read by somebody deciding whether to click Install.

That is not the same reader as the release body's. The body carries the reasoning — the
one for 1.12.19 is 6429 characters across five headings, and rightly so — and for a while
the catalog got that body verbatim, which buried the decision under the argument. Before
*that*, it got `See the release notes for v1.12.20.` and pointed nowhere at all. So the two
are written separately: five or six lines here, grouped by what they are rather than one
line per finding, with issue numbers bare because a link per finding would outweigh the
lines themselves.

Three things hold it together. `scripts/changelog-section.sh <version>` prints a section
and fails when there is none, which the release checks **before** it builds anything —
otherwise a missing section is discovered once the ZIP, the attestation and the GitHub
release already exist. `scripts/manifest-changelogs.sh` copies the sections into
`manifest.json` and `m.json`, so a section edited later reaches the catalog by running it
again. And `scripts/check-manifest.sh` compares the two character for character, because
the manifest is generated and a generated file somebody has edited by hand is no longer a
record of anything.

The `Release` workflow runs in two jobs. The first runs both test suites with a token that
can only read; the second runs no test code, and builds, attests and publishes. Test
dependencies are code nobody here wrote, and they used to run next to the write token
and the attestation.

The `Release` workflow builds the ZIP, attaches it to a GitHub release and appends the
version to `manifest.json` on `main`, which is what servers poll. The `targetAbi` written
into the manifest is derived from the `Jellyfin.Controller` reference in the csproj, so a
Jellyfin bump automatically applies to the next release.

The same pull request brings the README's own row in the comparison table up to date:
the latest version with its month, and how many of the commits an LLM helped write
(`scripts/update-readme-release.sh`). Both were kept by hand, and the second was checked on
every pull request with a tolerance — so the pull request that happened to cross the
tolerance went red for a number it had not touched. They are computed now, at the one
moment the README has to be right; in between, the audit reports the drift and does not
fail on it.

Every push checks the manifest against reality: each version has to point at a release
asset of this repository, and each checksum has to be the checksum of the file at that
address (`scripts/check-manifest.sh`). The manifest is the one file a server installs
from, so a second record of its truth belongs in CI rather than in trust.

The manifest keeps only the five newest versions. Jellyfin puts every version it finds
there into one dropdown, and after seventeen releases that dropdown was a wall of
near-identical numbers to scroll past for the one that matters. Five is what stepping
back off a bad release needs; anything older stays installable from the ZIP on its
[releases page](https://github.com/be-nj/jellyfin-sso/releases), it just no longer
crowds the list. `MANIFEST_KEEP=<n> scripts/update-manifest.sh …` changes the number.

Tags must be four-part or three-part (`v1.12.1` becomes `1.12.1.0`) and must point at a
commit on `main`. The tag is also checked against digits and dots before anything
uses it, and reaches every script through the environment rather than through workflow
interpolation — a tag is a string somebody chose, and the release job can write releases
and sign attestations.

---

## Manual install while developing

Jellyfin loads a plugin from a folder in its config volume, by default
`/config/plugins/SSO Authentication_<version>/`. The folder needs the plugin DLL **and**
the dependencies Jellyfin does not ship:

```
Jellyfin.Plugin.Sso.dll
Duende.IdentityModel.dll
Microsoft.IdentityModel.Abstractions.dll
Microsoft.IdentityModel.JsonWebTokens.dll
Microsoft.IdentityModel.Logging.dll
Microsoft.IdentityModel.Protocols.dll
Microsoft.IdentityModel.Protocols.OpenIdConnect.dll
Microsoft.IdentityModel.Tokens.dll
System.IdentityModel.Tokens.Jwt.dll
```

`scripts/package.sh <version>` builds exactly that set as a ZIP; `make deploy` copies it to
the server named in the `Makefile` and restarts the container.

If the DLL is dropped without its dependencies, Jellyfin logs
`Failed to load assembly … IdentityModel …` and deletes the plugin folder on the next
restart. Always deploy all of them together.

## How the documentation was checked

The documentation claims to be followable by someone who runs Jellyfin in Docker and does not
write code. That claim was tested, and it is worth knowing exactly how, because the method
has a ceiling.

Seven times, a reader with no knowledge of this project was given the documentation and
nothing else — no source, no other files — and asked to walk the setup in their head, name
the first line that stopped them, and rate it. At that point all of it was one long README,
since split into the README and [docs/](docs/README.md). Each round's findings were fixed
before the next. The ratings went 3, 8, 7, 7, 7, 7, 9; the last round reported no blockers.

Three of those rounds found defects in the **code**, not the text: the configuration page
dropped a provider saved with only a name (the state the documented first step produces),
a newly added provider was enabled immediately and put a dead login button on the
household's login page, and the requested scopes could only be set through the API while
the Authelia and Keycloak guides gave contradictory advice about them. A fourth found a
link that returned 404.

**The ceiling:** those readers were language models in a role, not people. No human
newcomer has read this document. If you are reading this and you are one, the four
questions worth answering are: could you do it tonight without asking anyone, where did
you stop, was it ever unclear whether you were in Jellyfin or at your provider, and which
sentence made you guess. Open an issue with the answers; that evidence is worth more than
another round of the above.

### Checking it against the code

Prose about authentication rots quietly, so the claims are read back against the source,
not from memory: routes against the controllers' attributes, field names and labels
against `configPage.html`/`.js` and `PluginConfiguration`, log lines against the string
that is actually logged, constants (the 90-second secret, the scopes, `ClientType=1`)
against the code that reads them, and every link, anchor and image path by script.

That pass has found defects in the code as often as in the text — most recently a redirect
URI built without the server's sub-path, which broke SSO for anyone running Jellyfin under
a *Base URL*.

### Checking a release against its source

A release ZIP is byte-reproducible: rebuild it from its tag and the checksum matches the
one in `manifest.json`. Verified for v1.12.7 — `de194730f1522e7fd239bb8f3f148105` both
from the workflow and from a rebuild here.

```bash
git clone --branch v1.12.7 https://github.com/be-nj/jellyfin-sso.git
cd jellyfin-sso
SOURCE_DATE_EPOCH=$(git log -1 --format=%ct) scripts/package.sh 1.12.7.0
md5sum dist/jellyfin-sso_1.12.7.0.zip
```

Two things will make that fail, and both cost an afternoon to find:

- **Build from a clone, not a `git worktree`.** In a worktree `.git` is a file, the SDK's
  source-path normalisation resolves differently, and the assembly comes out with
  different metadata — same source, different bytes.
- **Use the SDK from `global.json`** (10.0.402, `rollForward: disable`). A different patch
  level is a different compiler. The container used here is
  `mcr.microsoft.com/dotnet/sdk:10.0.402`.

The release also carries a provenance attestation, which answers the other half of the
question — that the published file came out of this repository's workflow:

```bash
gh attestation verify jellyfin-sso_1.12.7.0.zip --owner be-nj
```

### Issues

`scripts/check-review-audit.sh` keeps that record honest: it resolves every commit and
every issue the review document names, and CI runs it on each pull request.

Everything found gets an issue, while it is fresh: a defect noticed in passing, an idea
put off, a gap a test exposed. A fixed one is closed with the commit, what the cause
turned out to be, and the test that now covers it; deliberately deferred items live in one
open issue so the decision stays visible. The record is public on purpose — a plugin that
sits in front of a household's accounts should be judged on what its author found and
fixed, not on the absence of a list.

### Review policy

Anything touching the login, the token handling or account linking gets reviewed before it
is merged — by a second person where there is one, and otherwise by a deliberate second
pass with a different lens than the one that wrote it. Current practice, and what the last
round of it found, is in [docs/reviews/](docs/reviews/).

`main` takes no direct pushes, from anybody, including the maintainer and the release
workflow: every change arrives as a pull request that the test matrix has to pass, and
auto-merge lands it when it does. That is also why the release publishes its manifest
through a pull request rather than pushing it.

One consequence is worth knowing when reading CI history. A pull request opened with
`GITHUB_TOKEN` starts no workflows, and neither does the squash that merges it, so the
manifest commit on `main` gets no run of its own — its checks ran against the manifest
branch, dispatched by hand. The release now dispatches the suite against `main` once that
merge lands, so `main`'s head has a verdict of its own; before that it was the commit
before it that answered "is `main` green?".

A pull request cannot change which checks `main` requires, so the required checks are
named once and the matrix behind them is free to move. `main` requires `test` and
`e2e-all`; `e2e-all` passes only when every job in the server matrix passed. It used to
require `e2e (12.0)`, `e2e (12.1)` and `e2e (12.2)` by name, which kept one decision — the
set of tested servers — in two places, the workflow and the ruleset. Moving the matrix on
to 12.3 and 12.4 under that arrangement would have left `main` waiting for a check that no
longer runs, and the repair is a repository setting, which is precisely what a
`GITHUB_TOKEN` pull request may not touch.

`main` also requires `audit`, because that job holds `scripts/check-manifest.sh`: the only
check that every manifest entry points at a real release asset with the right checksum.
The manifest is the file servers install from, and before it was required a pull request
that broke it could still merge (#345). Three settings outside the workflows complete
the picture: the default `GITHUB_TOKEN` can only read, so a workflow that forgets its
`permissions:` block gets nothing; *Allow GitHub Actions to create and approve pull
requests* stays on, because the release job opens the manifest pull request and its own
`pull-requests: write` is worth nothing while that switch is off (turning it off with the
read-only default stopped the 1.12.26 release at that step, #355); and a ruleset
keeps `v*` tags from being moved or deleted once a release points at them, with only a
repository administrator able to bypass it.

The project is open to co-maintainers, and the rule above is the part of it that does not
wait for one: no change to the authentication path goes in on the strength of a green test
run alone.

## Screenshots

The images in the README and under `docs/` come out of the running plugin, not out of a
screenshot tool:

```bash
make screenshots
```

That starts the e2e environment, opens the real configuration page in a browser and
writes `docs/img/*.png`. Regenerate them whenever the page changes; the test is tagged
`Category=Screenshots` and is excluded from ordinary test runs because it writes into the
repository.

## Porting to a new Jellyfin version

The plugin pins `Jellyfin.Controller` and `Jellyfin.Model` to one server version; Jellyfin
refuses to load a plugin built against a different one. After a server upgrade:

1. Bump both package references in `Jellyfin.Plugin.Sso.csproj`.
2. Build and fix what the compiler complains about.
3. Run both test suites — the e2e harness reads the pinned version and starts the matching
   server image, so it tests against the Jellyfin you are porting to.
4. Tag a release. `targetAbi` in the manifest follows the csproj automatically.

### Which servers CI tests

`targetAbi` is a floor, so one build is offered to every server from the pinned version
upwards — five of them within seven weeks of 12.0, and Jellyfin shows no sign of slowing
down. Testing each one on each change buys little and grows without end, so the work is
split in two:

- **Every pull request** runs the end-to-end suite against the versions in
  `jellyfin-versions.json`: the floor, and the two newest servers Jellyfin has released.
  Those are the ends of the claimed range, and the ends are where it breaks — the floor
  catches the plugin reaching for an API the oldest server does not have, the newest catch
  jellyfin-web moving the login page under it. Both real breakages so far were the second
  kind.
- **The weekly `Upstream` run** goes through every released 12.x and `:latest`. A failure
  there opens an issue rather than blocking a merge, which is what makes it affordable to
  be exhaustive.

Two things keep the list honest. `scripts/check-jellyfin-versions.sh` fails when its
oldest entry is not the version the csproj is built against, so the suite cannot test from
12.1 while the catalog hands the plugin to 12.0 servers. And the weekly run opens a pull
request moving the list when Jellyfin publishes something newer — only after the matrix
passed, so the version being proposed is one that was just tested. It is deliberately not
merged automatically: it changes what every later pull request is held to.

Resolving "newest" inside the test workflow instead would have saved the pull request, and
would have meant somebody else's Tuesday release turning a red build onto a branch nobody
touched. `Upstream` makes the same argument for pinning its own containers.

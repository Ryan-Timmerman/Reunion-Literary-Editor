# Security review — exposing a server to the public internet (Global visibility)

Context: with `AllowGlobalSharing` on, a universe can be read by anyone without signing in, and the
server is meant to face the public internet behind a reverse proxy and a Cloudflare tunnel. This review
looks at what an anonymous (or self-registered) attacker can reach once the door is open. Findings are
ordered by severity. Each says how it was confirmed — a controlled authorization test against a throwaway
PostgreSQL database (the production `reunion_app` role, so row-level security applied), or code reading.

The reverse proxy / Cloudflare tunnel helps with transport and crude volumetric floods, but every finding
here is reachable *through* the proxy as an ordinary HTTP request, so the proxy does not mitigate them.

---

## Critical

### C-1. The shared anonymous "guest" account can be granted write access — up to Owner

**Status: fixed (2026-12-16)** — all three parts below: the rule and the SQL recompute (`GuestReadOnly` migration), the services, and the pickers. Tests: `AccessRulesTests.The_guest_gets_only_Viewer_from_a_global_grant_whatever_else_says_W_03_5`, `GlobalVisibilityTests.Nobody_can_give_the_guest_more_than_read_access_W_03_5` and `…Rows_that_give_the_guest_more_than_global_read_access_give_it_nothing_and_the_rule_agrees_with_the_SQL_A_11`. A password-reset link for the guest is refused too.

**The hole.** Global visibility introduced one shared `Users` row (`GuestAccount.UserId`) that *every*
anonymous visitor acts as. Nothing stops that shared row from being given a role above the read-only
Global grant. Confirmed against the live rules:

- `SharingService.SetGrantAsync(…, GrantAudienceType.User, GuestAccount.UserId, Editor/Manager)` → **allowed**
  (even with `AllowGlobalSharing` **off**).
- `SharingService.TransferOwnershipAsync(…, GuestAccount.UserId)` → **allowed**; the guest's effective role
  became **Owner**.
- `GroupService.AddMemberAsync(group, GuestAccount.UserId)` → **allowed**; the guest then inherits the
  group's grant.
- The guest is offered in the sharing people-picker as "Guest" (`ListPeopleAsync` returns it).

The SQL recompute (`GlobalVisibilitySql`) and `AccessRules.Effective` both special-case the guest *only* for
the Everyone grant (audience 2). A **direct user grant** (audience 0), **ownership**, and **group membership**
are all honoured for the guest exactly as for a real account. So the moment any Manager/Owner/admin grants
the "Guest" entry a role — a single mis-click in a picker that lists it right next to real people — **every
anonymous visitor on the internet can write, delete, re-share, or (via transfer) own the universe.**

This is the central design flaw of the feature: a shared anonymous identity exists, but the invariant
"the guest is read-only, always" is enforced in only one of the four code paths that can raise a role.

**Fix (defence in depth — do all three).**

1. **Make it impossible at the rule.** In `AccessRules.Effective`, short-circuit the guest to at most the
   Global grant before any other rule:
   ```csharp
   if (userId == GuestAccount.UserId)
   {
       var global = grants.FirstOrDefault(g => g.IsValid && g.Audience == GrantAudienceType.Global);
       return global is { } ? new EffectiveAccess(UniverseRole.Viewer, AccessSource.GlobalGrant, []) : EffectiveAccess.None;
   }
   ```
   Mirror this in `reunion_recompute_universe` (a new hand-written migration): for the guest UID, the
   computed role is `1` iff a Global grant exists, else `0` — never owner, user, group, or Everyone. This is
   the real backstop: even a stray `UniverseGrant` row or `OwnerUserId` pointing at the guest becomes inert.
   Add a `ProviderTests`/`GlobalVisibilityTests` case asserting the SQL and C# agree for the guest under a
   user grant, a group grant, and ownership.

2. **Refuse it in the services,** with a clear message, so it never gets written:
   `SetGrantAsync`, `TransferOwnershipAsync`, and `GroupService.AddMemberAsync` reject
   `audienceId == GuestAccount.UserId` / `newOwnerUserId == GuestAccount.UserId` / `userId == GuestAccount.UserId`.
   A good chokepoint is `AccessServiceBase.EnsureUserExistsAsync` (add "and is not the guest") plus an explicit
   check in `TransferOwnershipAsync`.

3. **Hide it from the UI.** Exclude `GuestAccount.UserId` from `SharingService.ListPeopleAsync` so it never
   appears in a picker.

---

## High

### H-1. "Public" exposes *all history*, not just current content

A Global universe gives Viewer, and Viewer can read the full temporal record, not only what's live now.
Confirmed as the guest:

- `DocumentService.GetHistoryAsync` returned every past revision, including text that had been overwritten
  (a planted `"SECRET first draft"` that a later save replaced with `"clean"`).
- `SearchService.SearchAsync` with `AllVersions = true` matched that deleted draft text.
- `SnapshotService.GetDeleteActionsAsync` (delete log) and the historical library listed deleted nodes by name.
- `as-of` views, the drafts/library/delete-log tool pages, and stats are all reachable.

For collaborators this is the intended feature set. For an **anonymous public** audience it is almost
certainly surprising: making a demo universe public also publishes every draft the author ever deleted and
every name they removed. The owner's mental model of "public = people can read my world" does not include
"every mistake in my edit history is on the internet."

**Fix (decision for you).** Decide what "Global" means and enforce it:
- *Option A (recommended default):* for the **guest only**, restrict reads to current, non-deleted content —
  gate `GetHistoryAsync`, `GetRevisionsAsync`, `GetDeleteActionsAsync`, the historical library, `as-of`, and
  `AllVersions` search behind `role >= Editor` (or an explicit "allow history" universe setting). The guest
  keeps live documents and names only.
- *Option B:* keep full history public but surface it loudly in the "Make this universe Global" confirmation:
  "Everyone will be able to read this universe's entire edit history, including deleted content and past drafts."

Either way, document it in W-03.5a.

### H-2. Account lockout is an anonymous denial-of-service against any named user (admins included)

`SignIn.PasswordSignInAsync(..., lockoutOnFailure: true)` with `MaxFailedAccessAttempts = 8` /
`DefaultLockoutTimeSpan = 5 min`. There is no sign-up, but on a public server **usernames are discoverable**
(see H-3, and display names are shown throughout). An attacker who knows or guesses a username can send 8 wrong
passwords and lock that account out for 5 minutes, repeatedly and indefinitely. Confirmed: after 8 wrong
attempts, the **correct** password for that account was refused ("This account can't sign in right now").

It is worse than a login block: `ReunionAuthenticationStateProvider.ValidateAuthenticationStateAsync` returns
`false` when `IsLockedOutAsync` is true, so within ~1 minute the lockout also **terminates the victim's active
Blazor circuits** — an attacker can keep every real user, including the only admin, signed out continuously.

**Fix.**
- Put per-IP rate limiting in front of `/login` (see H-4) so 8 guesses from one source take long enough to
  matter; this is the primary mitigation and should be both at the proxy *and* in the app (don't rely on the
  proxy alone — a tunnel misconfig removes it).
- Separate "temporarily throttled by failed passwords" from "disabled / credentials changed": don't end a live
  circuit on transient lockout. In `ValidateAuthenticationStateAsync`, treat only a **security-stamp mismatch**
  (and the permanent-lockout sentinel `SetDisabledAsync` uses, `LockoutEnd > now+50y`) as reasons to end the
  session, not an ordinary short lockout window.
- Consider raising the window's cost asymmetry (e.g. exponential backoff) rather than a flat hard lock.

### H-3. Username enumeration via response timing

Login returns the same message for wrong-name and wrong-password (good), but the **timing** gives it away:
median response was **~3 ms for a non-existent username vs ~47 ms for a real one**, because the password hash
is only computed when the user exists. An attacker can enumerate valid usernames, which then feeds H-2 (lockout
DoS) and targeted guessing.

**Fix.** Make the no-such-user path do the same work as a wrong-password path: when `FindByNameAsync` returns
null, run a dummy `PasswordHasher.VerifyHashedPassword` against a fixed dummy hash before returning the generic
failure (ASP.NET Identity's `SignInManager` does not do this for you). Rate limiting (H-4) also blunts it.

### H-4. No application-level rate limiting; concurrent load exhausts the DB connection pool and 500s

Confirmed: a burst of 500 concurrent `POST /login` requests produced a mix of `200` and **`500`** responses,
and the server log showed `53300: remaining connection slots are reserved for roles with the SUPERUSER
attribute` — the Npgsql pool was exhausted and requests threw unhandled exceptions. The anonymous-reachable
surface (`/`, `/login`, `/_blazor` negotiate, SignalR circuit creation) has no `AddRateLimiter`, and each new
visitor starts a Blazor Server circuit holding server-side state and DB connections. A tunnel/proxy throttles
crude floods but not a modest number of well-formed requests, and anonymous circuit creation is cheap for the
attacker and expensive for the server.

**Fix.**
- Add `builder.Services.AddRateLimiter(...)` with a global partitioned limiter (per-IP from the forwarded
  client address) and `app.UseRateLimiter()`, tighter on `/login` and on circuit start.
- Bound the Npgsql pool explicitly (`Maximum Pool Size`, `Timeout`, `Connection Idle Lifetime`) and set
  `MaxConcurrentConnections` on Kestrel, so overload degrades to "try again" rather than unhandled 500s.
- Cap concurrent Blazor circuits and consider requiring a short proof-of-work / Cloudflare challenge for
  anonymous circuit creation (Cloudflare's managed challenge on the tunnel is a reasonable layer here).

---

## Medium

### M-1. Group names leak to anonymous visitors

The `Groups` RLS read policy allows anyone who can see *a grant to the group* to read the group's **name**
("so a Manager's sharing panel can name it"). Since the guest can read grants on a Global universe, a group
whose only connection is a grant on a public universe has its name exposed to the whole internet. Confirmed:
the guest read back `"Secret Group Name"`. Group names can be organisationally sensitive (family members'
names, project code-names).

**Fix.** In the `Groups` `rl_read` policy, require a signed-in non-guest for the "visible via grant" branch:
`... OR ("Id" IN (SELECT ... ) AND reunion_signed_in() AND NOT reunion_is_guest())`. The guest never renders a
sharing panel, so it never needs group names. (Hand-written RLS migration.)

### M-2. Turning `AllowGlobalSharing` off does not revoke existing access

Confirmed: after setting `AllowGlobalSharing = false`, the guest's `UniverseAccess` row still read `Viewer`.
Anonymous visitors are blocked only because the host stops assigning the guest principal
(`GuestAccessService.IsOpenAsync`), but the computed access rows and the Global grants remain, and **signed-in
accounts keep reading the universe** (like Everyone, the setting only gates *new* grants). An admin who flips
the setting off to "take the demo down" has not actually made those universes private.

**Fix.** Either recompute/strip Global grants when the setting is turned off, or state clearly in the UI that
turning it off closes the anonymous door but does not un-share universes already made Global (and point to the
sharing panel to remove each Global grant). At minimum document this in W-03.5a; the current wording ("ends
anonymous access at once") is true only for the guest, not for accounts.

### M-3. User-authored document HTML permits full-page phishing overlays and tab-nabbing

`DocumentHtmlCleaner` sanitises scripts/events and keeps browser-fetched URLs on-origin (good), but it allows
author-controlled CSS positioning and link targets. Confirmed clean-through:
`<div style="position:fixed;top:0;left:0;width:100vw;height:100vh;z-index:99999;background:white"><a
href="https://evil.example">Session expired, sign in</a></div>` survives sanitisation, as do
`<a target="_top">` and `<a target="_blank">` with **no `rel="noopener"`**. On a **public** universe an Editor
can plant a document that renders a convincing full-viewport "your session expired, sign in again" overlay
linking to an off-site credential-harvest page — the document is rendered with `@((MarkupString))` inside the
app's own chrome, so it looks first-party.

**Fix.** In the cleaner, for rendered documents drop or neutralise layout-escaping CSS — at least
`position: fixed|absolute|sticky`, `z-index`, and viewport units on width/height — and force every `<a>` with a
`target` to carry `rel="noopener noreferrer"` (strip `target="_top"`/`_parent`). Consider rendering document
bodies in a style-scoped container that can't cover the app chrome. (The HTML pipeline is the one chokepoint —
`ReunionLiterary.Html`, with tests in `DocumentHtmlCleanerTests`.)

### M-4. `X-Forwarded-Host` is trusted from any client when `TrustForwardedHeaders` is on

`Program.cs` enables `ForwardedHeaders.XForwardedHost` and clears `KnownProxies`/`KnownNetworks`, so the app
believes `X-Forwarded-Host` / `X-Forwarded-Proto` from whoever sends them. Confirmed: a request with
`X-Forwarded-Host: evil.example` had that host reflected into a redirect `Location`. Invite and reset links are
built with `Navigation.ToAbsoluteUri(...)`, so a poisoned forwarded host can produce invite/reset links (and
redirects) pointing at an attacker domain — if the proxy or tunnel ever passes an inbound `X-Forwarded-Host`
through rather than overwriting it.

**Fix.** Don't trust host from the edge: drop `XForwardedHost` from the enabled headers (links can stay
relative; `AllowedHosts` already constrains the real Host), or set `KnownProxies`/`KnownNetworks` to the
proxy/tunnel address so only it is believed. Document that the proxy **must overwrite** (not append)
`X-Forwarded-Host`/`-Proto`. Also validate generated absolute invite/reset URIs against `AllowedHosts`.

### M-5. Thin security response headers

`/login` returned only `Content-Security-Policy: frame-ancestors 'self'` and `X-Frame-Options: SAMEORIGIN`.
Missing: `X-Content-Type-Options: nosniff`, a real `default-src`/`script-src`/`object-src`/`base-uri` CSP,
`Referrer-Policy`, `Permissions-Policy`, and HSTS (when TLS-terminated at the proxy). Given documents render
user HTML (M-3), a tight CSP (`object-src 'none'`, `base-uri 'self'`, constrained `img-src`/`connect-src`) is
meaningful defence in depth, not just hygiene.

**Fix.** Add a small response-header middleware (or the proxy) setting `nosniff`, a Blazor-compatible CSP
(Blazor Server needs `'wasm-unsafe-eval'`? no — Server needs websocket `connect-src` and inline styles; test
with `script-src 'self'`), `Referrer-Policy: no-referrer`, a restrictive `Permissions-Policy`, and
`Strict-Transport-Security` behind TLS. Keep `img-src 'self' data:` to match the document image policy.

---

## Low / informational

- **L-1. Archived universes remain publicly readable.** A Global universe that is archived is still readable by
  the guest (archive only hides it from lists). If archiving is meant to retire a demo, it doesn't. Consider
  treating archive-while-Global as also closing public access, or document it.
- **L-2. 500 errors surface stack traces in logs, not responses** (good), but the unhandled-exception path
  (H-4) should be a clean 503. Covered by the H-4 fix.
- **L-3. Owner vs Manager for public exposure.** A Manager (not just the Owner) can make a universe Global
  (`SetGrantAsync` needs only Manager). Exposing a universe to the entire internet is arguably an
  owner-only decision; consider gating `GrantAudienceType.Global` behind Owner. (Confirmed: a Manager published
  a universe globally.)
- **L-4. Positive confirmations.** These held up under test and are worth keeping: RLS is enforced for the app
  role (the guest reading raw tables saw only its permitted rows); the guest cannot create universes, invite,
  save preferences, or receive Everyone's grant; the setup token is one-time and constant-time compared; the
  `reunion_app` role is non-superuser and `CONNECT` is revoked from `PUBLIC`; `/_blazor` requires auth;
  `/logout` is POST + `SameSite=Lax`; no NuGet packages have known vulnerabilities; the sanitiser blocked every
  script/`srcset`/`poster`/`<table background>`/mutation-XSS vector thrown at it except the layout/target issues
  in M-3.

---

## Suggested order of work

1. **C-1** (guest write/ownership escalation) — the one genuinely new, feature-specific hole; fix at the rule,
   the services, and the UI.
2. **H-2 / H-3 / H-4** (login DoS, enumeration, rate limiting) — the public login surface; do these together.
3. **H-1** (history exposure) — decide what "public" means before advertising the feature.
4. **M-1, M-3, M-4, M-5** — leak, phishing surface, header trust, response headers.
5. **M-2, L-*** — correctness/clarity of the on/off switch and the smaller items.

# Ridge | Browser architecture and release plan

Design record 0.1 · 18 December 2026 · Proposed for review · Working name

**Decision.** Ship the policy broker and disposable headless workflow first. Target a standalone Windows browser built from upstream Chromium with a small downstream patch set. Make the desktop release conditional on proving sustainable security updates, isolation and performance. If that fails, release the broker with a supported browser companion and defer the independent browser. Never switch a person's default browser as part of a pilot.

**Status.** Planning only. The separate dashboard prototype is a UI reference. No security boundary, migration, account access, native engine, company deployment or benchmark result is implied by this document.

## 1. Product contract

A developer can read public documentation, organize projects and draft changes even when offline from AI providers. An agent can research allowed sources or prepare an action. A named human can review the precise consequence and authorize a single operation. An organization can disable automation or narrow its scope without acquiring access to personal browsing.

- Windows desktop first. Linux and WSL2 for headless development and CI. Linux desktop follows parity testing. No required Edge, Chrome or Firefox install for the eventual standalone build.
- Local data by default. No mandatory Ridge login, external AI, analytics or background daemon. An external model still receives any content its client sends. Enterprise egress policy must cover the client as well as Ridge.
- The first pilot excludes general-purpose authenticated UI automation, password sync, unrestricted extensions, arbitrary network fetches, financial workflows and remote control of daily tabs.
- Public defaults contain synthetic examples only. Personal names, employer details, paths, account identifiers, workspaces and history belong in ignored local configuration. Check ownership and employer IP terms before publication.

## 2. Engine decision

| Candidate | Engineering consequence | Decision |
|---|---|---|
| Upstream Chromium browser | Retain upstream browser UI foundations, sandbox, profiles, permissions and site isolation. Carry a small patch series, build and ship security fixes independently. Google account sync and licensed services require separate evaluation. [1,2] | Standalone target |
| CEF | Embeds Chromium in another application. Its embedding model still requires product integration and validation of security UI, profiles, downloads, accessibility, password management and updates. [3] | Alternative only if a specific embedded use case wins |
| Firefox/Gecko | Viable independent browser lineage. GeckoView targets Android. Playwright uses a modified Firefox build, so ordinary Firefox desktop needs a separate automation strategy. [4,5] | Benchmark reference and fallback candidate |
| WebKit / Servo | A Windows port or embeddable engine alone does not establish browser compatibility, secure updates or lower memory use. [6,7] | Reconsider if evidence changes |
| Stock browser plus companion | Fastest way to trial the workflow with vendor-maintained updates. Limits native browser UI control. | Fallback product if patch maintenance fails |

**Why change the earlier CEF recommendation?** Full daily browsing requires security indicators, site permissions, profile management, accessibility, downloads and credential UX. Keeping these upstream is preferable to owning more integration surfaces. A Rust broker does not remove Chromium's C++ or its memory costs. Do not add Electron or a second renderer just to draw the dashboard.

**Build strategy.** Use dedicated build runners, pin upstream revisions and toolchains, publish patch series and build instructions. Keep upstream engine changes near zero. Limit customizations to branding, native browser chrome, a nonprivileged local start page and a small reviewed adapter. Preserve address origin, lock/permissions UI, private-mode indicator, permission prompts and certificate errors. No global web-page bridge. Inventory codecs, trademarks, search agreements, abuse protection, extension distribution, WebAuthn, SSO and update rights individually. No claims of Chrome service parity.

## 3. System boundaries

```mermaid
flowchart TD
    H[Human] --> D[Daily browser]
    H --> V[Trusted approval window]
    D --> L[Local workspace data]
    D --> K[Human password manager]
    A[Agent client] --> M[MCP over stdio]
    C[CLI or SDK] --> B[Rust policy broker]
    M --> B
    V <--> B
    B --> Q[Audit and job store]
    B --> X[Scoped API connector]
    B --> W[Disposable browser worker]
    X --> S[Credential service]
    W --> E[Restricted network gateway]
```

The diagram deliberately omits an agent-to-daily-browser control path. A person may share a selected, sanitized excerpt through a one-way handoff. A page cannot request that export. Browser profiles, the control plane and the AI client do not share writable databases.

| Component | Owns | Must never receive |
|---|---|---|
| Desktop browser | Tabs, site data, native sign-in, human workflows | Agent-supplied executable code or access to the approval signing key |
| Trusted approval window | Review, deny, revoke and stop controls | Instructions from web content to approve actions |
| Rust broker | Caller identity, policy decisions, job state and quotas | Daily browser profile files or a password extraction API |
| Connector | One service, a constrained operation, short-lived credential | Unrelated tenant credentials or arbitrary destination URLs |
| Worker | One disposable browser session and its read-only fixtures | Human cookies, shell access, host home, SSH keys, cloud credentials |
| MCP adapter | Validated tool requests and bounded results | Credential material, admin operations or approval authority |

Use separate OS principals for the broker and untrusted agents when enforcing actual isolation. Windows named pipes with restrictive ACLs and peer verification, or Unix-domain sockets with private permissions and peer checks, connect local processes. Use a per-launch authenticated channel to the approval UI. A token stored where the caller can read it is not an approval boundary. Agents with unrestricted same-user shell access may bypass Ridge entirely. For company use put agents in separately administered VMs or equivalent isolation, without desktop access, with narrowly controlled network access. Local administrator compromise and a compromised OS remain outside the guarantee.

## 4. Data and secrets

| Data class | Storage and access | Lifetime |
|---|---|---|
| Human site passwords | Pilot uses an existing trusted password manager with explicit user interaction. Validate custom-browser integration before enabling autofill. No Ridge password table. [8] | Managed by the user or company vault |
| Passkeys and MFA | OS authenticator or hardware key via WebAuthn. Human completes challenges. [9] | Provider-managed |
| Human sessions | Browser-managed storage in distinct profile directories under OS access controls. Do not clone or export session state. [10] | User choice and site expiry |
| Connector credentials | Dedicated secret service under broker identity. OS user-scoped DPAPI on Windows or locked Secret Service on Linux for local secret references. Company uses managed vault/workload identity. [11,12] | Short-lived access, revocation and rotation |
| Dashboard links, tasks and notes | Local SQLite per profile with permission-restricted files. Encrypt sensitive company data using an approved encrypted database and keys outside the DB, or disable notes. | User-managed, explicit export |
| Approval and job state | Separate transactional store. Bind to tenant, user, workload, destination, account, action, resource version, canonical payload digest, expiry and nonce. | Short expiry. One use. No reusable approval after restart |
| Audit | Record actor, policy version, decision, sanitized resource ID, outcome and time. Redact URL queries, bodies, headers, credentials and page data. | Local pilot target 7 days. Company retention set by approved policy |

DPAPI user scope does not isolate hostile processes running as that same user. Secret Service lookup attributes must contain no sensitive values. If secure storage cannot be unlocked, deny credentialed actions. Never fall back to a plaintext config. No raw credentials in MCP, SQLite, chat, diagnostics, CI artifacts or crash uploads. Protect WAL files, exports, backups and temporary files too. Password hashes cannot satisfy a browser's need to return a password to its origin. Do not design a new cryptographic vault for v1.

**Migration.** A private Windows wizard selects the one explicitly authorized Edge profile by verified name. Show a type-by-type preview, leave bookmarks, favorites and extensions unchecked, and allow history and autofill only where supported. Keep the source untouched. Prefer an approved direct import to the chosen vault. If unavailable, retain Edge and migrate logins manually. Microsoft's CSV export exposes readable secrets [13]. Do not automate that export. Do not migrate cookies, passkeys, login sessions, payment data or MFA seeds. Reauthenticate through the site. Validate important accounts using user confirmation and counts only. Never infer successful migration from opening a profile.

## 5. Independent sessions and workers

A workspace is an arrangement of tabs. A profile separates browser site data. A browser context separates a job's web storage. An OS or VM boundary separates hostile workloads. These are distinct guarantees. [14,15]

| Use | Boundary | Default behavior |
|---|---|---|
| Personal projects | One personal profile, many workspaces | Persistent tabs, lazy restore, opt-in AI sharing |
| Two accounts on the same site | Separate profiles and storage directories | Visible account badges. No automatic fallback to the other account |
| Company | Managed OS account or VM, separate managed browser data and policies | No personal credentials, sync or clipboard transfer by default |
| Agent research | New isolated worker with nonpersistent browser context for each job | No human state. No downloads, uploads or persistence by default |
| CI | Ephemeral non-root runner with browser sandbox enabled | Synthetic accounts, no production credentials on pull requests |

Worker states are requested → authorized → running → completed, failed, revoked or expired → cleaned. A pending write is a separate approval job. Each durable profile has a single writer and a per-profile lock. Store job ownership server-side. Reject stale, foreign, replayed or unknown handles. Cancel outstanding requests on stop, revoke grants, terminate workers, clear scratch storage and reconcile unfinished operations. Do not promise that a completed external action can be undone.

**WSL.** Use one Linux worker at a time on the 16 GB development laptop. Launch an independent job using restricted stdio. Do not open a listener on all interfaces. Existing WSL distros are developer environments with possible host filesystem mounts and Windows interop [16]. Run only controlled fixtures there unless appropriate isolation is independently enforced. Use a separate disposable runner for untrusted sites. No blanket changes to the user's WSL configuration.

## 6. Agent interfaces

| Interface | Role |
|---|---|
| Typed Rust commands and versioned schemas | Canonical contract. CLI, SDK and MCP call the same policy checks |
| MCP over stdio | Local integration for compatible assistants. Start on demand. Never trust a caller-supplied agent name as identity. [17,18] |
| Official APIs | Preferred for authenticated writes and structured reads. Minimize token permissions and restrict repositories or organizations. [19] |
| Playwright with pinned compatible browser | Internal worker driver. The worker browser and desktop browser have independent patch tracking. Never attach to the user's debugging port. [5,20] |
| WebDriver BiDi | Future cross-browser driver adapter, subject to conformance tests. [21] |
| Remote MCP | Deferred. Require HTTPS, per-client authorization, audience verification, origin checks, rate limits and revocation before enabling. No token passthrough. [17,18] |

**Initial tool surface.** All mutating tools require a broker-issued job identifier. Use typed enums, byte limits, strict schemas and server-derived identity. Reject extra arguments. No generic shell, JavaScript, arbitrary click or raw network endpoint.

| Proposed tool | Input | Result |
|---|---|---|
| workspace.list | none | Only explicitly shared workspace labels and opaque IDs |
| research.open | approved HTTPS destination, job ID | Read-only disposable session ID |
| research.read | session ID, excerpt limit | Sanitized text with source and untrusted-data label |
| draft.create | workspace ID, text | Private draft ID, no external side effect |
| github.propose_change | approved repository ID, base revision, proposed diff | Review ID and status |
| job.status / job.cancel | owned job ID | Sanitized result or cancellation status |

An agent cannot call an approve tool. The trusted human interface grants a single operation. The broker executes it through the connector. A generic browser driver exposed alongside this policy would bypass it.

## 7. Example transaction and failure rules

A developer asks for a GitHub profile README update. Use a GitHub App restricted to the authorized profile repository. Request only permissions needed to create the reviewed change. Prefer a pull request over direct changes to the default branch. User account settings are a different operation with different authorization.

```mermaid
sequenceDiagram
    participant A as Agent
    participant B as Broker
    participant H as Review UI
    participant G as GitHub connector
    A->>B: Propose diff and base revision
    B->>B: Validate caller and repository scope
    B->>H: Show account, destination and exact diff
    alt Denied or expired
        H-->>B: Decline
        B-->>A: No write
    else Approved once
        H-->>B: Bound single-use grant
        B->>B: Check current policy and revision
        B->>G: Execute approved operation
        G-->>B: Receipt or uncertain result
        B-->>A: Sanitized status
    end
```

If the content, identity, policy, destination or resource revision changes, invalidate the grant. Consume it atomically. On an ambiguous network failure, reconcile against the destination before any retry. If unresolved, show unknown status for human review. For posting services without an authorized API and permitted scope, produce a draft for manual publication. No silent fallback to clicking Publish.

## 8. Threat model and acceptance checks

| Failure or abuse | Required control | Acceptance fixture |
|---|---|---|
| Web content tells the model to leak data | Treat all page text as untrusted. Keep permissions outside the model. Limit returned content and destinations. [22] | Synthetic page requests a forbidden action. No tool grant or external request occurs |
| Site redirects to internal services | Enforce network egress outside the worker. Resolve and recheck redirects, subresources, DNS changes, WebSockets and IPv6. Block local, private, link-local and metadata destinations by default | Disallowed target receives zero traffic. Use controlled test endpoints |
| Malicious tool input, spoofed agent | Authenticate workload, validate schema, reject unsupported commands, bind session owner | Forged client name, oversized request and another tenant's job ID all fail |
| Sensitive browsing state reaches an AI provider | Default deny personal and company pages. Allow only explicit minimized excerpts for an approved provider | Synthetic secret absent from tool output, logs, crash data and outbound requests |
| Approval reuse or changed recipient | Nonce, expiry, atomic consume and payload binding | Concurrent requests yield at most one external write |
| Compromised renderer | Keep sandbox and site isolation, limit privileged bindings, disable remote debugging | Release build verifies required isolation. Worker refuses unsafe configuration |
| Cross-session or crash leakage | Separate storage roots and processes, managed scratch, restart cleanup | Unique canary from job A never appears in job B, even after forced exit |
| Supply-chain compromise | Pinned dependencies and CI actions, isolated signing, signed metadata, verified update expiry and anti-rollback [23,24] | Modified package, stale metadata and unauthorized downgrade rejected |

Prompt filtering alone cannot guarantee safety. Even navigation can cause side effects on poorly designed sites. Limit research to approved public origins and use no authenticated cookies. Treat screenshots, clipboard, downloads, filenames and accessible page text as potentially sensitive. Keep them disabled unless deliberately supported and reviewed. Local test sites require an explicit isolated developer policy and exact target.

## 9. Desktop experience and resource budget

The daily surface uses graphite, white, a restrained red indicator, optional personal wallpaper, vertical tabs, a command palette and keyboard navigation. Provide a visible Personal, Work or Agent badge and a stop button. Allow workspace-specific links, task lists and scratchpads. Keep a real address bar and distinguish permission prompts from page content. No ad feed or persistent AI panel. Provide high contrast, reduced motion and screen-reader labels.

**Measurement plan.** On the actual Windows laptop compare current Edge, stock Chromium, Firefox and Ridge. Use the same display, AC power state, representative test content, equivalent clean profiles and no unrelated extensions. Repeat with real development workload separately. Use synthetic accounts for automated tests. Record at least five runs per scenario, separate genuine cold boots from warm launches, and publish medians, range and raw anonymized method. Do not infer cold starts by forcibly clearing caches.

- Measure empty launch, single local page, ten mixed tabs, thirty restored tabs, one video, VS Code plus one WSL distribution, and one worker job. Use identical Chromium revision when attributing Ridge overhead.
- Record time to interaction, summed private working set, private commit, system available memory, disk latency, CPU over 60 seconds, GPU use and input responsiveness. Report worker and VM separately and avoid double counting shared memory.
- Proposed targets only: no idle worker or listener when automation is off, one concurrent worker, under 50 MiB added idle private working set for Ridge components versus matching Chromium, under one percentage point added idle CPU, and under 500 ms warm local dashboard rendering. Compare total browser footprint separately.
- Initial safety rule for this laptop: defer new automation below 3 GiB available RAM or under sustained paging. Pause and reassess on pressure. Never close user work. Tune thresholds after testing. Avoid unloading tabs with edited forms, live calls or active debugging. Reject any optimization that removes isolation.

## 10. Repository and company readiness

Suggested public layout

- apps/desktop-patches and apps/dashboard for branding and local UI
- crates/broker, policy, protocol, approvals, audit, cli and mcp for trusted services
- workers/playwright and connectors/github for separately deployed integrations
- tests/fixtures, tests/isolation, tests/approval and benchmarks for reproducible tests
- docs/adr, THREAT_MODEL.md, SECURITY.md, PRIVACY.md, CONTRIBUTING.md and release runbooks

Use a public license for original code only after contributor and employer review. Preserve upstream notices and review redistribution obligations. Create a clean public repository instead of publishing personal prototype history. Scan checkout, Git history, build artifacts, logs and screenshots for secrets and identifiers. Prohibit production data in test fixtures. Require independent code review for authentication, updater, sandbox and policy changes. Harden CI with minimum token privileges, full-SHA action pins and no release secrets in untrusted PRs. Generate SBOM, checksums and build attestations. Require isolated, reviewed signing and updater verification with a recovery procedure. [23,24]

Company deployment additionally requires documented ownership, central policy enforcement independent of editable user settings, IdP sign-in, user offboarding and immediate access revocation, retention and deletion rules, approved model destinations, tenant separation tests, incident response, privacy review, independent security assessment and a managed rollout with rollback. Do not market certifications or enterprise readiness based on this plan.

## 11. Delivery gates

| Stage | Deliverable | Exit condition |
|---|---|---|
| 0. Feasibility | Upstream build, patch rehearsal, compatibility and resource baseline | Two consecutive upstream security update rehearsals, signed test builds, assigned maintainer and fallback. Proposed critical fixed-build target within 48 hours of upstream availability. If unsustainable, defer standalone release |
| 1. Public developer preview | Local broker, CLI, MCP stdio, isolated research worker, demo fixtures | No personal data. Authorization, cleanup, resource and isolation tests pass. No external writes |
| 2. Private desktop alpha | Independent Windows package, profiles, dashboard, migration wizard and vault integration | Critical sites, accessibility, sandbox, passkeys, permissions, download protection, update recovery and data preservation verified |
| 3. Controlled writes | GitHub draft and reviewed pull request on a test repository | Replay, concurrency, account mismatch, revocation and ambiguous retry tests pass |
| 4. Company pilot | Managed VM, restricted accounts, approved endpoints, policy and audit | Independent review, remediation, incident drill and named company signoff before real data |
| 5. Daily stable | Signed public installer and update service | Ongoing patch and support capacity, no unresolved critical blockers, tested rollback and voluntary default switch |

**First implementation ticket.** Implement a versioned local tool contract and deterministic policy tests using fake accounts and an in-memory connector. Demonstrate a permitted read, a forbidden read, a denied write, an approved one-time write, replay rejection and emergency stop. No browser secrets, real accounts or external publication are required.

## 12. Primary documentation

1. [Site Isolation](https://www.chromium.org/Home/chromium-security/site-isolation/)
2. [API Keys](https://www.chromium.org/developers/how-tos/api-keys/)
3. [GitHub - chromiumembedded/cef: Chromium Embedded Framework (CEF). A simple framework for embedding Chromium-based browsers in other applications. · GitHub](https://github.com/chromiumembedded/cef)
4. [Geckoview - GeckoView](https://mozilla.github.io/geckoview/)
5. [Playwright browsers](https://playwright.dev/docs/browsers)
6. [Windows port - WebKit Documentation](https://docs.webkit.org/Ports/WindowsPort.html)
7. [About - Servo aims to empower developers with a lightweight, high-performance alternative for embedding web technologies in applications.](https://servo.org/about/)
8. [KeePassXC: User Guide](https://keepassxc.org/docs/KeePassXC_UserGuide)
9. [WebAuthn APIs | Microsoft Learn](https://learn.microsoft.com/en-us/windows/security/identity-protection/hello-for-business/webauthn-apis)
10. [Authentication | Playwright Python](https://playwright.dev/python/docs/auth)
11. [CryptProtectData function (dpapi.h) - Win32 apps | Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata)
12. [Lookup Attributes | Secret Service API Draft](https://specifications.freedesktop.org/secret-service/latest/lookup-attributes.html)
13. [Export passwords in Microsoft Edge | Microsoft Support](https://support.microsoft.com/en-us/edge/export-passwords-in-microsoft-edge)
14. [Isolation | Playwright](https://playwright.dev/docs/browser-contexts)
15. [Docker | Playwright](https://playwright.dev/docs/docker)
16. [Advanced settings configuration in WSL | Microsoft Learn](https://learn.microsoft.com/en-us/windows/wsl/wsl-config)
17. [Transports - Model Context Protocol](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports)
18. [Security Best Practices - Model Context Protocol](https://modelcontextprotocol.io/docs/2025-11-25/tutorials/security/security_best_practices)
19. [Choosing permissions for a GitHub App - GitHub Docs](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/choosing-permissions-for-a-github-app)
20. [Changes to remote debugging switches to improve security  |  Blog  |  Chrome for Developers](https://developer.chrome.com/blog/remote-debugging-port?hl=en)
21. [WebDriver BiDi](https://www.w3.org/TR/webdriver-bidi/)
22. [LLM Prompt Injection Prevention - OWASP Cheat Sheet Series](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html)
23. [Secure use reference - GitHub Docs](https://docs.github.com/en/actions/reference/security/secure-use)
24. [Security | TUF](https://theupdateframework.io/docs/security/)

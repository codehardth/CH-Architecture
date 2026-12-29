# Roadmap

[ภาพรวม](README.md) · [การเปลี่ยนแปลงที่เข้า main แล้ว](CHANGELOG.md) · [ผลการทดลอง](research/README.md)

[Product Development](#product-development) · [R&D](#research)

Product Development turns verified checks into supported tooling. R&D continues in parallel. Each capability moves into the product with a documented scope, regression cases and a test against the packaged consumer experience. An experiment's results describe its fixtures, not release readiness.

## Product Development

[Usage](docs/use-cases.md) · [Architecture](docs/architecture.md) · [CLI](docs/cli-reference.md) · [CI](docs/ci-cd.md)

Check a C# solution graph or one Core project. [Product sources](src/product/) · [Build, test and release](docs/product.md) · [User guide](docs/getting-started.th.md)

| ID | Priority | Deliverable | Status |
|---|---|---|---|
| DEV-01 | Critical | Separate the pure policy Core, CLI shell and analyzer packaging. Build without POC sources. | Implemented for FCIS |
| DEV-02 | Critical | Version and verify a matched NuGet tool and analyzer. Test clean installs on .NET 10 and 11 before publishing. | [Internal Preview 2 published](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) · CLI and analyzer on GitHub Packages |
| DEV-03 | Critical | Provide one CLI for policy selection, consistent diagnostics and exit codes across rule families. | [Purity and project references](docs/policy-reference.md#policy-selection) for one Core |
| DEV-04 | Critical | Publish an `architecture.yaml` schema with validation and editor IntelliSense. | [Schema v1](src/product/schemas/architecture.v1.schema.json), [VS Code and CLI validation](docs/policy-reference.md#editor-and-validation) |
| DEV-05 | Critical | Check multiple projects in a solution and enforce dependency direction across them. | [Direct references and cycles](docs/policy-reference.md#solution-dependencies) in .sln and .slnx |
| DEV-06 | Critical | Create and update a baseline of existing findings with stable identities. | [Create, diff and update](docs/baseline.md#finding-baselines) for Core and solution checks |
| DEV-07 | High | Compare PR findings against the base revision and gate new violations. | [PR gate](docs/ci-cd.md#pull-request-gate) for Core and solution commits |
| DEV-08 | High | Ship reusable consumer workflows for GitHub Actions and Azure DevOps. | [Reusable CI templates](docs/ci-cd.md#reusable-consumer-templates) for PR, merge queue and branch builds |
| DEV-08B | High | Check Product with its own packaged CLI and analyzer. | [Product self-hosting](docs/product.md#product-self-hosting) with Core and solution baselines, an independent PR gate and JSON/SARIF evidence |
| DEV-09 | High | Generate a navigable HTML report from the same results as JSON and SARIF. | [Offline reports](docs/cli-reference.md#html-reports) for check, gate and validate with filters, location links and JSON export |
| DEV-10 | High | Require a reason and expiry for policy exceptions and flag expired entries. | [Time-limited exceptions](docs/policy-reference.md#time-limited-exceptions) for direct references and individual Core warnings |
| DEV-11 | Medium | Surface diagnostics and configuration help in IDEs, starting with VS Code. | [VS Code preview](docs/getting-started.th.md#vscode) with CLI diagnostics, policy help and opt-in validation on save |
| DEV-12 | Medium | Aggregate versioned results across repositories in a team dashboard. | [Offline team dashboard](docs/dashboard.md) for versioned check and gate reports |

### FCIS adoption

The [DEV-14 guidance](docs/diagnostics.md#clock-read) uses existing FC012 and FC012U decisions. Evaluate it against the [FCIS benchmark](#fcis-validation) before claiming accuracy on existing domains. Each capability needs a packaged consumer test before release.

| ID | Priority | Deliverable | Acceptance criteria |
|---|---|---|---|
| DEV-13 | High | Automatic entity discovery | [DEV-13A–E](docs/discovery.md) · Entity and value object ranking, configurable roots, ownership and conflicts, digest-approved YAML preview, offline HTML and JSON. [Packaged regression cases](tests/product/discovery.py). Independent benchmark validation pending. |
| DEV-14 | High | Actionable diagnostics and remediation | Show rule, category, member, location, operation and evidence. Separate confirmed calls from possible impact. Include a fix and a test. [Clock reads](docs/diagnostics.md#clock-read) implemented for CLI, JSON, SARIF, HTML and VS Code. Cross-project validation pending. |
| DEV-14B | High | Explain ID generation, random draws, external mutations, mutable global state and unresolved calls. | [Five guidance categories](docs/diagnostics.md#effect-guidance) in the same outputs, with executable fixes and controls. Cross-project validation pending. |
| DEV-15 | Medium | Analyzer accuracy dashboard | [Offline HTML and JSON](docs/dashboard.md#accuracy) compare analyzer versions per policy and fixture revision. Includes reviewed counts, false positives, missed violations, unresolved findings, elapsed time, peak memory and missing evidence. Standalone or embedded in DEV-12. |
| DEV-16 | Medium | Legacy project adoption assistant | [DEV-16A–E](docs/adoption.md) · Project readiness and first scan, entity review, guarded first baseline, comparison and PR gate guidance in text, JSON and offline HTML. [Packaged regression](tests/product/adoption.py) covers new external writes and read-only previews. |

### Agent integration and product validation

| ID | Priority | Deliverable | Acceptance criteria |
|---|---|---|---|
| DEV-17 | Critical | [AI coding agent integration and guardrails](docs/agents.md) | A · bounded deterministic LLM output. B · baseline additions and PR comparisons. C · protected files and suppression review. D · local hooks and at most three repair attempts. E · [packaged regression and workflow tests](tests/product/agent.py). |
| DEV-18 | Critical | [Research integration and real-world validation](#dev-18-research-integration-and-real-world-validation) | DEV-18A–E shipped in [Preview 2](https://github.com/codehardth/CH-Architecture/releases/tag/v0.1.0-preview.2). The two-repository pilot and independent labels are still open. |
| DEV-19 | High | Performance and incremental analysis | Use pilot timings to select bottlenecks. Compare cold and warm scans on one runner. Require parity with full scans after source, policy, reference and toolchain changes. |
| DEV-20 | High | Architecture Graph Explorer | Read-only navigation from project dependencies and calls to effect evidence. Show unresolved edges and coverage. Validate graph contracts before adoption. |
| DEV-21 | High | DDD boundary enforcement | Validate ownership and cross-aggregate writes on reviewed cases before enabling opt-in rules. Keep uncertain ownership visible and Strict defaults intact. |
| DEV-22 | High | Public release and community adoption | English and Thai quick starts, reviewed public NuGet distribution, verified upgrade and rollback, example agent repair and an approved pilot case study. |
| DEV-23 | High | [Preview 3 adoption friction](#dev-23-preview-3-adoption-friction) | Planned · remove the friction found in the first guided Preview 2 adoption without hiding a finding that blocks today. |

### DEV-18 research integration and real-world validation

**Shipped in Preview 2. The pilot is open.** Compare the installed CLI and analyzer with the [Preview 1 release](https://github.com/codehardth/CH-Architecture/releases/tag/v0.1.0-preview.1). Use research results to select regression cases. Measure the shipping packages independently.

| Work | Research inputs | Acceptance criteria |
|---|---|---|
| DEV-18A · Aggregate root discovery | [DDD06](research/ddd/poc-ddd06/README.md) and [DDD06A–C](#aggregate-root-recognition) | Report marker, inheritance, identity, state transition and repository lifecycle evidence separately. Exercise custom markers, generic bases, roots without markers and marker-only controls. Explain conflicts and show which projects were analyzed. |
| DEV-18B · Collection ownership | [DDD06D](research/ddd/poc-ddd06d/README.md), [DDD06E](research/ddd/poc-ddd06e/README.md) and [DDD16](research/ddd/poc-ddd16/README.md) | Trace allocation, factory returns, local aliases, private helpers and insertion into the owner. Show why an edge remains unresolved. Test borrowed children, escapes, reassignment and shared ownership. Reduce unresolved cases without introducing false ownership claims. |
| DEV-18C · Entity mutation | [14F](research/fcis/poc-14f/README.md), [14J](research/fcis/poc-14j/README.md) and [DDD07](research/ddd/poc-ddd07/README.md) | Distinguish self-writes, inherited storage, child writes and external mutations. Only proven self-writes on explicitly approved entities qualify for Pragmatic review. Preserve blocks on external and cross-aggregate writes. Keep broader boundary enforcement in DEV-21. |
| DEV-18D · Strict and Pragmatic preview | [14H](research/fcis/poc-14h/README.md) and [DDD16 evidence](research/ddd/poc-ddd16/results/evidence.json) | Compare the same revision with a proposed entity selection. Explain each severity change and count additions, removals and unresolved findings separately. Leave project files, policy, baseline and the active gate verdict unchanged. |
| DEV-18E · Adoption reports and packaged regressions | [DEV-15](docs/dashboard.md#accuracy), [DEV-16](docs/adoption.md) and [benchmark criteria](#benchmark-and-acceptance-criteria) | Show rule and category together, keep counts legible on narrow screens and explain why a high-scoring type still needs review. Test HTML and JSON parity, including repeated writes and a clock read on the same line as a state change. Report per-version deltas and the pilot decision. |

**Release checks.** Keep Strict as the default. On the frozen inputs no Strict block may disappear. Each review that disappears needs a recorded reason and a regression test, for example a copied list that FC012U could not verify. Discovery alone grants no exceptions. Confirm that clock reads, ID generation and previously blocked mutations remain visible and blocking. Run positive and negative controls with the installed package pair on .NET 10 and 11. Publish `v0.1.0-preview.2` separately through the [DEV-02 release process](docs/product.md#release-procedure) after review.

#### DEV-18 pilot

Replay both private solutions against Preview 1 and the candidate on the same runner. Pin source revisions, policies, SDKs and package hashes. Record build and binding coverage, elapsed time and peak memory. Have domain reviewers independently label flagged and unflagged sites, roots and ownership edges. Report misses, false alarms, unresolved cases and unlabeled cases per rule and profile. Keep private names and source evidence outside the public repository. A move from block to review alone does not establish a false positive.

**Proposed DEV-18 pilot criteria** over 4–8 weeks, at least 50 PRs across two repositories and 30 agent repair cases. Target less than 10% false alarms among reviewed findings, zero missed required blocks on labeled critical cases, all seeded control changes detected, at least 70% verified repairs within three attempts without weakening controls, at least 99% complete scans and setup within 10 minutes. Measure p95 fast and deep checks against 2 and 30 seconds on the same runner. Record sample sizes, team willingness to adopt again and exceptions. Missing evidence stays unknown. These are targets, not measured results.

Keep IAM, messaging, database and external integrations in R&D. Defer additional editor, dashboard and MCP features until pilot feedback supports them.

### DEV-23 Preview 3 adoption friction

**Planned for `v0.1.0-preview.3`.** The first guided adoption of Preview 2 ran on one private Domain project. Its counts match the sample frozen in [POC-14H](research/fcis/poc-14h/README.md), so this is new evidence about usability and not a second accuracy sample.

| Step | Observed |
|---|---|
| First scan, Strict | 713 blocking and 107 unresolved findings |
| Pragmatic with six approved entities | 393 blocking, 320 in review, 107 unresolved. Nothing added or removed. |
| First agent repair | Three clock reads removed. `gate` reported 0 added, 3 resolved and 9 moved. |
| Same repair in `baseline diff` | The nine moved findings appeared as additions and asked for a human review. |

#### Preview 3 scope

Each item is a separate pull request.

| Work | Problem | Acceptance criteria |
|---|---|---|
| DEV-23A · Moved findings in baselines | Adding a parameter renames the member in the baseline key. `baseline diff` then reports old findings as new, and `update` needs `--accept-new`, which would also accept a real addition. | Pair findings with the same rule, severity, file and digest when only the member changed, and show them as moved. Accept a moved-only `update` without `--accept-new`. Keep the snapshot format. A renamed file stays an addition, because the digest includes the path. Test a signature change together with a real addition, repeated occurrences and an identical violation that replaces an old one. |
| DEV-23B · Agent instructions | An agent told to edit only on `FIX_CODE` refused a change that the owner had asked for. The [agent guide](docs/agents.md) now limits that rule to the repair loop, but still says to stop at the first review and does not say what happens to requested work. | A review result never stops a requested change, and the agent reports it at the end. Keep the ban on editing policy, baseline, suppressions and CI, and the limit of three repairs. Ship one text for `AGENTS.md` that `CLAUDE.md` can import. Run a requested edit and an attempt to weaken a control with at least two agents and record both results. |
| DEV-23C · Read-only views of owned lists | 24 of the 107 unresolved findings are `List<T>.AsReadOnly()` calls. All 24 are getters over a private list field. | Accept the call only where a member returns a view of a private list field of its own object. The view is live, so keep the review when a method returns a view of a local list that it also changes, as in the `View` case of [POC-14J](research/fcis/poc-14j/README.md). Later writes to the field keep their own finding. Record the reason for each review that disappears. |
| DEV-23D · Implicit base constructors | A class can run an impure base constructor that its source does not name. | Finish [PR 107](https://github.com/codehardth/CH-Architecture/pull/107). It adds findings, so describe the baseline change in the release notes. |

#### Research before a later preview

These items move a finding from block to review or change what may run without the installed package. None of them ships in Preview 3.

| Work | Question | Evidence needed |
|---|---|---|
| DEV-23E · Changes to an owned list | Pragmatic blocks an entity that adds to its own private list. The sample has 31 list changes. Can the ownership evidence from [DEV-18B](#dev-18-research-integration-and-real-world-validation) support a review instead? | POC-14J blocks these on purpose. Show that an approved entity owns the list and its elements. Borrowed elements, a list received from a caller, an escaped reference and an unresolved owner must still block. Strict does not change. |
| DEV-23F · Setters that only store a value | A hand-written setter such as `private set => _total = value;` blocks, while an automatic property goes to review. In the sample this affects 13 writes through such members and nine setter bodies in the six entities. | Treat the setter as storage only when its whole body assigns `value` to a field of the same object. Validation, events, virtual or partial members, conversions from unanalyzed code and any second statement must still block. |
| DEV-23G · Trial without repository changes | `init` adds a package reference and a policy. A team that did not choose the tool then sees both. Can one developer use a baseline and compare commits without them? | `adopt` already scans with the bundled analyzer, and that analyzer is deliberately kept out of `check`, `gate` and `baseline`. Decide where trial files live, label every trial result and make sure it can never satisfy a CI gate. Require the same findings as the installed package and an unchanged `git status`. |

**Release checks.** Apply the [DEV-18 release checks](#dev-18-research-integration-and-real-world-validation). Compare Preview 2 and the candidate on the POC-14H sample under Strict and the same Pragmatic selection. No blocking finding may disappear. Among reviews, only the read-only views described in DEV-23C may disappear. Upgrade a Preview 2 baseline with the installed package pair on .NET 10 and 11, and list every added, resolved and moved finding. Publish through the [DEV-02 release process](docs/product.md#release-procedure) after a separate approval.

### Release targets

These versions describe planned scope. A completed development item can be available as a CI artifact before a tagged release. See the [distribution guide](docs/product.md#release-procedure).

| Target | Scope |
|---|---|
| v0.1.0 | Product layout, NuGet packages, a single-project FCIS CLI with direct reference checks and the policy schema |
| v0.2.0 | Solution checks and dependency rules across projects |
| v0.3.0 | Baselines, PR gate and consumer CI templates |
| v0.4.0 | HTML reports and time-limited exceptions |
| v0.5.0 | Plugin SDK after research validation. CLI agent output and local hooks shipped in Preview 1 with DEV-17 |
| v1.0.0 | Stable API, policy compatibility and production support criteria |

<a id="research"></a>
## R&D

[Research sequence](#research-sequence) · [FCIS](#fcis-validation) · [Cross-layer FCIS](#cross-layer-fcis-validation) · [Method purity](#method-purity-contracts-and-inference) · [DDD](#domain-driven-design-track) · [Graph](#architecture-graph-track) · [Framework](#framework-implementation) · [AI](#ai-coding-and-architecture-governance) · [Database](#database-track) · [Messaging](#messaging-track) · [IAM](#identity-and-access-management-track) · [Discovery](#architecture-discovery-track) · [SonarQube](#sonarqube-community-build-track)

### Research sequence

This sequence connects the messaging experiments with Discovery and IAM. Discovery comes before the first IAM checks so that route and provider evidence can be reused. Track priorities below describe the impact of each question.

| Order | Experiment | Evidence to collect |
|---|---|---|
| 1 | [POC-MQ07 · Ordering and concurrency](research/messaging/poc-mq07/README.md) | [Fixture results](research/messaging/poc-mq07/results/outcomes.md) cover competing Wolverine consumers, retries, worker changes and redelivery. |
| 2 | [POC-MQ08 · Sagas and distributed transactions](research/messaging/poc-mq08/README.md) | [Fixture results](research/messaging/poc-mq08/results/outcomes.md) compare checkout state against committed stock and payment effects at each checkpoint. |
| 3 | [POC-DISC01 · Discovery model](research/discovery/poc-disc01/README.md) | [Fixture results](research/discovery/poc-disc01/results/outcomes.md) preserve all 23 MQ06 decisions after a graph round trip. DISC02 extends the endpoint sample. |
| 4 | [POC-DISC02 · ASP.NET Core endpoints](research/discovery/poc-disc02/README.md) | [442 requests](research/discovery/poc-disc02/results/outcomes.md) compare inherited, default, fallback and anonymous behavior across controllers and Minimal APIs. |
| 5 | [POC-DISC03 · Keycloak configuration](research/discovery/poc-disc03/README.md) | [Keycloak 26.8.4 round trip](research/discovery/poc-disc03/results/keycloak.json) preserved the synthetic application configuration. The wider realm needs review for unsupported mappers. |
| 6 | [POC-IAM01 · Authentication boundary](research/iam/poc-iam01/README.md) | [132 requests and 47 controls](research/iam/poc-iam01/results/outcomes.md) check scheme selection and JWT validation without YAML. A separate Keycloak run exercises two audiences. |
| 7 | [POC-IAM02 · Endpoint authorization](research/iam/poc-iam02/README.md) | [297 requests and 42 controls](research/iam/poc-iam02/results/outcomes.md) compare effective requirements with optional conventions and expiring exceptions. |
| 8 | [POC-MQ09 · Architecture drift](research/messaging/poc-mq09/README.md) | [34 comparisons](research/messaging/poc-mq09/results/outcomes.md) combine Wolverine traffic and RabbitMQ bindings with 72 broker permission probes. |
| 9 | [POC-MQ10 · Failure injection and recovery](research/messaging/poc-mq10/README.md) | [21 cases](research/messaging/poc-mq10/results/outcomes.md) follow in-flight reservations through a worker kill, a RabbitMQ outage, restart and replay with the same and new message IDs. |
| 10 | [POC-DISC04 · RabbitMQ topology discovery](research/discovery/poc-disc04/README.md) | [18 deployments](research/discovery/poc-disc04/results/outcomes.md) compare single-vhost definitions and verify the predicted destinations against 37 initial and 19 dead-letter deliveries. |
| 11 | [POC-DISC05 · Wolverine and MassTransit discovery](research/discovery/poc-disc05/README.md) | [17 deployments](research/discovery/poc-disc05/results/outcomes.md) link runtime routes and handler registrations to 19 receipts. The same durable queue supported three Wolverine processing modes. |
| 12 | [POC-DISC06 · Convention and exception resolution](research/discovery/poc-disc06/README.md) | [46 targets in 20 snapshots](research/discovery/poc-disc06/results/outcomes.md) compare built-in checks, scoped rules and time-limited exceptions across HTTP and messaging. |
| 13 | [POC-DISC07 · Cross-source architecture matching](research/discovery/poc-disc07/README.md) | [24 comparisons](research/discovery/poc-disc07/results/outcomes.md) retain unmatched route, role, listener and queue evidence. |
| 14 | [POC-IAM03 · Keycloak configuration and role mapping](research/iam/poc-iam03/README.md) | [14 service accounts](research/iam/poc-iam03/results/outcomes.md) test real tokens against projected grants and intended permissions. |
| 15 | [POC-IAM04 · Cross-layer permission consistency](research/iam/poc-iam04/README.md) | [150 paired calls](research/iam/poc-iam04/results/outcomes.md) compare ASP.NET Core and Wolverine authorization, including controls where both paths are too permissive. |
| 16 | [POC-IAM05 · Resource ownership and authorization](research/iam/poc-iam05/README.md) | [12 pairs](research/iam/poc-iam05/results/outcomes.md) compare HTTP and broker-backed observations. |
| 17 | [POC-IAM06 · Multi-tenant isolation](research/iam/poc-iam06/README.md) | [18 pairs](research/iam/poc-iam06/results/outcomes.md) compare HTTP and broker-backed observations. |
| 18 | [POC-IAM07 · Service-to-service authorization](research/iam/poc-iam07/README.md) | [11 pairs](research/iam/poc-iam07/results/outcomes.md) compare HTTP and broker-backed observations. |
| 19 | [POC-DISC08 · Architecture snapshot and drift detection](research/discovery/poc-disc08/README.md) | [19 comparisons](research/discovery/poc-disc08/results/outcomes.md) distinguish moved origins, scoped changes and evidence gaps across four providers. |
| 20 | [POC-IAM09 · Privilege escalation and permission drift detection](research/iam/poc-iam09/README.md) | [21 transitions](research/iam/poc-iam09/results/outcomes.md) compare effective grants across 16 Keycloak profiles with reviewed exceptions. |
| 21 | [POC-AI04 · Architecture drift detection](research/ai/poc-ai04/README.md) | [13 Git revisions](research/ai/poc-ai04/results/outcomes.md) track direct dependencies, grants and approved risk episodes across a synthetic history. |
| 22 | [POC-IAM08 · OAuth 2.0 and OIDC client configuration](research/iam/poc-iam08/README.md) | [26 registration checks](research/iam/poc-iam08/results/outcomes.md) test grant and callback settings. Live controls include a browser S256 exchange. |
| 23 | [POC-IAM10 · Runtime policy validation with Keycloak](research/iam/poc-iam10/README.md) | [24 HTTP requests](research/iam/poc-iam10/results/outcomes.md) separate challenges, forbids and handler calls. Two weaker write controls admitted unintended callers. |
| 24 | [POC-IAM11 · Fine-grained authorization and ABAC](research/iam/poc-iam11/README.md) | [21 approval cases](research/iam/poc-iam11/results/outcomes.md) cover subject, invoice and environment evidence including missing values and boundary amounts. |
| 25 | [POC-IAM12 · Identity provider abstraction](research/iam/poc-iam12/README.md) | [43 paired decisions](research/iam/poc-iam12/results/outcomes.md) compare Keycloak and OpenIddict with missing capability and extra scope controls. |

### Research status

**Self-check** · [POC-CORE06](research/core/poc-core06/README.md) checks the framework’s project boundaries and runs the packaged CLI against its three Core projects. The [CORE05 experiment](research/core/poc-core05/README.md) tested packaging. Use the [product artifact](docs/getting-started.th.md#install) for new installations. [POC-AI01](research/ai/poc-ai01/README.md) and [POC-AI02](research/ai/poc-ai02/README.md) are complete. POC-12 remains deferred. The existing POC-04 gate remains available independently.

| Stage | Experiment | Research question |
|---|---|---|
| POC-12 | GraphQL contracts · Deferred (low) | Which schema changes invalidate actual queries, mutations or subscriptions? |
| POC-14 | Real-world validation · High | Measure detection rates, false positives, coverage gaps and [installation effort](#five-minute-installation-goal) in existing applications. |
| [POC-14A](https://github.com/codehardth/CH-Architecture/pull/30) | Generated code and object initialization · Complete | Summarize generator output, retain counts for accepted generators, distinguish construction from mutation and verify physical source identity under `#line`. |
| [POC-14B](research/fcis/poc-14b/README.md) | Entity mutation and purity profiles · Fixture verified | [24 cases](research/fcis/poc-14b/results/evidence.json) produced 25 findings in each profile. Pragmatic moved four to review and keeps ordinary builds working. Strict remains the default. |
| [POC-14C](research/fcis/poc-14c/README.md) | Large reports · Fixture verified | [13 cases](research/fcis/poc-14c/results/evidence.json) keep the decision and counts past the old 1 MiB limit. Reports over 16 MiB become a summary per file and rule. Incomplete results never pass. |
| [POC-14D](research/fcis/poc-14d/README.md) | Central package management and .NET 10 SDK · Verified | [20 cases](research/fcis/poc-14d/results/evidence.json) cover installation, restore and analyzer version checks on a runner with only .NET 10. |
| POC-15 | AI agent integration | Can Claude Code and Codex use the same policy and diagnostic paths during edits and review? |

[The first domain trial](https://github.com/codehardth/CH-Architecture/pull/30) reported 956 hand-written findings after separating generator output and initialization. The author identified 737 as entity state changes. These counts are a starting point for POC-14B. Establish ground truth before claiming a false-positive rate. The trial used a copy with central package management removed.

### FCIS validation

A second trial on a private C# Domain project found two different reasons for a noisy report. Policy determines which entity writes need review. The analyzer also requests review for operations as simple as reading a named tuple field. Measure the two effects separately.

POC-14H froze both samples. Replays after 14I and 14J preserved all 682 original errors or entity reviews. Unresolved findings fell from 182 to 107 per profile and 31 collection writes gained a block. Entity discovery informs the inheritance tests, and time handling can proceed independently. Repeat the benchmark after each change.

```mermaid
flowchart TD
    H["14H · Freeze benchmark"] --> I["14I · Tuple and BCL"]
    H --> J["14J · Collection ownership"]
    H --> E["14E · Entity discovery"]
    E --> F["14F · Inherited state"]
    H --> G["14G · Time dependencies"]
    I --> R["14H · Regression check"]
    J --> R
    F --> R
    G --> R
    R --> P["Packaged consumer tests"]
```

| Experiment | Priority | Evidence |
|---|---|---|
| [POC-14H · Real-world benchmark and regression](research/fcis/poc-14h/README.md) | High | Domain replay verified across three policies. The 17-project sample is pinned. Its original solution build failed, so cross-layer coverage remains open. |
| [POC-14I · Tuple and pure BCL API recognition](research/fcis/poc-14i/README.md) | High | 14 fixture cases passed under both policies. The private replay removed 18 tuple reviews and two Guid formatting reviews while retaining 116 restricted calls. |
| [POC-14J · Collection ownership and escape analysis](research/fcis/poc-14j/README.md) | High | 26 fixture cases passed under both policies. Direct external writes block, while captures, live views and uncertain aliases need review. |
| [POC-14E · Entity discovery and classification](research/fcis/poc-14e/README.md) · Research verified | High | Rank candidates using base types, interfaces, identity, state changes, aggregate structure and available ORM mappings. Compare with reviewed entities and value objects. Measure missed candidates and incorrect suggestions. Require explicit approval for policy changes. |
| [POC-14F · Inheritance and aggregate mutation](research/fcis/poc-14f/README.md) · Research verified | High | Trace storage from the receiver to the declaring type. Contrast inherited fields and auto-properties with virtual setters, nested references and writes to other instances. Only proven, approved entity writes may move to review under Pragmatic. Keep Strict as the default. |
| [POC-14G · Temporal dependencies and time zones](research/fcis/poc-14g/README.md) · Synthetic replay verified | Medium | Replay a fixed UTC interval under UTC and Asia/Bangkok. Compare ambient local time with an explicit instant before, at and after both boundaries. Distinguish UTC instants from business calendar dates and verify the caller's contract before recommending a conversion. |

The [Phase 1 replay](research/fcis/poc-14e/README.md#real-domain-replay) found 30 candidate entities, including all 27 on the larger experimental list. The [14F preview](research/fcis/poc-14f/README.md) matched all 566 writes and proposed ten additional inherited reviews under either Pragmatic list. Strict and Product enforcement are unchanged. Candidate precision on real projects still needs owner review.

#### Benchmark and acceptance criteria

The trial covered one project with 160 C# files in 17 aggregate folders and shared code. The original Release build passed. All three scans blocked with `unresolved: review`. The two entity lists were experimental.

| Policy | Blocking writes | Clock and ID calls | Total errors | Entity reviews | Unresolved | Total warnings |
|---|---:|---:|---:|---:|---:|---:|
| Strict | 566 | 116 | 682 | 0 | 182 | 182 |
| Pragmatic · 26 entities | 153 | 116 | 269 | 413 | 182 | 595 |
| Pragmatic · 27 entities | 105 | 116 | 221 | 461 | 182 | 643 |

All 864 findings remained visible in each run. Adding one candidate moved 48 writes to review. The 182 unresolved findings included 18 tuple reads and 103 `List<T>` operations. A runtime probe reproduced different active-state decisions for the same UTC interval across the two zones. Production impact depends on the calling code.

- **Detection.** Match all 90 clock reads and 26 ID creation sites by operation and location in the frozen snapshot. Verify that external writes still block and that no previously detected, confirmed violation disappears.
- **Accuracy.** Review both flagged and unflagged cases. Report false positives and false negatives against labeled cases for each profile, with denominators and unknowns. Require fewer confirmed false positives on the targeted cases and no new misses. Count severity changes separately.
- **Cost.** Record elapsed time and peak memory on the same runner over repeated scans. Set budgets from the initial benchmark before evaluating changes. Record incomplete runs separately.
- **Adoption.** Recheck with the packaged analyzer and CLI. Preserve Strict defaults and verify that discovery alone never changes a decision. Use the reviewed results to evaluate [DEV-13 through DEV-16](#fcis-adoption).

#### Cross-layer FCIS validation

A handler can supply a fixed timestamp while a nested domain method reads the clock again. A permitted project reference alone cannot explain the resulting change. These experiments follow decisions and effects across calls, then share their evidence with the [DDD track](#domain-driven-design-track).

| Experiment | Priority | Acceptance criteria | Related DDD work |
|---|---|---|---|
| [POC-14K · Cross-layer Purity Analysis](research/fcis/poc-14k/README.md) · Research verified | High | Follow a decision across project boundaries to a clock or write. Report the entry point, intervening calls and source locations. Keep a pure call chain and legitimate shell I/O as controls. | DDD02, DDD07 |
| [POC-14L · Delegate & Hidden Effect Detection](research/fcis/poc-14l/README.md) · Research verified | High | Pass a fixed value provider and an ID generator through the same delegate signature. Distinguish their call targets, trace captured mutable state and mark unresolved dispatch for review. | DDD11 |
| [POC-14M · Business Logic Leakage Detection](research/fcis/poc-14m/README.md) · Research verified | High | Reuse [POC-AI02](research/ai/poc-ai02/README.md). Change a decision while holding its inputs fixed. Detect a handler or UI that recomputes it and accept a consumer that forwards it unchanged. | DDD13, DDD14 |
| [POC-14N · End-to-End Side Effect Tracing](research/fcis/poc-14n/README.md) · Research verified | High | Correlate a command, domain event, outbox write, delivery and consumer effect across a retry. Reuse [POC-DISC05](research/discovery/poc-disc05/README.md) routes. Report any gap between a declared route and observed delivery. | DDD12 |
| [POC-14O · Real-world Solution Architecture Validation](research/fcis/poc-14o/README.md) · Partial coverage | High | Extend POC-14H to a complete solution. Compare evaluated references with observed type usage and call paths. Report coverage, restore failures and missed violations separately for each layer. | DDD16 |
| [POC-14P · Transaction & Persistence Boundary Analysis](research/fcis/poc-14p/README.md) · Research verified | High | Inject a failure between delete and insert, then retry. Verify persisted rows and outbox state after rollback and commit. Compare with [POC-MQ03](research/messaging/poc-mq03/README.md) and [POC-DB06](#database-track). A save call alone cannot prove a commit. | DDD10, DDD15 |
| [POC-14Q · Temporal Consistency Across Layers](research/fcis/poc-14q/README.md) · Synthetic replay verified | Medium | Extend POC-14G with a fixed command instant and stable IDs. Replay across a business month boundary in two host zones. Detect a second clock read and verify each date against its declared calendar. | DDD13 |

[Phase 3](research/fcis/poc-14k/README.md) exercises eleven reference entries, eight additional call and callback controls, five quote handlers, four recorded routes with ten fault controls, and six transaction cases. The [solution replay](research/fcis/poc-14o/README.md) reports incomplete coverage separately. Product enforcement stays unchanged.

#### Method purity contracts and inference

A method marked `[Pure]` can still return a new ID on every call. Track the declaration and the observed behavior separately. For these experiments, a Core method must give the same result for the same explicit inputs and leave externally visible state unchanged. A purity assessment covers only the paths the analyzer can verify.

| Experiment | Priority | Acceptance criteria |
|---|---|---|
| [POC-14R · Pure Attribute Discovery](research/fcis/poc-14r/README.md) · Fixture verified | High | Recognize `System.Diagnostics.Contracts.PureAttribute` without configuration. Resolve aliases and optional custom markers by Roslyn symbol and assembly identity. Record the declaration location. Test a namesake in another namespace and an ambiguous match across assemblies. Neither may establish a contract. |
| [POC-14S · Pure Contract Verification](research/fcis/poc-14s/README.md) · Fixture verified | Critical | Check a marked calculation, a direct `Guid.NewGuid()` call, a helper that reads `DateTime.UtcNow` and a write to a caller's list. Trace the first violation back to the marked method with source locations. Preserve `FC012U` for an unresolved delegate. |
| POC-14T · Planned · Cross-Assembly Purity Contracts | High | Compare a project reference with a DLL built from the same source, with and without `CONTRACTS_FULL`. Record whether [PureAttribute](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.contracts.pureattribute?view=net-10.0) appears in each assembly’s metadata. A missing marker cannot establish impurity. A marker alone cannot verify an opaque implementation or an interface target. |
| POC-14U · Planned · Automatic Purity Inference | High | Remove the markers and repeat the same cases. Infer purity only when all reachable calls are accounted for. Contrast local mutation with an external write, a fixed callback with one capturing mutable state, and a resolved call with an unknown target. Report the last verified call on incomplete paths. |

14R and 14S are measured on synthetic fixtures. The [14S policy comparison](research/fcis/poc-14s/README.md#results) covers the isolated Strict checks and a paired run on the public 14I and 14J controls. The paired run on the private 14H sample below is still open. Next, compare source and metadata in 14T, then run 14U against the same fixtures.

**Expected method assessments under Strict.** Keep the declaration separate from the policy decision. A confirmed violation takes precedence over an unresolved path. Retain both in the report.

| Evidence | With a resolved `[Pure]` declaration | Without a declaration |
|---|---|---|
| All analyzed paths satisfy the contract and coverage is complete | Verified | Inferred pure |
| A reachable path performs a forbidden operation or writes to external state | Contract violation · retain `FC012` | Retain `FC012` |
| A required call target or body remains unknown | Unverified · retain `FC012U` | Unresolved · retain `FC012U` |

**Reference controls for 14S and 14U.** Test `nameof(DateTime.UtcNow)`, a `Guid.NewGuid` method group converted to a delegate that is never called, and `() => DateTime.UtcNow` stored in an unevaluated `Expression<Func<DateTime>>`. A reference alone proves neither a violation nor purity. Assess construction, captures and other operations separately. Preserve policy diagnostics, including any `FC012`, and require evidence of a reachable read, invocation or write before reporting a violation. Pair these controls with a direct clock read and an invocation of the known ID delegate. Keep `FC012U` when the invoked target is unknown.

**Proposed research configuration.** The [Product v1 schema](src/product/schemas/architecture.v1.schema.json) supports `purity.profile` and `purity.entities` only. The proposed `attributes` list extends the default marker set. The installed CLI does not accept the three additional keys below.

```yaml
purity:
  profile: strict
  attributes:
    - System.Diagnostics.Contracts.PureAttribute
    - JetBrains.Annotations.PureAttribute
    - MyCompany.Domain.PureAttribute
  verifyImplementation: true
  trustExternalAttributes: false
```

**Paired regression against [14H](#benchmark-and-acceptance-criteria).**

1. Run the frozen replay unchanged. Keep its source and policy hashes, original baseline and exact site checks for all 682 protected findings.
2. Run separate pairs under `unresolved: review` and `unresolved: block`. For each pair, make two disposable copies of the same verified snapshot. Insert only `[System.Diagnostics.Contracts.Pure]` and its spacing in one copy. Record each variant’s hashes and a reversible edit map. Removing the recorded insertions must reproduce the original bytes and hashes. Pin the SDK, analyzer, CLI, project references, policy and `CONTRACTS_FULL` setting within each pair.
3. Map diagnostic locations back to the original line and column. Compare occurrence counts by project, relative file, fully qualified member signature, mapped location, rule, severity and operation detail. Fail on any added, lost or changed finding, baseline identity or gate decision. Verify that a body edit fails the input check and that dropping one duplicate finding fails the comparison.

Report false positives, missed violations and unresolved calls for each variant. List untested projects separately.

**Isolated Strict policy checks.** Run each row in its own Core fixture with and without `[Pure]` under both policies. Run `check` without a baseline and require exactly the listed diagnostics. Assert the decision and exit code for both `check` and `gate`. For `gate`, use a clean base with the same policy so every finding is new. Separately compare each unmarked fixture directly with its marked version and require `gate` to pass (0) with zero added and zero resolved findings.

| Isolated fixture | Expected diagnostics | `unresolved: review` | `unresolved: block` |
|---|---|---|---|
| Deterministic calculation | None | Pass (0) | Pass (0) |
| Invoke an unknown delegate | `FC012U` | Review (3) | Block (1) |
| Call `Guid.NewGuid()` | `FC012` | Block (1) | Block (1) |
| Both calls in one method | `FC012` and `FC012U` | Block (1) | Block (1) |

### Domain-driven design track

Start with [architecture discovery](#architecture-discovery-track) and no configuration. Show candidate boundaries, supporting source locations and conflicting evidence. Domain owners confirm the context map and invariants before any proposed rule can block a change. Keep ambiguous classifications and modeling preferences in human review.

#### Strategic design

| Experiment | Priority | Acceptance criteria and evidence |
|---|---|---|
| [POC-DDD01 · Bounded Context Discovery](research/ddd/poc-ddd01/README.md) | Critical | 13 synthetic assignments verified, including shared and split assemblies. Domain-owner confirmation remains open. |
| [POC-DDD02 · Bounded Context Dependency](research/ddd/poc-ddd02/README.md) · Fixture verified | Critical | Check allowed directions against the reviewed map. Detect a direct model import, an indirect call and a data access path that bypass the declared contract. Reuse [POC-DB05](#database-track) for storage ownership. |
| [POC-DDD03 · Context Mapping](research/ddd/poc-ddd03/README.md) · Fixture verified | High | Draw upstream and downstream relationships with their contracts and source evidence. Change a producer or consumer and show the affected edges. Leave relationship types unknown when the code cannot establish them. |
| [POC-DDD03A · Enhanced context discovery](research/ddd/poc-ddd03a/README.md) · Survey recorded | High | Compare namespace seeds, graph communities and repository or child evidence. Keep unconfirmed context proposals in review and preserve weak signals. |
| [POC-DDD04 · Ubiquitous Language Consistency](research/ddd/poc-ddd04/README.md) · Fixture verified | Medium | Compare commands, events and types with a per-context glossary. Flag conflicting meanings within a context and preserve intentional differences between contexts. Have a domain owner label the suggestions. |
| [POC-DDD05 · Anti-Corruption Layer Validation](research/ddd/poc-ddd05/README.md) · Fixture verified | High | Trace external DTOs and vendor codes into the model. Detect a bypass of the agreed translation boundary, accept an explicit mapping and test the handling of an unknown external value. |

[Phase 6](research/ddd/poc-ddd03/README.md) exercises 39 cases in DDD02–05 and DB05. GRAPH01–03 preserve version 1 snapshots and support the extended version 2 model. The [private survey summary](research/ddd/poc-ddd03/results/observations.md) reports candidate dependencies only. Domain review, effective server permissions and real glossary labels remain open.

#### Tactical design and benchmark

| Experiment | Priority | Acceptance criteria and evidence |
|---|---|---|
| [POC-DDD06 · Aggregate Root Discovery](research/ddd/poc-ddd06/README.md) | Critical | Four synthetic lifecycle labels verified, including an inherited ID, a root without a base class and an identified child. Phase 1 added marker recognition and inherited storage previews. Domain-owner review remains open. |
| [POC-DDD06A · Aggregate Root Convention Discovery](research/ddd/poc-ddd06a/README.md) · Research verified | Critical | With no configuration, report concrete types that implement `IAggregateRoot` or derive from `AggregateRoot` as candidates. Show the marker and source location. Include a marked type without an `Id` property and a similarly named unmarked class. Only the marked type should be a candidate. |
| [POC-DDD06B · Configurable Aggregate Root Recognition](research/ddd/poc-ddd06b/README.md) · Research verified | Critical | Accept optional lists of fully qualified marker interfaces and base classes. Test a custom marker on a type without `Id`, an unrelated marker with the same short name and two assemblies defining the same fully qualified name. Only an unambiguous match can establish a declaration. |
| [POC-DDD06C · Inheritance & Generic Type Resolution](research/ddd/poc-ddd06c/README.md) · Research verified | High | Use Roslyn symbols to follow inherited interfaces and indirect base classes across projects. Match `AggregateRoot<OrderId>` to the configured `AggregateRoot<>` definition. Exclude the abstract intermediate class, an unrelated generic type and a same-name type of different arity. |
| [POC-DDD06D · Aggregate Ownership Graph](research/ddd/poc-ddd06d/README.md) · Research verified | Critical | Map each root to its children and collections. Trace a factory-created child added to a private list and persisted through its root. Compare a read-only wrapper with a getter that leaks the list. Keep shared references unresolved. Verify the persistence cases below. |
| [POC-DDD06E · Declaration & Behavioral Conflict Detection](research/ddd/poc-ddd06e/README.md) · Research verified | High | Compare declarations with the ownership graph and repository calls. Flag a declared root managed as another root’s child. Check that adding a declaration to a convention match changes its status without losing evidence. Test an independent root as a control. Route conflicts to the domain owner before DDD07. |
| [POC-DDD07 · Aggregate Boundary Enforcement](research/ddd/poc-ddd07/README.md) · Research verified | Critical | Compare a child update through its root with direct mutation through a leaked reference or collection. Reuse POC-14J. Apply cross-aggregate reference restrictions only where the approved model requires them. |
| [POC-DDD08 · Entity Identity & Lifecycle](research/ddd/poc-ddd08/README.md) · Synthetic replay verified | High | Follow identity through creation, persistence, reload and state transitions. Detect an illegal identity change and a forbidden transition. Include a permitted rehydration path. |
| [POC-DDD09 · Value Object Semantics](research/ddd/poc-ddd09/README.md) · Synthetic replay verified | High | Check construction guards, equality, hashing and mutation through nested collections. Compare handwritten and generated typed IDs. Keep generator findings separate from use-site findings. |
| [POC-DDD10 · Repository Boundary](research/ddd/poc-ddd10/README.md) · Synthetic replay verified | High | For a root-only write policy, detect a repository that persists a child independently. Accept a root save and a declared read-only projection. Verify the effective write path through the adapter. |
| [POC-DDD11 · Domain Service Classification](research/ddd/poc-ddd11/README.md) · Synthetic replay verified | High | Contrast a domain calculation with orchestration and persistence. Use POC-14L to identify I/O hidden behind a callback. Record why a mixed service needs review. |
| [POC-DDD12 · Domain Event Lifecycle](research/ddd/poc-ddd12/README.md) · Synthetic replay verified | High | Trace raise, collection, dispatch and clearing through success, rollback and redelivery. Distinguish an internal event from its integration message and verify ownership against [POC-MQ06](research/messaging/poc-mq06/README.md). |
| [POC-DDD13 · Domain Invariant Enforcement](research/ddd/poc-ddd13/README.md) · Synthetic replay verified | Critical | Define an executable invariant with a domain owner. Replay valid, invalid and boundary inputs through multiple entry points. Detect an alternate path that bypasses the guard and verify rejected commands leave state unchanged. |
| [POC-DDD14 · Anemic Domain Model Detection](research/ddd/poc-ddd14/README.md) · Synthetic replay verified | Medium | Compare duplicated decisions in handlers with behavior owned by a domain model. Include intentional CRUD, read models and transaction scripts as controls. Return review evidence and measure false alarms. |
| [POC-DDD15 · Cross-Aggregate Transaction Boundary](research/ddd/poc-ddd15/README.md) · Synthetic replay verified | High | Map the roots changed by one command and compare the observed commit scope with the approved consistency boundary. Exercise an allowed atomic update and a retryable workflow with partial failure. |
| [POC-DDD16 · Real-world DDD Benchmark](research/ddd/poc-ddd16/README.md) · Two private samples | Critical | Replay the reviewed strategic and tactical cases on the same revisions as POC-14O. Publish synthetic reproductions and per-rule counts of correct findings, false positives, misses and unresolved cases. Keep private evidence internal. |
| [POC-DDD16A · Strategic DDD validation](research/ddd/poc-ddd16a/README.md) · Structural proxy measured | Critical | Separate module co-membership on a second codebase from reviewed DDD02–05 and DB05 outcomes. Track unassigned pairs and missing labels. Domain review remains open. |

#### Aggregate root recognition

Run DDD06A–E before DDD07. Start with conventions and use DDD06 lifecycle evidence to infer roots even when a project has no markers. The [research Discovery executable](research/ddd/poc-ddd06b/README.md) accepts the following optional `architecture.yaml` keys. The installed Product CLI does not accept them.

```yaml
ddd:
  aggregateRoots:
    interfaces:
      - Shop.Domain.IAggregateRoot
    baseClasses:
      - Shop.Domain.AggregateRoot
      - type: Shop.Domain.AggregateRoot<>
        assembly: Shop.Domain
```

**Marker resolution (DDD06A–C).** Look for markers independently of the DDD06 identity scan. A missing `Id` alone neither excludes a match nor creates a conflict. Both lists accept a fully qualified type name or a `type` and `assembly` pair. Use the assembly’s simple name. `<>` denotes one generic parameter and `<,>` denotes two. Compare Roslyn original definitions, including assembly identity and arity. A fully qualified name without angle brackets matches only a non-generic type.

Test a missing marker and an ambiguous marker. If an entry resolves to zero or multiple symbols, report the entry and any matching assemblies for review. Neither case grants `Declared` status. Repeat the ambiguous case with an assembly qualifier and verify that only the selected symbol matches. Keep convention and lifecycle evidence even when configuration is unresolved.

**Ownership evidence (DDD06D).** For each proposed edge, cite the available creation, mutation and persistence sites. Test an `Order` that owns a factory-created `Line` and saves only through `Save(Order)`. With a verified ORM cascade, record the root save and mapping as the persistence path. Remove the mapping evidence and expect unknown persistence, even though the root save is still visible. Neither a factory call nor a root save alone proves ownership. Add an independent `Save(Line)` contract to the owned child and expect the existing DDD06 conflict.

**Review status (DDD06E).** Use the first matching row for the primary root status. Keep the ownership role, all supporting and conflicting evidence, source locations and unresolved entries separately.

| Priority | Status | Condition |
|---|---|---|
| 1 | `Conflict` | Evidence disagrees, for example a declared root is managed as a child. |
| 2 | `Declared` | The concrete type matches an explicitly configured marker. |
| 3 | `Candidate` | The type matches a marker convention, with or without lifecycle support. |
| 4 | `Inferred` | Lifecycle evidence alone supports an independent root. |
| 5 | `Uncertain` | The available evidence cannot establish a root. |

Replay one type with lifecycle evidence, a conventional marker and a matching configuration entry. Expect `Declared` with all three evidence paths. Introduce conflicting ownership and expect `Conflict` with those paths still visible. Discovery never grants a Pragmatic purity exception. DDD07 uses only boundaries the domain owner has confirmed.

The [Phase 2 controls](research/ddd/poc-ddd07/README.md) matched ten decisions across two synthetic projects. The Domain replay proposed seven child relationships from 15 collections. Eight remained unresolved. All 25 observed writes require review until ownership and boundaries are confirmed. The installed CLI is unchanged.

#### Shared validation sequence

Freeze the two private C# samples in POC-14H. Use the Domain-only sample for local rules and the full solution for cross-layer claims. Record an unavailable layer as untested. Keep source, identifiers and raw reports private.

```mermaid
flowchart TD
    H["14H · Freeze samples"] --> O["14O · Solution coverage"]
    H --> C["DDD01 · Context candidates"]
    H --> A["DDD06 · Root candidates"]
    C --> M["Review context map and invariants"]
    A --> B["DDD06A–C · Resolve root markers"]
    B --> G["DDD06D · Map ownership"]
    G --> E["DDD06E · Check conflicts"]
    E --> M
    O --> X["14K–N · Trace calls and effects"]
    X --> T["14P–Q · Replay writes and time"]
    M --> S["DDD02–05 · Strategic checks"]
    M --> D["DDD07–15 · Tactical checks"]
    T --> R["DDD16 · Compare with reviewed cases"]
    S --> R
    D --> R
```

For each experiment, pair a known violation with an allowed control. Record the expected decision, observed result, coverage and evidence for a reviewer. Reuse the [benchmark criteria](#benchmark-and-acceptance-criteria) for regression and cost. Require a packaged consumer test before moving a rule into the product.

[Phase 4](research/fcis/poc-14g/README.md) replays Billing commands twice with the same IDs and time on two hosts. It checks repository calls and committed SQLite rows separately, including an interrupted save and a prior-period draft. The fixture rejects editing the carried draft. [Domain-owner confirmation](research/ddd/poc-ddd13/README.md) of that assumption is pending. The [14O comparison](research/fcis/poc-14o/README.md#phase-4-comparison) measures solution coverage separately.

[Phase 5](research/ddd/poc-ddd10/README.md) uses GRAPH01–03 for 48 synthetic cases and 115 queries. It checks the saved child against the approved owner, traces delegated I/O, separates domain events from integration messages, probes handler decisions and replays partial commits. [Recorded results](research/ddd/poc-ddd10/results/evidence.json) cover the fixture only. [DDD16](research/ddd/poc-ddd16/README.md) covers roots, ownership and boundary writes on two private solutions, and contexts on one. The second was scanned without further rule changes. Real cases for DDD02–05 and DDD08–15 remain open.

### Architecture graph track

Use one in-memory model for call, ownership and persistence evidence. Reuse the scoped identity and provenance conventions from [DISC01](research/discovery/poc-disc01/README.md). A graph path can support a review. Runtime delivery, transaction commits and business ownership need independent evidence.

| Experiment | Priority | Acceptance criteria and evidence |
|---|---|---|
| [POC-GRAPH01 · Unified Architecture Graph Model](research/graph/poc-graph01/README.md) · Fixture verified | Critical | Import 14O and DDD06D evidence into typed nodes and directed edges. Preserve distinct origins, role uncertainty and scoped names. Reject invalid endpoints. |
| [POC-GRAPH02 · Graph Traversal & Pattern Matching](research/graph/poc-graph02/README.md) · Fixture verified | Critical | Match forward, reverse and repeated relations. Return deterministic shortest witnesses with source locations. Distinguish confirmed or observed paths from review candidates. Terminate on cycles and expose depth limits. |
| [POC-GRAPH03 · Graph Serialization & Snapshot](research/graph/poc-graph03/README.md) · Fixture verified | High | Save and reload a versioned canonical graph. Check integrity and repeatability under input permutation. Reject incompatible datasets, revisions and malformed snapshots. Preserve incomplete coverage. |
| [POC-GRAPH04 · Incremental Graph Analysis](research/graph/poc-graph04/README.md) · Project replay verified | High | Invalidate affected facts after edits, renames, removals, reference changes and generated inputs. Compare against a clean rebuild at each revision, including deletion of stale witnesses. Fall back to a full rebuild when dependencies are unknown. |
| [POC-GRAPH05 · Graph Diff & Architecture Evolution](research/graph/poc-graph05/README.md) · Snapshot controls verified | Critical | Compare base and head snapshots within the same dataset. Explain added and removed dependencies, ownership changes, new effect paths and transaction scope changes. Separate location-only drift and missing coverage from confirmed changes. Coordinate with DISC08 for provider drift. |
| [POC-GRAPH06 · Performance & Memory Benchmark](research/graph/poc-graph06/README.md) · Baseline recorded | Critical | Freeze runner, input revisions and budgets. Measure repeated cold builds, warm queries, reload and incremental updates with elapsed time, peak memory, graph size and result parity. Include a dense cyclic fixture and the private 14O sample. Report incomplete runs separately. |

[GRAPH01–03 controls](research/graph/poc-graph01/results/evidence.json) establish the foundation for DDD10–12 and DDD14–15. [Phase 7](research/ddd/poc-ddd03a/results/observations.md) records the GRAPH06 baseline and replays project-level edits and graph differences. File-level incremental compilation and domain-owner validation remain open. Keep private graph snapshots local and publish only aggregate measurements.

### Framework implementation

CORE01 selected C# .NET 11 for CORE02–03 and retained Python for experiments. CORE06 checks the Release project graph and both the source and packaged analyzers.

| Stage | Experiment | Evidence needed |
|---|---|---|
| [POC-CORE01](research/core/poc-core01/README.md) | Python vs C# .NET 11 | [16,492 cases](research/core/poc-core01/results/correctness.json), [benchmarks](research/core/poc-core01/results/benchmark.json), deployment, maintainability, CH.Purity self-check and [ADR](research/core/poc-core01/ADR-CORE01-001.md) |
| [POC-CORE02](research/core/poc-core02/README.md) | Strongly typed architecture specification | [96 checks](research/core/poc-core02/results/evidence.json) across the POC-04 and POC-13 YAML profiles, with typed C# models and source diagnostics |
| [POC-CORE03](research/core/poc-core03/README.md) | Functional policy engine | [C# union decisions](research/core/poc-core03/results/evidence.json) across 16,492 gate cases, 32 FCIS replays, 512 graphs and 25 additional probes |
| [POC-CORE04](research/core/poc-core04/README.md) | Analyzer plugin protocol | [48 probes and two live scans](research/core/poc-core04/results/evidence.json) with a .NET 11 host, Python and Node.js adapters, coverage checks and failure handling |
| [POC-CORE05](research/core/poc-core05/README.md) | CH.Architecture CLI and distribution | [Installation evidence](research/core/poc-core05/results/evidence.json) for a .NET tool, NuGet analyzer, repeatable init, text, JSON and SARIF output |
| CORE05 adoption check | [Install in a different repository in five minutes](#five-minute-installation-goal) | Timed clean checkout, real diagnostic, successful repair and reproducible CI setup |
| [POC-CORE06](research/core/poc-core06/README.md) | Self-hosting | [12 projects and 23 deliberate violations](research/core/poc-core06/results/evidence.json) covering boundaries, source and package builds, analyzer removal and suppressed findings |

### Five-minute installation goal

After CORE05, a developer should be able to install CH.Architecture and verify enforcement in an existing, independent repository in **five minutes or less**. The [automated trial](research/core/poc-core05/results/evidence.json) exercises a separate fixture repository with a local package feed. Adoption time in an existing application with manual edits remains a POC-14 measurement.

1. Begin with a clean checkout of a working application, its supported SDK and access to the package feed. No CH packages are cached or installed. No framework checkout, POC scripts or manual source copying are needed.
2. Start timing at the first installation command. Install the .NET tool, run `ch-arch init --template fcis` to add the NuGet analyzer and an editable policy, then run `ch-arch check`. Preserve existing project configuration and verify a second init is safe.
3. Confirm a clean baseline, introduce a temporary clock read in Core, verify FC012 with a source location and a nonzero exit, then remove it. Stop the timer on a clean rerun. Include downloads, restore, build and any manual edits.
4. Record elapsed time, exact commands, environment and any failures for each trial. Repeat on a fresh machine or runner and publish the results with POC-14. Report cold and warm timings separately.

Verify the same policy in CI with machine-readable JSON and SARIF. POC-15 will test changed-file feedback and guidance for Claude Code and Codex while preserving the full CI gate.

### AI coding and architecture governance

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| [POC-AI01](research/ai/poc-ai01/README.md) | Architecture specification integrity | Critical | Can CI distinguish implementation fixes from policy edits, suppression and deleted checks, using a trusted baseline? |
| [POC-AI02](research/ai/poc-ai02/README.md) | Cross-layer semantic consistency | Critical | Do database, domain, API and UI preserve units, precision, nullability and ownership of decisions? |
| [POC-AI03](research/ai/poc-ai03/README.md) | AI-generated code adversarial testing | High | [17 changes](research/ai/poc-ai03/results/outcomes.md) passed their unit tests. The gate blocked 12, sent three to review and missed two faults in Shell. |
| [POC-AI04](research/ai/poc-ai04/README.md) | Architecture drift detection | High | [13 Git revisions](research/ai/poc-ai04/results/outcomes.md) · An expired write grant blocked with no fact change. A candidate could not extend its own approval. |
| [POC-AI05](research/ai/poc-ai05/README.md) | Agent feedback and automated repair | High | [Nine of ten repairs](research/ai/poc-ai05/results/outcomes.md) passed independent checks with no control changes. The tenth was correct but needed review. One model and one run per case. |

### Database track

[POC-08](research/fcis/poc-08/database.md) established the driver-call baseline. A read can depend on mutable state just as a write can change it. Access rules, schema compatibility and operational guarantees need different evidence.

| Stage | Experiment | Research question |
|---|---|---|
| POC-DB02 | RDBMS schema and migration compatibility | Can PostgreSQL and other relational migrations preserve constraints and support old and new readers and writers? |
| [POC-DB03](research/database/poc-db03/README.md) · Fixture verified on MongoDB 8 | NoSQL document and schema validation | Do MongoDB collection validators, stored documents and writers agree across versions? |
| [POC-DB04](research/database/poc-db04/README.md) · Fixture verified on Redis 8 | Cache, Redis and key ownership | Do key prefixes, ACLs, encodings and expiry policies match the owning service? |
| [POC-DB05](research/database/poc-db05/README.md) · SQLite fixture verified | Cross-bounded-context data ownership | Do effective roles and query paths preserve declared ownership of tables and collections? |
| POC-DB06 | Transaction boundaries and data consistency | Which guarantees survive failures, retries and concurrent updates across stores? |

### Messaging track

Use Wolverine as the primary .NET messaging framework from MQ04 onward. Keep delivery and business invariants independent of the transport and compare the observed configuration with [Discovery](#architecture-discovery-track).

Keep broker access in Infrastructure. Core returns decisions and event data. Shell coordinates adapters. Use compiler evidence for dependency checks, contract comparisons for compatibility and failure tests for delivery guarantees.

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| [POC-MQ01](research/messaging/poc-mq01/README.md) | Messaging dependencies and FCIS boundaries | Critical | Can C# and TypeScript distinguish direct SDK use, forbidden dependencies and unresolved dispatch from data-only events? |
| [POC-MQ02](research/messaging/poc-mq02/README.md) | Message contracts and schema compatibility | Critical | [53 scenarios](research/messaging/poc-mq02/results/outcomes.md) extend [POC-11](research/fcis/poc-11/README.md). Cross-version checks caught 24 incompatibilities missed by checking the baseline and target pairs alone. |
| [POC-MQ03](research/messaging/poc-mq03/README.md) | Transactional outbox and inbox | Critical | [23 scenarios](research/messaging/poc-mq03/results/outcomes.md) exercised local commits, publisher confirms and consumer acknowledgements. All six broken controls were detected. POC-DB06 covers the broader transaction study. |
| [POC-MQ04](research/messaging/poc-mq04/README.md) | Consumer idempotency and deduplication | Critical | [20 scenarios](research/messaging/poc-mq04/results/outcomes.md) detected six broken controls. A receipt committed with the reservation prevented duplicate effects under concurrent delivery and a retry after commit. Wolverine's own SQL transaction also prevented duplicates but did not detect changed units. |
| [POC-MQ05](research/messaging/poc-mq05/README.md) | Retries, acknowledgements and dead letters | High | [20 scenarios](research/messaging/poc-mq05/results/outcomes.md) distinguish handler retries from RabbitMQ redelivery. The durable listener acknowledged before the effect with a stored inbox row. The dead-letter setting, not the listener mode, decided where failures went. Seven broken controls were detected. |
| [POC-MQ06](research/messaging/poc-mq06/README.md) | Event ownership and service topology | High | [23 scenarios](research/messaging/poc-mq06/results/outcomes.md) found an extra receiver even when all bindings were approved. Matching patterns against declared keys found the same leak without traffic. The policy blocked 13 scenarios and flagged unobserved events and cycles for review. |
| [POC-MQ07](research/messaging/poc-mq07/README.md) | Ordering and concurrency | High | [24 scenarios](research/messaging/poc-mq07/results/outcomes.md) exposed out-of-order writes, lost future events and duplicate effects. Staging by order and version with a conditional update preserved the tested commit order. A missing predecessor still requires review. |
| [POC-MQ08](research/messaging/poc-mq08/README.md) | Sagas and distributed transactions | High | [37 scenarios](research/messaging/poc-mq08/results/outcomes.md) caught a cancelled checkout with a retained charge and a stale failure that hid a successful refund. The guarded saga kept unknown outcomes pending and correlated compensation replies with their attempts. A payment reply that collided with the deadline needed a retry policy to survive. |
| [POC-MQ09](research/messaging/poc-mq09/README.md) | Event-driven architecture drift | High | [Seven comparisons](research/messaging/poc-mq09/results/outcomes.md) passed MQ06 but blocked on permissions. Analytics could read the stock queue even when Inventory was the only observed recipient. A missing measurement left revocation unverified. |
| [POC-MQ10](research/messaging/poc-mq10/README.md) | Failure injection and recovery | High | [21 cases](research/messaging/poc-mq10/results/outcomes.md) recovered all 21 new orders held in the outbox. When the worker died after commit, an unguarded durable consumer repeated the effect. An operation claim committed with the effect survived both replay forms. |

### Identity and access management track

Use Keycloak as the first identity provider. Start with application registrations and built-in checks. No policy file is required. Use optional conventions and reviewed exceptions for organization-specific expectations. Compare those requirements with [discovered evidence](#architecture-discovery-track) from the application and the provider. Keep provider-specific extraction in adapters. Use runtime tests where static evidence cannot establish enforcement.

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| [POC-IAM01](research/iam/poc-iam01/README.md) | Authentication boundary and JWT validation | Critical | [Evidence](research/iam/poc-iam01/results/evidence.json) separates configured schemes, signature, issuer, audience and lifetime checks from observed requests. Anonymous and uncovered routes require review. |
| [POC-IAM02](research/iam/poc-iam02/README.md) | Endpoint authorization coverage | Critical | Discovery reports role and permission restrictions without YAML. [Optional rules](research/iam/poc-iam02/conventions.example.yaml) caught a write policy that also admitted readers. [Keycloak tests](research/iam/poc-iam02/keycloak_access.py) verified the correction. |
| [POC-IAM03](research/iam/poc-iam03/README.md) | Keycloak configuration and role mapping | Critical | [14 service accounts](research/iam/poc-iam03/results/outcomes.md) reproduced the projected token grants. Two permissions were missing and one came from the wrong client. One audience was rejected. |
| [POC-IAM04](research/iam/poc-iam04/README.md) | Cross-layer permission consistency | Critical | [150 paired calls](research/iam/poc-iam04/results/outcomes.md) exposed 15 extra operations when only the handler checked login instead of the required permission. Three mapping differences persisted under equal guards. |
| [POC-IAM05](research/iam/poc-iam05/README.md) | Resource ownership and authorization | Critical | [12 pairs](research/iam/poc-iam05/results/outcomes.md) verify owner checks using signed subjects. Two controls exposed a foreign read and write. |
| [POC-IAM06](research/iam/poc-iam06/README.md) | Multi-tenant isolation | Critical | [18 pairs](research/iam/poc-iam06/results/outcomes.md) compare tenant claims, routes, commands and stored orders. Even identical subjects and order IDs need tenant checks. |
| [POC-IAM07](research/iam/poc-iam07/README.md) | Service-to-service authorization | High | [11 pairs](research/iam/poc-iam07/results/outcomes.md) test client, scope and operation restrictions with real RabbitMQ deliveries. Ten invalid ticket deliveries committed no changes. |
| [POC-IAM08](research/iam/poc-iam08/README.md) | OAuth 2.0 and OIDC client configuration | High | [26 registration checks](research/iam/poc-iam08/results/outcomes.md) · [Method and limits](research/iam/poc-iam08/README.md) |
| [POC-IAM09](research/iam/poc-iam09/README.md) | Privilege escalation and permission drift detection | High | [21 transitions](research/iam/poc-iam09/results/outcomes.md) · Group grants and unchanged excess permissions still required review against the intended contract. |
| [POC-IAM10](research/iam/poc-iam10/README.md) | Runtime policy validation with Keycloak | High | [24 HTTP requests](research/iam/poc-iam10/results/outcomes.md) · [Method and limits](research/iam/poc-iam10/README.md) |
| [POC-IAM11](research/iam/poc-iam11/README.md) | Fine-grained authorization and ABAC | High | [21 approval cases](research/iam/poc-iam11/results/outcomes.md) · [Method and limits](research/iam/poc-iam11/README.md) |
| [POC-IAM12](research/iam/poc-iam12/README.md) | Identity provider abstraction | Medium | [43 paired decisions](research/iam/poc-iam12/results/outcomes.md) · [Method and limits](research/iam/poc-iam12/README.md) |

### Architecture discovery track

Collect observed facts separately from the rules that define expected behavior. Start with ASP.NET Core, Keycloak, RabbitMQ and Wolverine. Derive defaults from conventions so teams maintain exceptions without listing every endpoint in YAML. Record provenance and surface unresolved or missing evidence for review.

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| [POC-DISC01](research/discovery/poc-disc01/README.md) | Unified architecture discovery model | Critical | The [versioned graph](research/discovery/poc-disc01/graph.schema.json) records scoped identities, relations, source locations and confidence. [46 model checks](research/discovery/poc-disc01/results/outcomes.md) cover independent policy evaluation, incomplete sources, unstated endpoint authorization, ambiguous links and malformed input. |
| [POC-DISC02](research/discovery/poc-disc02/README.md) | ASP.NET Core endpoint discovery | Critical | [13 method and route pairs](research/discovery/poc-disc02/results/outcomes.md) retained the same declarations when fallback changed. Two routes changed access. The [report](research/discovery/poc-disc02/results/evidence.json) records policy selection separately from HTTP outcomes. |
| [POC-DISC03](research/discovery/poc-disc03/README.md) | Keycloak configuration discovery | Critical | The [inventory](research/discovery/poc-disc03/results/inventory.json) keeps realm and client roles, client scopes, composites and protocol mappers distinct. [Fixture checks](research/discovery/poc-disc03/results/outcomes.md) cover broken links, cycles and data minimization. |
| [POC-DISC04](research/discovery/poc-disc04/README.md) | RabbitMQ topology discovery | Critical | [18 deployments](research/discovery/poc-disc04/results/outcomes.md) showed that a higher priority policy redirected a rejected message without changing a binding. Queue arguments could override the policy key. The inventory retains both sources. |
| [POC-DISC05](research/discovery/poc-disc05/README.md) | Wolverine and MassTransit discovery | High | [Both adapters](research/discovery/poc-disc05/results/outcomes.md) identified publisher, handler and routing changes. A PostgreSQL row confirmed the Wolverine inbox. The legacy adapter leaves processing mode unknown even for a durable queue. |
| [POC-DISC06](research/discovery/poc-disc06/README.md) | Convention and exception resolution | Critical | [Replay](research/discovery/poc-disc06/results/outcomes.md) retained IAM02 and DISC05 defaults without YAML. Conflicting scopes require review. Exact exceptions name an owner, reason, rule and last valid UTC day. A replacement handler lost the old exception. |
| [POC-DISC07](research/discovery/poc-disc07/README.md) | Cross-source architecture matching | Critical | [24 comparisons](research/discovery/poc-disc07/results/outcomes.md) connect route requirements to scoped role candidates and publications to reachable queues. All 85 needs and unused definitions remain visible. |
| [POC-DISC08](research/discovery/poc-disc08/README.md) | Architecture snapshot and drift detection | High | [19 comparisons](research/discovery/poc-disc08/results/outcomes.md) · Incomplete captures preserve unknowns and known changes. |
| [POC-DISC09](research/discovery/poc-disc09/README.md) | OPA vs CH policy engine benchmark | Medium | [Same report on 4,080 cases](research/discovery/poc-disc09/results/agreement.md). The C# build caught five of [nine seeded mistakes](research/discovery/poc-disc09/results/faults.md). `opa check` caught one, or three with a schema and restricted built-ins. Another Rego style would raise that to five. |

### SonarQube Community Build track

Keep CH verdicts available locally and on pull requests. Compare native detection first. Importing CH findings into the baseline would hide gaps and double-count detections. Use a separate project for the combined run.

| Stage | Experiment | Research question |
|---|---|---|
| [POC-SQ04](research/sonarqube/poc-sq04/README.md) | Combined analysis | [Seven scans](research/sonarqube/poc-sq04/results/outcomes.md) of 51 seeded violations. SonarQube found none with its default profile and 10 with all rules. SARIF import kept all 102 ch-arch findings, one without its location. |

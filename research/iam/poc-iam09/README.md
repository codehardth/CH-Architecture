# POC-IAM09 · Permission drift

[Matrix](results/outcomes.md) · [Verified grants](results/grants.json) · [Evidence](results/evidence.json) · [Core](Core/Access.cs)

**การไม่มี diff ยังบอกไม่ได้ว่าสิทธิ์ถูกต้อง** ถ้าบัญชียังเขียนได้หลังวันอนุมัติสิ้นสุด ต้องรายงานการใช้สิทธิ์เกิน แม้ role และ mapper จะเหมือนเดิม

The [launcher](tokens.py) imports IAM03's 14 synthetic service accounts and two additional profiles into a disposable Keycloak 26.8.4 realm. One receives write through the writers group. The other replaces the role mapper with a fixed write claim. The [IAM03 validator](../poc-iam03/Session.cs) checks each token before we keep a small projection. Tokens and secrets are never part of the reports.

The study pairs different test clients as alternative configurations of the same logical reporter. It does not mutate a running account or measure propagation delay. Each pair names the two profiles explicitly. The baseline contract is read-only on ch-orders. A pre-approved write must match the dataset, principal, claim, permission and inclusive date range. A missing approver fails the check. Approval dates are fixed scenario inputs.

[DISC08](../../discovery/poc-disc08/README.md) measures additions and removals. A separate policy check compares the entire current grant set with the trusted contract. This catches an existing excess under a different group and expiry with no token change. A missing observation cannot prove revocation. A token rejected for audience is an observed denial for this API. A missing required read triggers review. Known excess blocks even if the baseline is unavailable.

Scope is the verified flat permission set for the fixture audience. An unchanged grant reached through a different mapper can require a separate configuration review. The `wrong-source` profile, where another client issues the same permission name, is captured without a transition because its projection shows no change. An approval that matches no current grant is not reported, even after it expires. These comparisons do not infer cause from token claims alone or audit resource ownership.

## Reproduce here

Use the pinned SDK, Java 21, Python 3.12 and curl. The first run replays saved grants. The second issues fresh tokens.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 tokens.py
```

Pass `--archive /absolute/path/to/keycloak.tar.gz` for a local copy of the pinned distribution. Use `--write` on a reviewed live run to refresh all three reports.

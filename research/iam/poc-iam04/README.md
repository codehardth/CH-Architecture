# POC-IAM04 · Cross-layer permission consistency

[Decision matrix](results/outcomes.md) · [Per-call evidence](results/evidence.jsonl) · [Policy comparison](Core/Parity.cs)

**ถ้าทั้ง API และ handler ให้คำตอบเหมือนกัน แปลว่าสิทธิ์ถูกต้องแล้วหรือยัง?** เมื่อทั้งสองฝั่งตรวจเพียงว่า login แล้ว ผลตรงกันครบ 30 คู่ แต่มี 15 คู่ที่เรียกงานได้โดยไม่มี permission ที่กำหนด แม้แก้ให้ทั้งคู่ตรวจ permission ก็ยังพบสิทธิ์ที่ไม่ตรงกับเจตนา 3 คู่จากการตั้งค่า mapper ใน IAM03

## Experiment

The [harness](EntryPoints.cs) submits each operation over loopback Kestrel with ASP.NET Core JWT Bearer and via Wolverine 7.4.3 local `IMessageBus.InvokeAsync`. Both paths reach the same instrumented operation. A success requires exactly one use-case call and a denial requires zero. The worker returns an application decision expressed as a status code. It does not speak HTTP.

- Reuse all 14 [IAM03](../poc-iam03/README.md) accounts and one absent token. Each pair uses the same caller, action and fresh token when available. Token validation runs independently on each path. A missing token and the wrong audience must yield 401. A valid identity without the required permission must yield 403 in the guarded profile.
- GET and POST on `/api/orders` require `order.read` and `order.write` respectively. The separate `/control/orders` routes deliberately require login only. Worker profiles require the operation permission, login alone or both permissions. The test driver selects the profile. All five combinations run both operations, giving 150 pairs.
- The trusted dispatcher binds the validated identity and operation to a single-use in-memory ID. Every command asserts a permission in its body. The handler ignores it. A live control has a read-only caller name `order.read` in the body of a write command, which must yield 403. Additional live controls change the bound action, retry a consumed context and repeat a successful invocation. Offline controls reject denied calls with effects, duplicate effects and anonymous success.
- Compare each route with the verified claim rule and separately compare the claim with the account's intended grant. Mapping differences repeat across profiles. Counts in the table are per profile. The JSONL records decision codes and use-case calls for both paths.

## Findings

The guarded profile agreed with the claim rule in all 30 pairs. The billing mapper still allowed one unintended read. A nested claim and a disabled mapper withheld one read and one write. These three discrepancies survive policy parity. Making just the worker login-only admitted seven more reads and eight more writes. The inverse control found the same counts on HTTP. Requiring both permissions on the worker excluded five valid operations.

This measures authorization at service entry points with synthetic service accounts. The single-use context stays inside one process. It does not establish identity propagation over RabbitMQ, replay resistance across restarts, resource ownership or tenant isolation. No customer data, production configuration or broker is needed.

## Reproduce

From this directory with .NET 10.0.405, Python 3.12, Java 21 and curl, run the commands below. Building IAM04 also builds IAM03.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
python3 ../poc-iam03/live.py --offline --with-worker
python3 ../poc-iam03/live.py --with-worker
```

The first run replays both studies from saved evidence. The second creates a new loopback Keycloak instance, verifies IAM03, then passes the same short-lived test inputs to IAM04 via stdin. For a local distribution use `--archive /absolute/path/to/keycloak.tar.gz`. Adding `--write` to the live command regenerates **both** sets of reports.

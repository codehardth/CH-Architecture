# POC-DISC03 · Keycloak configuration discovery

[Keycloak comparison](results/keycloak.json) · [Fixture checks](results/outcomes.md) · [Inventory](results/inventory.json) · [DISC01 graph](results/graph.json) · [CI](../../../.github/workflows/poc-disc03.yml)

**เราตรวจโครงสร้างสิทธิ์จาก Keycloak ได้แค่ไหนโดยไม่เก็บข้อมูลลับในรายงาน?** การทดลองนำ [realm จำลอง](fixtures/realm.json) เข้า Keycloak 26.8.4 แล้วอ่านผล export กลับมา พบว่า `order.read` เป็นคนละ role ในระดับ realm, client `ch-orders` และ client `ch-billing` การเทียบจากชื่ออย่างเดียวจึงเสี่ยงจับคู่ผิด

ข้อมูลฝั่งแอปที่เลือกตรวจตรงกันทั้งหมด แต่เมื่อรวม client และ scope ที่ Keycloak สร้างให้อัตโนมัติ ผลทั้ง realm เป็น `Review` เพราะมี mapper อีกสามประเภทที่ตัวอ่านยังไม่รองรับ กราฟนี้เก็บการตั้งค่า ส่วนการยืนยันสิทธิ์ที่ผู้ใช้ได้รับจริงต้องตรวจ token และการบังคับใช้ที่ API เพิ่มเติม

## What survived the round trip?

| Inventory | Synthetic application after export | Whole exported realm |
|---|---:|---:|
| Clients | 3 | 9 |
| Realm roles | 4 | 6 |
| Client roles | 4 | 35 |
| Client scopes | 2 | 4 |
| Links | 13 | 49 |
| Protocol mappers | 3 | 6 |
| Assessment | Complete | Review |

[verify-keycloak.sh](verify-keycloak.sh) checks the distribution digest, creates a disposable local database, imports the synthetic application and exports one realm with users skipped. It compares the application records by value and checks the whole-realm counts and issue codes against [the recorded result](results/keycloak.json). CI fails on a changed application mapping even if the counts stay the same. The three additional mapper types in this run were `oidc-audience-resolve-mapper`, `oidc-usermodel-attribute-mapper` and `oidc-admin-api-audience-mapper`.

Keycloak wrote `userinfo.token.claim` into all three application mappers when the first version of the fixture left it out. The fixture now states that value so the comparison covers it.

The comparison is scoped to clients and client scopes starting with `ch-`, their client roles three named realm roles (`staff`, `supervisor`, `order.read`) and the default role. It retains links crossing that boundary. Keycloak adds its own members to the default role, and the comparison keeps only the members that belong to the application. Generated IDs, array positions and fields outside the reader's vocabulary are excluded. These selectors belong to the fixture comparison. The stdin inspector examines every client and scope in its input.

## Evidence model

```mermaid
flowchart TD
    R["Realm export"] --> I["Allowlisted inventory"]
    I --> A["Assess references and coverage"]
    A --> P["Counts and issue codes"]
    I --> F["Synthetic fixture checks"]
    F --> G["DISC01 clients and roles"]
    F --> S["Scope and mapper evidence"]
    I --> C["Compare application records"]
    E["Seed inventory"] --> C
```

- [RealmReader](RealmReader.cs) captures client flags, role owners, composite members, default and optional scope attachments, role scope mappings, the realm's default role and selected OIDC mapper settings. Mapper settings include the role prefix and the flags for access, ID, user info, introspection and lightweight tokens. JSON Pointers locate the item names and mapping targets in the fixture. Application links include three scope attachments, five composite members and five role scope mappings.
- A role key includes the kind, name and owning client where applicable. In `clientScopeMappings` the dictionary key names the owner of the role. A row's `client` or `clientScope` names the target of the mapping. The reader keeps both dimensions.
- [Core](Core/Inventory.cs) evaluates the materialized inventory. CH.Purity checks it at build time. Missing references, unsupported mappers and unknown settings on a supported mapper require review. Composite cycles also require review because Keycloak accepts them and still issues tokens. Duplicate identities and contradictory attachments fail the check.
- [Projection](Projection.cs) emits the DISC01 subset of client declarations, role declarations and client ownership links. Its only expected provider is Keycloak. The companion inventory retains scopes and protocol mappers. A scope mapping never becomes a user assignment. A test changes an access-token flag and confirms that only the inventory detects the change.

## Reproduce

Run from `research/discovery/poc-disc03` with the [pinned .NET SDK](global.json) and Python 3.12.

```bash
dotnet restore Disc03.csproj
dotnet build Disc03.csproj -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 verify_cli.py
dotnet run -c Release --no-build -- --inspect < fixtures/realm.json
```

The [53 controls](results/outcomes.md) and [22 process checks](verify_cli.py) use local data. To repeat the real import and export on Linux with Java 21, Bash, curl, tar and sha256sum, run the following command after the build.

```bash
bash verify-keycloak.sh
```

The script can also take the path to a cached Keycloak 26.8.4 tarball. It runs the import and export commands with a clean environment, compares only aggregate output on disk and removes the temporary installation, database, logs and raw export on exit. The run requires no external realm, credentials or message broker.

## Input and reporting boundaries

Use an already redacted, single-realm JSON object for `--inspect`. The reader expects explicit `defaultRole`, `clients`, `roles.realm`, `roles.client`, `clientScopes`, `scopeMappings` and `clientScopeMappings` sections. Omitted sections can indicate partial collection. The inspector reports inventory counts and the number of findings per issue code. It does not name the affected items. It reads stdin into memory, ignores unrelated fields and writes no input file. Keep actual exports outside the checkout. Only `--write` regenerates the named inventory and graph, using the checked-in synthetic fixture. Do not replace that fixture with external data.

| Inspector exit | Meaning |
|---|---|
| 0 | Complete within the supported projection |
| 3 | Review incomplete or unsupported evidence |
| 2 | CheckFailed due to invalid input or conflicting data |

A realm that Keycloak 26.8.4 creates with its default clients and scopes also returns Review. Its three SAML scopes appear as `UnsupportedProtocol`, their three mappers as `UnsupportedMapperProtocol`, 34 OIDC mappers as `UnsupportedMapper` and one unread setting as `UnknownMapperSetting`. Compare these counts between runs instead of expecting exit 0. `IncompleteExport` is reserved for data missing from the export.

`--verify-export` is the integration test comparison. Exit 0 means the fixture matched and the realm had no hard failures. The wider realm can still require review. The shell script additionally checks the stored realm summary.

The reader covers selected settings of OIDC client-role, realm-role and audience mappers. Every new user receives the default role and its members, but existing users can have a different set. The reader does not reconstruct users, group grants, realm-wide default scope templates, arbitrary mapper logic, effective token claims or API decisions. No production credentials, remote Admin API, live tokens or product CLI changes are involved. See the [research sequence](../../../ROADMAP.md#research-sequence) for IAM checks.

[Keycloak import and export](https://www.keycloak.org/server/importExport) · [Realm representation](https://www.keycloak.org/docs-api/latest/rest-api/index.html#RealmRepresentation) · [Pinned release](https://github.com/keycloak/keycloak/releases/tag/26.8.4)

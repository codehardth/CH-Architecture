# POC-DB04 · Redis key ownership

[Results](results/outcomes.md) · [Declaration](fixtures/declared.json) · [Evidence](results/evidence.json) · [Rules](Core/Ownership.cs) · [CI](../../../.github/workflows/poc-db04.yml)

**ถ้าแต่ละ service มี prefix และ ACL ของตัวเอง ข้อมูลใน Redis ที่ใช้ร่วมกันจะปลอดภัยแล้วหรือยัง?** ยังไม่พอ การทดลองนี้เจอห้าช่องที่ prefix อย่างเดียวกันไม่อยู่

- คำสั่งที่ไม่มี key เช่น `FLUSHDB` ไม่ถูกจำกัดด้วย pattern เลย service ที่มีสิทธิ์แค่ `orders:*` และรันคำสั่งนี้ได้จะลบข้อมูลของทุก service ได้
- สิทธิ์ `+@write` รวม `FUNCTION FLUSH` ซึ่งลบ function ของทั้ง server ไว้ด้วย ต้องเพิ่ม `-@scripting` เอง
- การให้สิทธิ์อ่านอย่างเดียว (`%R~`) กับ cache แบบ sliding ทำให้ผู้อ่านพัง เพราะ `IDistributedCache` ต้องต่ออายุ key ทุกครั้งที่อ่าน
- การเขียนทับด้วย `SET` ธรรมดาลบวันหมดอายุเดิมทิ้ง key จึงค้างอยู่ตลอดไปโดยไม่มี error
- ชื่อ field เปลี่ยนจาก `Amount` เป็น `amount` แล้วผู้อ่านได้ราคา 0 โดยไม่มี error

## What it checks

Three services share one Redis server. The [declaration](fixtures/declared.json) names each owner, its key families, the stored format, the expiry rule and who may read. The lab installs real ACL users, writes through StackExchange.Redis and the Microsoft `RedisCache`, then takes a snapshot of accounts, key types, field names and expiry. The snapshot holds no values. The checker compares it with the declaration and never contacts the server.

After the snapshot, a real client tries the operation in question. Every case must match both the exact findings and that observed outcome. All 35 did on Redis 8.12.2, with 4 passing, 26 blocked and 5 sent to review. The permission model also agreed with `ACL DRYRUN` on 9,256 combinations of account, command and key.

| Question | Findings |
|---|---|
| Can a service reach keys it does not own? | `ForeignRead`, `ForeignWrite`, `KeylessWrite`, `AdministrativeCommand`, `UndeclaredAccount`, `NoPassword` |
| Can it still do its own work? | `OwnerReadDenied`, `OwnerWriteDenied`, `OwnerRefreshDenied`, `ReaderDenied`, `SlidingRefreshDenied`, `MissingAccount` |
| Does the stored data match the format readers expect? | `TypeMismatch`, `FormatMismatch`, `FieldMismatch` |
| Will the key leave when it should, and stay when it should? | `MissingExpiry`, `ExpiryTooLong`, `UnexpectedExpiry` |
| What could the check not settle? (review) | `UnownedKey`, `UndeclaredFamily`, `KeyNamesVisible`, `UnsupportedRule`, `FieldExpiryOnly`, `UnscannedDatabase` |

## What the cases showed

- **A prefix needs its separator.** `~orders*` also covers `orders-archive:1`. `~orders:*` does not.
- **`-@dangerous` is not enough to hide key names.** It removes `FLUSHDB`, `FLUSHALL` and `KEYS`. `SCAN` and `RANDOMKEY` stay available until they are removed by name. A client that can scan sees the key names of other services even when it cannot read the values.
- **A selector can undo a correct rule.** The root permissions of the user looked right while `(+set ~catalog:price:*)` still let it replace a price.
- **Sharing a sliding entry needs two more commands.** `(+expire +pexpire %W~catalog:page:*)` let the reader renew the entry without letting it change the content. With `EXPIRE` alone, a 90.5-second entry failed, because `RedisCache` sends `PEXPIRE` when the time has a fraction of a second. The reader can still shorten the expiry and make the entry disappear early. The alternative is absolute expiry, as in the baseline.
- **Rules apply in order, so a later category can undo an earlier removal.** `-@dangerous … +@keyspace` brought `FLUSHDB` back.
- **`+acl` is enough to reach everything.** The account granted itself `~*` and read an invoice. The checker reports every command in `@admin`, including old names such as `SLAVEOF`.
- **`INCR` on an expired counter creates a key that never expires.** A rate limiter then stops resetting.
- **ACL patterns do not separate numbered databases.** A key with the same name in `db1` was readable with the same grant.
- **A forgotten `InstanceName` is caught by a narrow ACL.** With `~*` the entry `42` was stored with no owner.

## Run it

Build with the [pinned SDK](global.json) from `research/database/poc-db04`. The replay needs no server.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

The live run needs an empty, disposable Redis on 127.0.0.1. **It deletes every key and replaces the ACL users.** It refuses to start when any database holds keys.

```bash
docker compose up -d --wait
DB04_REDIS=127.0.0.1:46379 dotnet run -c Release --no-build -- --check
docker compose down -v
```

Use `--write` only to refresh the evidence after reviewing a change.

## Limits

- The three services, their keys and their ACLs are synthetic. No production Redis was read, so the rate of false alarms on real key layouts is unknown.
- Findings describe one moment. A key that was missing or already gone when the snapshot was taken is not checked, and a large server would need sampling. Reading a key's format requires an operator account that can read its value.
- The model covers patterns with `*` and `?`, categories and whole commands. Character classes, escapes, and any command or category that the snapshot does not list go to review. It treats a pattern as owned when the text before its first wildcard starts with the owner's prefix.
- Field names are compared, not value types or units. Lists, sets, sorted sets and streams are checked for type and expiry only.
- The official Redis 8 image loads modules such as JSON and search. Their commands are left out of the snapshot, so a rule that names one goes to review. Broad rules such as `+@all` also cover module commands, and the checker does not judge those.
- Declared operator accounts are checked for a password only.
- Running Lua scripts and functions, channels, cluster slots, eviction and replicas were not tested. The expiry in evidence is rounded up to ten seconds, so an expiry less than ten seconds over its limit can pass.

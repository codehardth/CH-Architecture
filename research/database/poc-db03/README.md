# POC-DB03 · MongoDB documents, validators and versions

[Results](results/outcomes.md) · [Application versions](Clients.cs) · [Evidence](results/evidence.json) · [Rules](Core/Agreement.cs) · [CI](../../../.github/workflows/poc-db03.yml)

**ถ้า MongoDB มี validator แล้ว แอปเวอร์ชันเก่าและใหม่จะใช้ข้อมูลชุดเดียวกันได้เลยไหม?** ไม่เสมอไป validator ตรวจตอนเขียนเท่านั้น และไม่รู้ว่าแอปแต่ละเวอร์ชันอ่านอะไรได้

- แอปเก่าที่อ่านทั้งเอกสารแล้วบันทึกกลับทำให้ field ใหม่หายไป ในการทดลองนี้ `Currency` หายโดยไม่มี error เมื่อแอปเขียนเลขเวอร์ชันเก่าทับด้วย
- ยอดเงินที่เวอร์ชันเก่าเก็บเป็นข้อความ แอปอ่านได้ปกติ แต่ `$sum` ข้ามไปเงียบ ๆ ผลรวมได้ 42.5 ทั้งที่ควรเป็น 52.5
- เปิด validator แบบ `strict` ทับข้อมูลเก่า เอกสารเก่าจะแก้ไม่ได้แม้แก้ field ที่ถูกต้องอยู่แล้ว
- validator ที่ลืม `required` หรือพิมพ์ชื่อ field ผิดตัวพิมพ์เล็กใหญ่ยังดูเหมือนทำงาน แต่ปล่อยเอกสารเสียเข้ามา

## What it checks

Three things have to agree: the shapes that active writers produce, the documents already stored, and what each active reader can accept. The validator is a fourth party that may allow too much or too little.

Writers and readers are real classes mapped by the .NET driver. A writer's shape comes from serializing one object of its class, so the types follow the code. An optional field needs a second object with the field filled in. For a reader that saves whole documents, the driver loads and rewrites one document of each shape. The snapshot is grouped by an aggregation on the server. It returns field names, BSON types, document counts and the version number, and no other value.

All 40 deployments on MongoDB 8.0.40 matched both the expected findings and the outcome of a real operation, with 9 passing, 27 blocked and 4 sent to review. Two independent comparisons back the rules. The server and the model judged 3,028 documents the same under `$jsonSchema`, and the driver agreed with every declared reader on the count listed in the [results](results/outcomes.md#checker-controls).

| Question | Findings |
|---|---|
| Can each active reader use what is stored and what will be written? | `MissingField`, `UnknownField`, `UnreadableType`, `SilentDefault`, `QueryTypeMismatch` |
| Does an old version damage newer documents? | `LostOnSave`, `SaveRejected` |
| Will the validator refuse a legitimate writer? | `WriterRejected` |
| Does it let in documents that readers cannot use? | `NoValidator`, `ValidatorNotEnforced`, `ValidatorAdmits` |
| Can stored documents still be updated? | `StoredInvalid`, or `LegacyInvalid` for review under `moderate` |
| What could the check not settle? (review) | `UndeclaredVersion`, `MissingVersion`, `PartialScan`, `UnsupportedValidator`, `UnknownSave` |

## What the cases showed

- **By default the .NET driver refuses unknown fields.** A strict old reader failed on the first document with `Currency`. `[BsonIgnoreExtraElements]` fixes the read, but then a full save drops the field. `[BsonExtraElements]` or a `$set` update keeps it.
- **`[BsonRequired]` checks presence only.** The driver still puts a stored `null` into a required string. The first version of our model missed this and the driver comparison caught it.
- **A default does not replace a stored `null`.** `[BsonDefaultValue]` covers a missing field only.
- **A new version can fail when it saves an old document.** It added `Currency` and kept version 1, which neither branch of the validator allows. This happens in the middle of a rollout.
- **An optional property is written as `null`.** A rule of `bsonType: string` rejects it. `[BsonIgnoreIfNull]` leaves the field out and the write passes.
- **Moving a property from `int` to `long` breaks a validator that says `int`.**
- **`moderate` keeps old documents editable** and still checks inserts. It suits the period before a backfill ends, so old documents are reported for review.
- **A writer with bypass rights ignores the validator.** The snapshot cannot see that privilege. It only sees the result afterwards.

A safe order for this change was: make readers tolerate the new field, allow both shapes in the validator, deploy the new writer, backfill, then narrow the validator. The first two cases are the end and the middle of that path. During the middle, update old documents with `$set`, or raise their version number when saving them whole once no strict old reader is left.

## Run it

Build with the [pinned SDK](global.json) from `research/database/poc-db03`. The replay needs no server and repeats the driver comparison.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

The live run creates a database with a random name on a disposable server and drops only that one.

```bash
docker compose up -d --wait
DB03_MONGO=mongodb://127.0.0.1:47017 dotnet run -c Release --no-build -- --check
docker compose down -v
```

Use `--write` only to refresh the evidence after reviewing a change.

## Limits

- The collection, the versions and the documents are synthetic. No production database was read, so the rate of false alarms on real collections is unknown.
- Only top-level fields are compared. Nested documents and arrays need the same rules applied by path.
- The schema model covers `bsonType`, `required`, `properties`, `additionalProperties`, `anyOf` and integer `enum`. Below a property it covers only `bsonType`, and `enum` for the version number. Any other keyword sends the validator to review.
- The model compares types, not values. Text such as `abc` in a decimal field would be reported as readable, although the driver fails on it.
- The probes for a loose validator remove a field, replace it with `null` or a boolean, add an unknown field for a strict reader, or put text in a summed field. They do not explore every possible document.
- Each writer is judged by the sample objects it declares. An optional field without a filled-in sample is not checked.
- `LostOnSave` and `SaveRejected` depend on the declaration saying that a reader saves whole documents. The checker does not read that from application code.
- Indexes, sharding, change streams, transactions and drivers other than MongoDB.Driver 3.14.2 were not tested.

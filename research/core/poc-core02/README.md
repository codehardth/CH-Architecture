# POC-CORE02 · Strongly typed architecture specifications

**ผลทดลอง** อ่านไฟล์เดิมของ POC-04 และ POC-13 เป็นโมเดล C# บน .NET 11 ได้ครบทั้งสองแบบ ค่าที่อ่านได้ตรงกับตัวอ่าน Python เดิม 19 กรณี และปฏิเสธอินพุตที่ผิดตามคาดอีก 77 กรณี การผ่านขั้นนี้หมายถึงอ่านสเปกได้ ส่วนการตรวจโค้ดกับสเปกเป็นงานของขั้นถัดไป

[Models](Core/Specification.cs) · [Consistency checks](Core/Consistency.cs) · [All 96 results](results/evidence.json) · [CORE01 decision](../poc-core01/ADR-CORE01-001.md)

## Try it

From a trusted repository checkout with SDK 11.0.101, Python 3.12 and access to NuGet, run the following commands.

```sh
cd research/core/poc-core02
python3 -m pip install PyYAML==6.0.3
python3 ../poc-core01/selfcheck.py --project-root .
python3 verify.py
dotnet Reader/bin/Release/net11.0/Reader.dll fcis ../../fcis/poc-04/architecture.yaml
dotnet Reader/bin/Release/net11.0/Reader.dll gate ../../fcis/poc-13/architecture.yaml
```

The reader itself only needs .NET and its published dependencies. The verifier performs a locked restore, builds the CLI and checks the evidence. Use `python3 verify.py --record` only after reviewing an intentional change. Python is the reference and test harness.

## Two explicit version 1 profiles

| Argument | Input | Domain meaning |
|---|---|---|
| fcis | [POC-04](../../fcis/poc-04/architecture.yaml) | Three layers with separate allowed and expected dependencies, union restrictions, effect ownership, immutability and unresolved-call handling |
| gate | [POC-13](../../fcis/poc-13/architecture.yaml) | Seven mandatory checks with typed database layer and stream directions |

The caller chooses the profile, so a misspelled field cannot select another schema. [Document.cs](Reader/Document.cs) retains YAML source positions, detects duplicate keys before binding and rejects unsupported syntax. [Binding.cs](Reader/Binding.cs) enforces closed key sets, field types, qualified identifiers and relative paths. Only the Reader references YamlDotNet. The locked package version is 18.1.2.

The Core receives immutable record values with enums and bit sets. It checks the relationships between permissions, expected uses, bindings and layer identities. In the real FCIS file, Infrastructure may depend on Core but has no expected uses. The two values remain distinct. Fixed requirements such as enforced Core purity and Shell execution are checked on input and implied by the profile. The JSON projection omits these constants. The record constructors alone do not validate untrusted inputs.

## Verification and diagnostics

[verify.py](verify.py) exercises a separate CLI process per case. For 19 accepted files, it compares every projected field with the original Python parsers, including reordered YAML and policy changes from POC-04. The harness replays only policy edits. A valid specification can still describe a project that fails its architecture tests. For 77 rejected inputs it requires exit 2, the expected code and path, a useful message, positive coordinates and no model. It checks exact locations for duplicate keys, unclosed collections and an invalid SSE action, then compares the complete snapshot. The error cases are expectations of this reader. Some are stricter than the earlier Python parsers.

| Code | Reason | Rejected |
|---|---|---:|
| SPEC000 | Missing file, size limit or encoding | 6 |
| SPEC001 | YAML syntax, document count or unsupported features | 14 |
| SPEC002 | Duplicate mapping key | 4 |
| SPEC003 | Missing or unknown key | 11 |
| SPEC004 | Type, version, name or closed choice | 27 |
| SPEC005 | Noncanonical path | 6 |
| SPEC006 | Inconsistent policy or duplicate dependency | 9 |

Success prints one JSON object with profile, version and model and returns 0. Failure prints the first diagnostic and returns 2. For example, changing the SSE action to `publish` gives the following output.

```json
{"status":"check-failed","diagnostic":{"code":"SPEC004","path":"checks.sse.action","line":25,"column":13,"message":"Expected one of send, receive"}}
```

Coordinates start at one. A missing field points to its parent. File failures use the root and 1,1.

## Limits and self-check

- The accepted subset is one UTF-8 document up to 64 KiB, maximum depth 12 below the root, case-sensitive keys, literal version 1 and lowercase unquoted booleans. Quote number-like or otherwise ambiguous strings. Tags, anchors, aliases and merge keys are excluded. Qualified names use ASCII.
- Relative path validation is lexical. Only the supplied YAML file is opened. File existence, symlink containment, referenced plugin policies and actual source dependencies still belong to the consuming gate. Existing POC-04 and POC-13 CLIs remain unchanged.
- The [shared self-check](../poc-core01/selfcheck.py) compiles this Core with CH.Purity. Clean builds bracket an injected clock read (FC012), opaque callback (FC012U) and the advisory Array.Length probe. Review warnings fail the build. This check covers the model and consistency functions, leaving parsing and IO in the shell. Full self-hosting remains CORE06.
- CORE03 can consume these typed values and observed evidence to decide pass, review, block or check-failed. This experiment does not implement that engine.

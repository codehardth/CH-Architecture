# POC-SQ01 · Does Community Build already report these violations?

[Results](results/outcomes.md) · [Case matrix](results/matrix.csv) · [Server evidence](results/native.json) · [Unpaired scenarios](results/unpaired.csv)

**สรุป** ทดลองกับ SonarQube Community Build 25.12 ในเครื่องทดสอบสองโปรเจกต์โดยเปิด Sonar way ทั้ง C# และ TypeScript ได้ผลตรงกัน การเตือนในไฟล์เดียวกันอาจมาจากคนละสาเหตุ เช่น แนะนำให้เปลี่ยนคลาสเป็น static ในไฟล์ที่อ่านเวลาระบบ จึงต้องเทียบสิ่งที่กฎระบุจริงก่อนนับว่าตรวจซ้ำกัน

## Evidence and interpretation

Two fresh project keys produced byte-identical normalized snapshots. Of 301 staged cases, 300 had all their primary files indexed. Generated.g.cs was absent from the server file list. We record it as missing. File presence gives no guarantee that every analyzer or path ran.

- Sonar returned **191 native issues** and **11 compiler diagnostics**. No CH report, custom profile or external analyzer was supplied. Normal .NET scanner processing imports compiler diagnostics. CS8509 and CS8846 identified two missing union cases. Crediting those to native rules would overstate overlap.
- Native rules flagged 136 of the 300 indexed cases for some reason. Our [manual mapping](rules.yaml) identified one direct match on a policy-only probe. S2223 flags the public writable static field in State. In GlobalRead it flags the field and leaves the question of reading it from a pure function unresolved. S6759 recommends read-only props in both pure components and the mutating component. Related advice is recorded separately.
- Among the 167 expected violations and 101 controls with binary labels, no native finding stated the same architectural violation under this mapping. The reference tools blocked 161 violations and referred six for review. They blocked four controls in the POC-05 replay (LocalArray, Memory, LocalSeed and UnmarkedLocalArray) and referred eight controls. Review is an abstention. The counts describe these fixtures and this post-run judgment only. Do not infer a general detection rate or treat an unrelated warning as a false alarm.
- Retain separate architecture checks in pull requests. Test external issue import in SQ02 using a different key so the native comparison stays independent.

## What was compared

Reference decisions come from committed experiments. This run regenerates the source and runs the native scanner. It does not rerun every historical tool. The reference column includes several engines and is unsuitable for ranking products.

| Input | Rows | Reference and adaptation |
|---|---:|---|
| POC-01 | 76 | [POC-05 .NET 11 source replay](../../fcis/poc-05/results/replay.csv) of 72 marked examples and four unmarked controls. Preserve .g.cs and compile library support separately. |
| POC-03 | 47 | [Union decisions](../../fcis/poc-03/results/evidence.json). Isolate namespaces per trial, compile both layers in one assembly. Intentional policy variants share source shape. |
| POC-06 | 33 | [Ownership candidate](../../fcis/poc-06/results/matrix.csv). Omit 15 replays already represented by POC-01. |
| POC-07 | 32 | [dependency-cruiser](../../fcis/poc-07/results/decisions.csv) under the normal policy. Count only the importer. Target file findings remain in the snapshot. |
| POC-08 | 65 | [CH TypeScript candidate](../../fcis/poc-08/results/decisions.csv) with associated helper files. |
| POC-DB01 | 48 | [Normal policy](../../database/poc-db01/results/evidence.json). Isolate C# namespaces and use support signatures for cross-layer calls. Use the original TypeScript snippets. |

No CH policy is injected into Sonar. The C# build binds signatures without executing probes. The adapter body is a stub. This setup cannot compare assembly identity, actual DB effects or cross-service behavior. We inventory 112 unpaired scenarios separately from POC-02, 04, 05 and 09. Their units are model changes, build outcomes, cross-project evidence and two-version contracts. They are neither passes nor misses. Code quality issues on common support files, compiler diagnostics, opaque dispatch and policy-only labels remain visible outside the binary score. The analysis excludes security hotspots and quality gate outcomes.

## Reproduce

Linux, Python 3.12, Node 24, .NET SDK 11.0.101. Start here in a fresh trusted checkout. Keep assertions enabled. Staging creates a new .work/src and refuses to reuse a prior scan directory.

```bash
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
npm ci --prefix ../../fcis/poc-07
npm ci --prefix ../../fcis/poc-08
python3 prepare.py
python3 compare.py
python3 -m unittest -v
```

The commands above replay committed evidence without a server. To collect a fresh snapshot use a disposable local Community Build with the default Sonar way profiles. Provide SONAR_HOST_URL, SONAR_TOKEN and a fresh SQ_KEY in the environment. Use a test token with project creation, analysis and browse rights. Do not run this against a production project. Scan submission creates a main-branch analysis and uploads the fixtures.

```bash
dotnet tool install --tool-path .tools dotnet-sonarscanner --version 12.2.0
export PATH="$PWD/.tools:$PATH"
bash scan.sh
python3 collect.py
python3 compare.py --live
```

The run used OpenJDK 21, server 25.12.0.117093, C# 10.16.2.130377 and JavaScript/TypeScript 11.7.1.36988. Version 26.12 could not boot Elasticsearch because the lab lacks /proc/self/coredump_filter. The scanner warned that the fallback server is outside support and the JS plugin warned about stale browser metadata. Both successful server tasks completed with 168/168 TypeScript inputs analyzed. These results do not establish behavior on another installation or release.

The collector checks task completion and latest analysis identity, enumerates paginated file and issue lists, and retains only paths, lines, rule IDs, messages and profile metadata. Inspect the mapping on every version change. Unknown rules or source drift stop comparison. Use `python3 compare.py --write` only after reviewing a new live run. The scanner workspace can contain secrets. Keep it local.

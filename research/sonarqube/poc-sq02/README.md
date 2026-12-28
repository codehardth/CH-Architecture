# POC-SQ02 · Generic Issue Report exporter

**ผลทดลอง** ส่งผลจาก CH ไป SonarQube Community Build ได้ครบเมื่อรวมสี่ไฟล์ไว้ในโปรเจกต์สแกนเดียว การสแกนผ่านหลายโปรเจกต์อาจทำให้หลักฐานหายได้แม้เซิร์ฟเวอร์รายงานว่าสำเร็จ จึงตรวจข้อมูลที่อ่านคืนจาก API เทียบกับรายงานต้นทางทุกครั้ง

[Readback comparison](results/outcomes.md) · [Generic report](results/report.json) · [Original traces](../../fcis/poc-05/results/traces.json)

## Policy and scope

The exporter consumes the committed POC-05 default run. Its 33 entries had 18 blocks, 7 reviews and 8 passes. Entries can have several findings, including two different diagnostics at the same line and column. Export each unresolved finding and keep the CH decision independent of import success.

| CH rule | Findings | CH action | Standard severity | Maintainability impact |
|---|---:|---|---|---|
| FC012 | 18 | block | MAJOR | HIGH |
| FC012U | 11 | review | MINOR | LOW |

Both use engine `ch-architecture`, attribute MODULAR and type CODE_SMELL. This is a display mapping for the [generic issue format](https://docs.sonarsource.com/sonarqube-community-build/analyzing-source-code/importing-external-issues/generic-issue-import-format). Only the CH policy assigns block and review. SonarQube returns rule keys such as `external_ch-architecture:FC012`. Quality Gate behavior belongs to POC-SQ03. Native comparison remains in POC-SQ01.

The first call site becomes the primary location. Further hops and the terminal effect become secondary locations. Direct findings use their own site. Roslyn uses one-based lines and columns in these traces. The report keeps one-based lines, converts columns to zero-based UTF-16 offsets and highlights one Unicode scalar because the input has no end span. The exporter rejects inconsistent verdicts, disconnected traces, missing files, path escapes and invalid coordinates. Use matching trusted source and trace revisions. Coordinates alone cannot prove file identity.

## Offline reproduction

Use Python 3.12 and a full checkout. No server or credentials are needed.

```sh
cd research/sonarqube/poc-sq02
python3 -m unittest -v
python3 export.py > /tmp/ch-sq02-report.json
cmp results/report.json /tmp/ch-sq02-report.json
python3 compare.py
```

The exporter accepts `--input` and `--root`. The input can be the committed evidence or a fresh report from the POC-05 scanner. The scan needs the setup in [POC-05](../../fcis/poc-05/README.md) and exits 1 for the deliberately unsafe demo.

```sh
(cd ../../fcis/poc-05 && python3 scan.py --json) > /tmp/scan.json || true
python3 export.py --input /tmp/scan.json > /tmp/ch-sq02-report.json
```

A failed scan is rejected with its message instead of producing an empty report. Exit 0 indicates successful translation even for a blocking policy result. Invalid input exits 2 with no partial report on stdout. Run the upstream CH gate separately. The offline comparison checks all three frozen results. To require complete preservation for one normalized file, run `python3 compare.py results/single.json`.

## Live reproduction

Use a trusted Linux checkout, Java 21, .NET SDK 11.0.101 and dotnet-sonarscanner 12.2.0 on PATH. The isolated server used Community Build 25.12.0.117093 to match SQ01. The scanner warned that this server version is unsupported. Revalidate with your installed version before adoption.

Set SONAR_HOST_URL and SONAR_TOKEN through your environment for a disposable server. Use a fresh key for each analysis and keep the native SQ01 baseline isolated. Commands below create or update test projects. The two negative controls are expected to exit 2 on the measured version.

```sh
SQ_KEY=ch-demo-single bash scan.sh single
SQ_KEY=ch-demo-relative bash scan.sh relative
SQ_KEY=ch-demo-absolute bash scan.sh absolute
```

The default single mode generates a scan-only project over unchanged C# files. The two controls build the actual project graph. Absolute mode rewrites only the temporary copy of the report. These builds have no package dependencies and restore locally. The scanner uploads analysis to the chosen instance. Keep the ignored .work directory private and remove it after the experiment.

The collector waits for the submitted compute task, checks project and latest analysis before and after pagination, and saves normalized readback under .work. The comparison checks indexed files, external rule IDs, severity, impacts, messages, complete ranges, duplicates and secondary order. Missing evidence fails the readback even when the scan itself succeeds. The single-project layout changes build context, so use it to test import fidelity only. CH traces still come from the original multi-assembly experiment.

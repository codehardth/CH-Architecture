# POC-SQ03 · Quality Gate and pull request enforcement

**ข้อค้นพบ** บนโค้ดเดิม Sonar way รายงาน OK แม้เพิ่ม CH 29 รายการ ขณะที่ Gate ที่กำหนดจำนวน issues รวมให้ผล ERROR แม้นำเข้าเฉพาะ 11 รายการที่ต้องรีวิว จึงควรแยกผล CH ใน PR และเก็บผล SonarQube สำหรับวิเคราะห์ร่วมกัน

[Main branch measurements](results/main.json) · [PR exercise](results/pr.json) · [Import fidelity](../poc-sq02/README.md)

## Main branch experiment

Community Build 25.12.0.117093, SonarScanner for .NET 12.2.0, SDK 11.0.101, Java 21. Each run used the same four C# files and the SQ02 single-project layout. The comparison checked the analysis ID before and after reading the issues, including every CH message and secondary location. Each first analysis used a separate project on main. The last one reused the first project with no source edits.

| Analysis | CH primary / secondary | Overall issues | Condition evaluated | Gate |
|---|---:|---:|---|---|
| Sonar way, no import | 0 / 0 | 3 | None returned | OK |
| Sonar way, full import | 29 / 37 | 32 | None returned | OK |
| Custom, no import | 0 / 0 | 3 | Overall issues > 3 | OK |
| Custom, FC012U only | 11 / 1 | 14 | Overall issues > 3 | ERROR |
| Custom, full import | 29 / 37 | 32 | Overall issues > 3 | ERROR |
| Sonar way, rescan with full import | 29 / 37 | 32 | New issues > 0, observed 0 | OK |

The threshold of three was calibrated from this fixture's baseline to expose the effect of the import. It is an experimental control. The FC012U-only report filters the imported findings for that control. The original trace remains unchanged. A scanner upload can succeed while a gate reports ERROR. Conversely, OK on unchanged files gives no assurance about CH compliance or newly edited production code. The scanner warned that this server version is unsupported.

## Independent PR check

Run on a trusted checkout or an isolated Linux CI worker without secrets. The adapter invokes the POC-05 scanner in its own process group, verifies that entry points, exit code and evidence agree, and validates the trace against source. Only a pass yields zero. Review stays nonzero until a human resolves it. The adapter never queries a previous main analysis.

| Scanner path | Observed exit | Meaning |
|---|---:|---|
| Fixed calculation | 0 | pass |
| Clock read via helpers | 1 | block |
| Opaque vendor call | 3 | review |
| Missing method | 2 | check-failed |
| Forced deadline | 2 | check-failed |

The PR regression job checks these outcomes, including expected failures. For actual enforcement, invoke the adapter directly with a trusted policy and preserve its exit code. This POC leaves branch protection and existing workflows unchanged. It does not test native PR decoration, a manual override process or protection against policy edits.

```sh
cd research/sonarqube/poc-sq03
python3 -m pip install -r ../../fcis/poc-05/requirements.txt
python3 -m unittest -v
python3 exercise.py
# Full deliberately unsafe demo, expected exit 1
python3 pr_gate.py ../../fcis/poc-05/architecture.yaml
```

Use Python 3.12 and the pinned SDK above. The unit tests also cover malformed output, partial evidence, crashes, missing executables and timeouts after output. The exercise runs actual scans and a zero-second deadline. Only use `python3 exercise.py --write` to refresh the PR snapshot after reviewing an intentional change.

## Repeat the server measurements

Set SONAR_HOST_URL to a loopback test server with Sonar way as its default and provide SONAR_TOKEN through the environment. Use a fresh prefix. The command creates five disposable projects and one custom quality gate, selects it only on the three controls and submits six analyses. Use a token authorized to administer those lab resources. The server receives the demo source and issues. Keep .work private. This lab is separate from the credential-free PR check.

```sh
python3 lab.py sq03-local
cmp results/main.json .work/sq03-local-results.json
```

The harness records both OK and ERROR. A failure to collect complete evidence stops the harness. The comparison checks the exact snapshot for this server version. Different server settings or versions may change the measured results.

[SonarQube quality gate concepts](https://docs.sonarsource.com/sonarqube-community-build/quality-standards-administration/managing-quality-gates/introduction-to-quality-gates)

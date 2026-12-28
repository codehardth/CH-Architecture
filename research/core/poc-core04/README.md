# POC-CORE04 · Analyzer plugin protocol

ตัวอย่างนี้ให้ C# เรียกตัวตรวจ Python และ Node.js ผ่าน JSON ถ้าตัวตรวจทำงานไม่ครบ ระบบจะรายงาน `check-failed` และยังแสดงผลของตัวตรวจที่เหลือให้ตรวจสอบได้

Can a .NET 11 host keep the seven [POC-13](../../fcis/poc-13/README.md) checks while separating process management from policy? Yes, for the fixtures here. The host binds the same YAML with CORE02, runs two adapters and sends only validated check outcomes to [CORE03](../poc-core03/README.md). It retains the raw evidence for each accepted response.

## Reproduce

Use a trusted Linux x64 checkout, .NET SDK 11.0.101, Python 3.12 and Node 24. From the repository root run the following commands. The virtual environment keeps PyYAML available to isolated Python processes.

```bash
python3 -m venv /tmp/ch-core04-venv
source /tmp/ch-core04-venv/bin/activate
python3 -m pip install -r research/fcis/poc-04/requirements.txt
for dir in research/fcis/poc-08 research/fcis/poc-09 research/fcis/poc-10 research/fcis/poc-11; do
  (cd "$dir" && npm ci --ignore-scripts --no-fund --no-audit) || exit 1
done
cd research/core/poc-core04
python3 verify.py
dotnet Host/bin/Release/net11.0/Host.dll ../../fcis/poc-13/architecture.yaml
```

The last command prints one JSON report. Read `status` and `exit` for the aggregate, then `results[].check`, `covered`, `evidence` and `failure` for each slot. A rejected manifest returns no slot results. Input paths inside the manifest are relative to the repository root.

## Results

[Recorded observations](results/evidence.json) include 48 process probes, two live scans and a duplicate-key manifest rejected with `SPEC002`. The baseline compares **all seven evidence objects** against [POC-13](../../fcis/poc-13/results/evidence.json). The mixed scan changes only temporary copies. The missing analyzer wins the aggregate decision, while the report preserves six other results.

| Slot | Adapter | Required capabilities | Baseline | Mixed scan |
| --- | --- | --- | --- | --- |
| backend | ch.gates | layers, unions, purity | pass | check-failed · removed Purity, AR006 |
| frontend | ch.gates | ts-purity, module-scope | pass | block · Date.now() |
| database | ch.gates | driver-access | pass | block · driver in Core |
| rest | ch.gates | openapi-diff, wire, client | pass | pass |
| grpc | ch.gates | WIRE_JSON, FILE, service | pass | pass |
| sse | ch.streams | asyncapi, sse | pass | review · truncated event |
| ws | ch.streams | asyncapi, ws | pass | block · wrong direction |

CI runs the verifier without changing the snapshot. Use `python3 verify.py --record` only after inspecting an intentional change. The verifier still checks each expected verdict and compares the baseline before recording.

## Wire contract · ch.analyzer/1

[Registry and envelopes](Host/Protocol.cs) define the exact v1 contract. Each operation starts a fresh child process. Read one UTF-8 JSON object from stdin through EOF, write one object to stdout and exit. Every reply echoes the six common fields exactly. Every operation receives a new request ID. The example below shows a handshake request.

```json
{
  "protocol": "ch.analyzer/1",
  "operation": "describe",
  "id": "00000000000000000000000000000001",
  "plugin": "ch.streams",
  "slot": "ws",
  "manifestSha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
}
```

- For `describe`, echo these fields and add only `"capabilities":["asyncapi","ws"]`. Exit 0. The host requires the exact set for the slot, without duplicates.
- For `check`, the host changes the operation and ID and adds `inputs`, the typed mapping for this slot from [the manifest](../../fcis/poc-13/architecture.yaml). Preserve case for database layers and use lowercase `send` or `receive` for actions. Omit `inputs` from the reply. A successful reply for this example follows.

```json
{
  "protocol": "ch.analyzer/1",
  "operation": "check",
  "id": "00000000000000000000000000000002",
  "plugin": "ch.streams",
  "slot": "ws",
  "manifestSha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "status": "pass",
  "covered": ["asyncapi", "ws"],
  "evidence": {"status":"pass","reason":"matched","payloadOnly":true}
}
```

Status and process exit must agree. CORE03 prioritizes `check-failed` (2), then `block` (1), `review` (3) and `pass` (0). A plugin failure supplies an empty coverage list and an evidence object. Other verdicts require all declared capabilities and [slot-specific evidence](Host/Coverage.cs). For example, a passing backend must show a successful build, matching policy and expected analyzer rules for all three layers, including FC012 and FC012U in Core. A compiler error may prevent downstream builds on a block. Core evidence remains mandatory and skipped layers must match the omissions. A project cycle (AR002) or inventory mismatch (AR003) blocks before any build, so the host accepts it without layer evidence.

[Transport](Host/Transport.cs) limits stdout to 1 MiB unless the host raises it for a built-in plugin, stderr to 64 KiB and elapsed time to 15 seconds for describe and 270 seconds for check. Malformed responses, duplicate fields, mismatched IDs, timeouts and missing executables produce a failed check. The host continues to the next slot.

## Scope and trust

- The registry fixes executable names and adapter paths in code. The Python adapter calls the historical POC-13 checks, including the POC-04 demo. The Node adapter invokes POC-11 directly. CI separately checks CORE03 with CH.Purity.
- Only run trusted builds and plugins. Process separation provides no sandbox. SHA-256 identifies the entry manifest only. It does not authenticate plugins, referenced files or fabricated evidence. Terminating descendants is best effort.
- This experiment depends on the checkout and seven mandatory slots. Packaging, initialization in another repository and the [five-minute acceptance test](../../../ROADMAP.md#five-minute-installation-goal) belong to CORE05.

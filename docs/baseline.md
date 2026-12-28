# ใช้ Baseline กับระบบที่มี Technical Debt

[คู่มือเริ่มต้น](getting-started.th.md) · [คำสั่ง CLI](cli-reference.md) · [ใช้งานใน CI](ci-cd.md)

ทีมรับทราบปัญหาเดิมได้โดยไม่ซ่อนปัญหาเหล่านั้นจากรายงานเต็ม `check` ตอบว่าทั้งระบบที่เลือกผ่านกฎหรือยัง ส่วน `baseline diff` ตอบว่ามีรายการเพิ่มจากไฟล์ที่ทีมเคยตรวจแล้วหรือไม่

```mermaid
flowchart TD
    Inspect["ตรวจรายงานเต็มและทบทวนกฎ"] --> Create["baseline create ครั้งแรก"]
    Create --> Diff["แก้โค้ดแล้วรัน baseline diff"]
    Diff -->|ตรวจไม่ครบ| Repair["แก้ policy หรือสภาพแวดล้อม"]
    Repair --> Diff
    Diff -->|มีรายการเพิ่ม| Fix["ตรวจรายการใหม่และแก้โค้ด"]
    Fix --> Diff
    Diff -->|ไม่มีรายการเพิ่ม| Clean{"แก้รายการเดิมแล้วหรือยัง"}
    Clean -->|แก้แล้ว| Update["baseline update แล้วรีวิว diff"]
    Clean -->|ยัง| Keep["ใช้ไฟล์เดิมต่อ"]
```

### ลองกับตัวอย่างส่งฟรี

ใช้ [ตัวอย่าง Shipping](getting-started.th.md#demo) ในโฟลเดอร์ทดลองที่ยังไม่มี baseline หยุดหลังเพิ่มการอ่าน `UtcNow` ครั้งแรก แล้วรันทีละขั้น ตัวอย่างนี้ใช้ `unresolved: review` และมีปัญหาเฉพาะ `FC012`

| ขั้นตอน | ผล `check` | existing / added / resolved จาก `baseline diff` | exit ของ diff |
|---|---|---|---|
| ทบทวน `FC012` แล้วรัน `ch-arch baseline create` จากนั้นเทียบกับไฟล์ที่เพิ่งสร้าง | block | 1 / 0 / 0 | 0 |
| เพิ่มการอ่าน `UtcNow.Day` แบบเดิมอีกจุดในเมธอดเดียวกัน | block | 1 / 1 / 0 | 1 |
| ย้ายการอ่านเวลาทั้งสองจุดไป Shell แล้วส่งวันเข้ามา | pass | 0 / 0 / 1 | 0 |
| รัน `ch-arch baseline update` แล้วเทียบอีกครั้ง | pass | 0 / 0 / 0 | 0 |

การเปรียบเทียบทุกแถวใช้ไฟล์เดิมจนถึงขั้น update จึงมีเพียง 1 รายการเดิมที่นับว่าแก้แล้ว ตรวจ `git diff -- architecture.baseline.json` ก่อน commit อย่าใส่ `--accept-new` ในขั้นตอนอัตโนมัติ เพราะจะบันทึกปัญหาที่เพิ่งเพิ่มด้วย

## Finding baselines

Use a baseline to track existing findings while fixing them incrementally. Review the full report before committing a snapshot. Run from a trusted repository root. Each command scans the selected policy again.

```bash
ch-arch check
ch-arch baseline create
ch-arch baseline diff --format json
# After fixing findings
ch-arch baseline update
# Only after reviewing any additions
ch-arch baseline update --accept-new

# Keep a separate file for the solution policy
ch-arch baseline create --policy solution.yaml --baseline solution.baseline.json
ch-arch baseline diff --policy solution.yaml --baseline solution.baseline.json
```

| Command | Effect | Exit on a complete scan |
|---|---|---|
| `create` | Write all current findings, including warnings, to a new file. | 0 |
| `diff` | Compare without writing. | 1 for additions, otherwise 0 |
| `update` | Remove resolved occurrences. Any addition prevents the entire update. | 1 if refused, otherwise 0 |
| `update --accept-new` | Replace the snapshot with the complete current set. | 0 |

The default is `architecture.baseline.json`. A custom path must be a repository-relative `.json` file with existing parents and no symlinks. Write operations use a temporary file in the same directory. The file uses LF and unescaped Unicode on every operating system. An invalid baseline, mismatched policy path, project, solution or rule coverage, incomplete scan or summarized report returns 2 and leaves the snapshot alone. Use separate files for different scopes. When enabling `dependencies` for the first time, review the full scan and create a new snapshot under a different name before replacing the old one. Editing an existing allowlist can change results without changing rule coverage.

A baseline needs every finding listed individually. Its scan and file may each use 64 MiB, compared with 16 MiB for `check`, because each finding also carries its member and digest. A finding in a linked source file outside the repository root returns 2, since its path depends on the checkout.

Use `--format text` (default) or `--format json`. A completed comparison returns `ch.architecture.baseline.result/1` with `scanStatus`, command `exit`, `written`, totals and per-key counts for existing, added and resolved occurrences. Creation compares against an empty set. Errors use the usual `ch.architecture/1` check-failed report. A successful write can record a blocking scan. **The baseline never changes the exit code or diagnostics of `ch-arch check`.**

### How matching works

The versioned `ch.architecture.baseline/1` file stores sorted keys and positive counts. A source key includes the rule, severity, physical repository-relative file, containing member and a SHA-256 digest of the file, analyzer reason and detail. Line numbers, columns, compiler display mappings and timestamps do not enter the key. Nor do whitespace, line endings and comments inside the target of a write. Moving a finding to another member or file, changing its operation detail or renaming its owner can produce a removal and addition. Identical operations inside one member share a count. For example, adding a second clock read leaves one existing and one added. Replacing one identical occurrence with another inside that member is indistinguishable.

Dependency findings use the source and target project paths. For cycles, a baseline records every reference between two projects of the same group, instead of the one example path in `check`. A new cycle therefore always adds a finding, even beside or inside an existing one, and removing a reference never does. Unmatched entity names include the reason. Each unaccepted generator is one review item with a digest of its operations. Accepted generators stay outside the finding set.

Review policy edits alongside changes to the baseline. Changing the rules in place can change which findings appear. Local comparison uses the file in the working tree. To compare committed changes independently of the baseline file, use the [pull request gate](ci-cd.md#pull-request-gate).

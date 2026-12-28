# ใช้ Baseline กับระบบที่มี Technical Debt

[คู่มือเริ่มต้น](getting-started.th.md#baseline) · [คำสั่ง CLI](cli-reference.th.md) · [ใช้งานใน CI](ci-cd.th.md) · [English](baseline.md)

ทีมรับทราบปัญหาเดิมได้โดยไม่ซ่อนปัญหาเหล่านั้นจากรายงานเต็ม `check` ตอบว่าทั้งระบบที่เลือกผ่านกฎหรือยัง ส่วน `baseline diff` ตอบว่ามีรายการเพิ่มจากไฟล์ที่ทีมเคยตรวจแล้วหรือไม่

หากใช้ [ข้อยกเว้นชั่วคราว](use-cases.md#exception) ร่วมด้วย baseline จะนับเฉพาะรายการที่ยังไม่ได้รับการยกเว้น ดังนั้น `resolved` อาจเกิดจากการเปลี่ยน policy ให้ดู `exceptions` ในรายงานก่อนอัปเดตไฟล์ ข้อยกเว้นที่หมดอายุทำให้การเทียบหยุดด้วย `SPEC008` และ exit 2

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

ดู [ผลของแต่ละคำสั่งและ exit code](getting-started.th.md#baseline) หรือ [กติกาการจับคู่ ข้อจำกัดของ path และขนาดไฟล์ในฉบับภาษาอังกฤษ](baseline.md#finding-baselines)

# ตรวจสถาปัตยกรรมใน CI/CD

[เริ่มติดตั้ง](getting-started.th.md#install) · [CLI](cli-reference.th.md) · [Baseline](baseline.th.md) · [English](ci-cd.md)

ตัวอย่างสำหรับ repo แอปที่ทีมเชื่อถือได้ ใช้ Linux, Bash และ .NET SDK ที่ตรงกับแอป ให้ review การเปลี่ยน policy และ tool manifest พร้อมโค้ดเสมอ MSBuild รันโค้ดจากโปรเจกต์ได้ เลือก runner แยกสำหรับโค้ดที่ยังไม่ได้รับความไว้วางใจและอย่าส่ง credentials เข้า build นั้น

## เริ่มจากเทมเพลตสำเร็จรูป

[เทมเพลตของ GitHub Actions และ Azure DevOps Services](ci-cd.md#reusable-consumer-templates) ติดตั้ง CLI กับ analyzer คู่ที่ตรวจ checksum แล้ว ใช้ `gate` กับ PR และ merge queue ของ GitHub ส่วนการ build ปกติใช้ `check` หรือเทียบกับ baseline ที่กำหนด ทำตาม [ขั้นตอนตั้งค่าและวิธีแก้เมื่องานไม่ผ่าน](getting-started.th.md#ci)

## Product ตรวจโค้ดของตัวเองอย่างไร

เมื่อแก้ Product งาน `self-check` ใช้ CLI และ analyzer ที่สร้างจากโค้ดชุดนั้นตรวจ dependency ของทั้งสามโปรเจกต์และตรวจ purity เฉพาะ Core เทียบกับ baseline ที่มี 0 findings ทั้งสองชุด จากนั้นใส่ข้อผิดพลาดในสำเนาชั่วคราวเพื่อยืนยันว่าตัวตรวจยังจับปัญหาได้

สำหรับ PR และ merge queue งาน `self-gate` สร้างแพ็กเกจอีกชุดจากสาขาปลายทางเพื่อตรวจสิ่งที่เพิ่มเข้ามา เปิด artifact `product-self-check` และ `product-self-gate` เพื่อดู JSON และ SARIF ได้แม้ผลตรวจไม่ผ่าน ดู[วิธีรันซ้ำและเงื่อนไขเมื่อเริ่มใช้ครั้งแรก](product.md#product-self-hosting)

## เขียน job เอง

| ระบบ CI | ตัวอย่าง | สิ่งที่ตรวจ |
|---|---|---|
| GitHub Actions | [ไฟล์ workflow](ci-cd.md#github-actions) | Core ใน PR และเมื่อ push เข้า `main` เก็บทั้ง JSON และ SARIF |
| Azure DevOps Services | [ไฟล์ pipeline](ci-cd.md#azure-pipelines) | Core และ Solution เก็บ JSON แยกไฟล์แม้มีการบล็อก |

ตัวอย่างทั้งสองเป็น YAML สำหรับนำไปปรับใน repo แอป แยกจาก [workflow สำหรับสร้างแพ็กเกจของโครงการ](../.github/workflows/product.yml) ก่อนใช้งานให้ [ตั้งค่า feed และ token](ci-cd.md#consumer-ci) และแทนที่ `Shop.slnx` ด้วยชื่อจริง หากใช้ artifact ให้เตรียมโฟลเดอร์แพ็กเกจที่แตกไฟล์แล้วและตั้ง NuGet source ให้ runner ก่อนขั้น restore

จัดลำดับผลเมื่อมีหลาย policy โดยให้การตรวจที่ไม่สมบูรณ์มาก่อน block และ review เช่น Core ได้ 3 แต่ Solution ได้ 1 ให้หยุดด้วย 1 หาก restore ล้มเหลวจะยังไม่มีรายงานจาก CLI ดู [การติดตั้ง SDK](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/use-dotnet-v2) และ [การเก็บ Pipeline Artifact](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/publish-pipeline-artifact-v1)

## กำหนดเกณฑ์ของทีม

```mermaid
flowchart TD
    Start["Restore tool และ dependencies"] --> C["ตรวจ Core"]
    Start --> S["ตรวจ Solution"]
    C --> Reports["เก็บผลและรหัสของทั้งสองรอบ"]
    S --> Reports
    Reports -->|มี exit 2| Stop["ตรวจ policy และสภาพแวดล้อม"]
    Reports -->|ตรวจครบ| Choice{"ผลที่ต้องจัดการก่อน"}
    Choice -->|1| Fix["แก้โค้ดที่ผิดกฎ"]
    Choice -->|3| Review["ให้คนตรวจ"]
    Choice -->|0 ทั้งสองรอบ| Next["รันเทสต์ขั้นต่อไป"]
```

- ระบบใหม่ใช้ `check` เป็นเกณฑ์ผ่าน ตัวอย่างด้านบนถือทุก nonzero เป็นขั้นตอนที่ไม่ผ่าน แม้จะเป็น `review`
- หากทีมทยอยแก้ระบบเดิม ให้เก็บรายงานเต็มและใช้ [baseline diff](baseline.th.md) เป็นขั้นแยกเมื่อทีมต้องการติดตามปัญหาที่เพิ่มจาก snapshot อย่าใช้ `baseline update --accept-new` อัตโนมัติใน CI
- ผลจาก baseline ขึ้นกับไฟล์ที่อยู่ใน checkout ต้องรีวิวการเปลี่ยน policy และ snapshot ด้วย หากต้องการตรวจสิ่งที่ PR เพิ่มโดยตรง ให้ใช้ [gate](#pull-request-gate)

## Pull request gate

สมมติว่า PR แยกจาก `main` ที่ A ต่อมามีคนเพิ่มงานที่ B บน `main` และผู้เขียน PR ส่ง commit C ให้ระบุ B เป็น `--base` และ C เป็น `--head` เครื่องมือจะหา A แล้วเทียบ A กับ C เพื่อแยกผลของ PR ออกจากงานที่เข้า `main` ภายหลัง

```mermaid
flowchart TD
    A["A · จุดแยกสาขา"] --> B["B · ปลาย main"]
    A --> C["C · ปลาย PR"]
    B -->|base| Find["หา merge base"]
    C -->|head| Find
    Find --> Old["สแกน A ด้วย policy ของ A"]
    C --> New["สแกน C ด้วย policy ของ C"]
    Old --> Diff["เทียบรายการและ policy"]
    New --> Diff
    Diff --> Result["ผลของ PR และ exit code"]
```

| ต้องการตรวจอะไร | คำสั่ง | ข้อมูลที่ใช้ |
|---|---|---|
| ทุกปัญหาในโค้ดขณะนี้ | `check` | ไฟล์บนเครื่อง รวมการแก้ที่ยังไม่ commit |
| สิ่งที่เพิ่มจากรายการเดิมที่ทีมบันทึก | `baseline diff` | ไฟล์บนเครื่องกับ snapshot ที่เลือก |
| สิ่งที่เพิ่มใน PR | `gate` | สแกนสอง commit ใหม่โดยไม่อ่านจำนวนที่ยอมรับไว้ใน baseline |

ดู [คำสั่งและความหมายของผลตรวจ PR](getting-started.th.md#gate) หรือ [ข้อจำกัดของ Git การจับคู่รายการที่ย้าย และรูปแบบ JSON ในฉบับภาษาอังกฤษ](ci-cd.md#pull-request-gate)

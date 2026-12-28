# สถาปัตยกรรมภายใน CH-Architecture

[ภาพรวม](../README.md) · [รูปแบบ policy](policy-reference.th.md) · [Build และทดสอบ](product.md)

แผนภาพนี้แสดงส่วนประกอบของเครื่องมือเอง ส่วน [ตัวอย่างร้านค้า](use-cases.md) แสดงโค้ดของแอปที่ถูกตรวจ

## ขอบเขตของแต่ละส่วน

```mermaid
flowchart TD
    Input["คำสั่ง CLI และไฟล์ YAML"] --> Shell["CH.Architecture CLI"]
    Shell -->|fcis-core| Build["Release build"]
    Analyzer["CH.Architecture.Purity"] -->|Roslyn analyzer| Build
    Shell -->|solution| Eval["MSBuild evaluation"]
    Build -->|diagnostics และ references| Evidence["CLI ตรวจหลักฐาน"]
    Eval -->|references ของทุกโปรเจกต์| Evidence
    Evidence -->|ข้อมูลและกฎ| Engine["CH.Architecture.Core"]
    Engine -->|ผลตัดสิน| Output["CLI สร้างรายงานและ exit code"]
```

| ส่วน | หน้าที่ | เมื่อเปลี่ยนกฎให้เริ่มดูที่ |
|---|---|---|
| [CLI](../src/product/Cli/Program.cs) | รับ option อ่านไฟล์ ประสานงานกับ compiler และเขียนผล | [ตัวอ่าน YAML](../src/product/Cli/Document.cs) และ [การเลือกโปรเจกต์](../src/product/Cli/Configuration.cs) |
| [Purity](../src/product/Purity/CH.Architecture.Purity.csproj) | แพ็ก [Roslyn analyzer](../src/CH.Purity/CoreAnalyzer.cs) กับ [MSBuild targets](../src/product/Purity/CH.Architecture.Purity.targets) ที่แอปใช้ | [ขอบเขตการตรวจ](../src/README.md) |
| [Core](../src/product/Core/) | ตัดสินจากข้อมูลที่ส่งให้ โดยไม่ต้องอ่านไฟล์หรือเริ่ม process | [ความรุนแรง](../src/product/Core/Purity.cs) · [วงจร](../src/product/Core/Graph.cs) · [เปรียบเทียบจำนวน](../src/product/Core/Baseline.cs) |

การแยกนี้ทำให้ทดสอบกฎจากรายการข้อมูลได้โดยไม่ต้อง build แอปทุกครั้ง ส่วนการยืนยันว่าผู้ใช้ได้รับ analyzer และผลตรวจจริงยังต้อง [ทดสอบผ่านแพ็กเกจที่ติดตั้งแล้ว](product.md#build-and-test)

## สองเส้นทางที่ให้หลักฐานต่างกัน

### Core

1. [Adapter](../src/product/Cli/Adapter.cs) ส่งงานให้ process ลูกและตรวจว่าใช้ policy ฉบับเดียวกัน
2. [Compiler](../src/product/Cli/Compiler.cs) ตรวจ reference ของ analyzer แล้วเรียก Release build แบบไม่ใช้ผล incremental เก็บข้อมูลไฟล์ที่ compile, analyzer และรายงาน compiler ในตำแหน่งชั่วคราวของรอบนั้น
3. CLI ตรวจหลักฐานของ `FC012` และ `FC012U` แยก generator ออกจากโค้ดแอป และใช้ policy จัดประเภทการแก้ entity หากเปิด `dependencies` จะเทียบ direct references ใน build เดียวกันด้วย
4. [Policy engine](../src/product/Core/Decision.cs) เลือกผลที่ต้องจัดการก่อน หาก analyzer หายหรือหลักฐานไม่ครบ CLI ส่ง `check-failed` แม้ตัว build จะผ่าน

### Solution

[SolutionPolicy](../src/product/Cli/SolutionPolicy.cs) อ่านสมาชิกจาก `.sln` หรือ `.slnx` แล้วตรวจว่าทุกโปรเจกต์มีกฎ [SolutionCheck](../src/product/Cli/SolutionCheck.cs) เรียก MSBuild เพื่อประเมิน `ProjectReference` ของแต่ละโปรเจกต์ใน Release โดยไม่เรียก build target จึงยังตรวจวงจรได้แม้การ build ทั้ง solution จะล้มเหลวเพราะวงจรนั้น

เมื่อข้อมูลครบ ตัวตรวจเปรียบเทียบแต่ละเส้นกับ allowlist แล้วหากลุ่มโปรเจกต์ที่อ้างถึงกันวนกลับได้ หากประเมินโปรเจกต์ใดไม่สำเร็จ ผลรวมเป็น `check-failed` และ `covered` ว่าง ดู [ตัวอย่างวงจร](use-cases.md#solution)

## การตัดสินและการเก็บผล

[Report](../src/product/Cli/Report.cs) จัดรูปแบบผลของ `validate`, `check` และ `gate` เป็น text, JSON, SARIF หรือ [HTML ออฟไลน์](../src/product/Cli/Html/HtmlReport.cs) รายงาน HTML ฝัง JSON ของรอบเดียวกันให้ดาวน์โหลดได้

[Baseline](../src/product/Cli/Baseline.cs) สแกนใหม่เพื่อเก็บตัวระบุและจำนวนที่เปรียบเทียบได้แม้ตำแหน่งบรรทัดเปลี่ยนไป ผลการสแกนเต็มกับผลเปรียบเทียบจึงอาจต่างกัน [ดูตัวอย่าง](baseline.th.md)

[Gate](../src/product/Cli/Gate.cs) ใช้ [GitSnapshot](../src/product/Cli/GitSnapshot.cs) อ่านไฟล์จาก merge base และ head ลงในโฟลเดอร์ชั่วคราวคนละชุด แล้วสแกนทั้งสองด้วย CLI ตัวเดียวกัน ผลตัดสินของ [PR](ci-cd.th.md#pull-request-gate) ขึ้นกับปัญหาที่เพิ่มและการเปลี่ยน policy

[Exceptions](../src/product/Cli/Exceptions.cs) ตรวจเหตุผลและวันหมดอายุของข้อยกเว้น เมื่อสแกนพบรายการที่ตรงกัน เครื่องมือเก็บหลักฐานเดิมใน `exceptions` และใช้ปัญหาที่เหลือตัดสินผลและนับ baseline ดู [ตัวอย่าง AR004](use-cases.md#exception) สำหรับผลของการเปลี่ยน policy ระหว่างย้ายระบบ

<a id="self-hosting"></a>
## Product ตรวจตัวเองอย่างไร

ถ้า PR แก้ทั้งตัวตรวจและโค้ดที่ถูกตรวจ ทีมต้องรู้ว่าเครื่องมือเดิมยังเห็นอะไรอยู่ [Product workflow](../.github/workflows/product.yml) จึงใช้เครื่องมือสองชุดใน PR และ merge queue

```mermaid
flowchart TD
    Candidate["โค้ดที่เสนอรวม"] --> Pack["สร้างแพ็กเกจชุดใหม่"]
    Pack --> Check["self-check"]
    Check --> Scope["ตรวจ Core และกราฟโปรเจกต์"]
    Check --> Probe["ใส่ข้อผิดพลาดในสำเนาชั่วคราว"]
    Base["commit ฝั่งปลายทาง"] --> Trusted["สร้างเครื่องมือจากปลายทาง"]
    Trusted --> Gate["self-gate"]
    Snap["merge base และ head"] --> Gate
    Gate --> Diff["หาปัญหาเพิ่มและกฎที่เปลี่ยน"]
    Scope --> Results["product-self-check"]
    Probe --> Results
    Diff --> Review["product-self-gate"]
```

| คำถามของผู้รีวิว | ตรวจจากอะไร |
|---|---|
| แพ็กเกจใหม่ตรวจโค้ดของเราได้จริงไหม | `self-check` ใช้ [Core policy](../tests/product/ci/core.yaml) แบบ Strict กับ Product Core และ [Solution policy](../tests/product/ci/solution.yaml) ที่อนุญาตเฉพาะ CLI → Core ในสามโปรเจกต์ ทั้งสอง baseline ต้องไม่มีปัญหาค้าง |
| ตัวตรวจยังจับโค้ดผิดได้ไหม | ในสำเนาชั่วคราว [สคริปต์ตรวจตัวเอง](../eng/self_check.py) เพิ่มการอ่านนาฬิกา การเรียกที่วิเคราะห์ไม่ได้ และ reference ที่ทำให้เกิดวงจร ต้องพบ `FC012`, `FC012U`, `AR004` และ `AR002` ครบ |
| เครื่องมือจากปลายทางยอมรับ PR นี้ไหม | `self-gate` เทียบสอง commit โดยใช้เครื่องมือและสคริปต์จากปลายทาง ปัญหาเพิ่มหรือหลักฐานไม่ครบทำให้ job ล้มเหลว หากพบแค่การเปลี่ยน policy หรือ baseline ให้ดูคำเตือน **Review needed** |

กฎ purity ชุดนี้ตรวจเฉพาะ Product Core ส่วน CLI และ analyzer อยู่ในการตรวจกราฟโปรเจกต์ เปิด artifact ของแต่ละ job แล้วดู `comparison.json` เพื่อยืนยัน commit ที่ตรวจ อ่าน [วิธีรันซ้ำและรายงานที่เก็บไว้](product.md#product-self-hosting) หากต้องการตั้ง CI สำหรับแอป ให้ใช้ [เทมเพลตสำหรับผู้ใช้](ci-cd.th.md#templates)

## ชุดทดสอบที่เกี่ยวข้อง

| เปลี่ยนอะไร | การทดสอบที่เกี่ยวข้อง |
|---|---|
| การติดตั้ง การอ่าน policy และรหัสผล | [consumer.py](../tests/product/consumer.py) และ [editor checks](../tests/product/policy/verify.mjs) |
| ทิศทาง reference และวงจร | [solution.py](../tests/product/solution.py) |
| การจับคู่ปัญหาเดิมกับปัญหาใหม่ | [baseline.py](../tests/product/baseline.py) |
| การตรวจแพ็กเกจของตัวเอง | [test_self_check.py](../tests/product/test_self_check.py) |
| ข้อยกเว้นและวันหมดอายุ | [policy_exceptions.py](../tests/product/policy_exceptions.py) |
| รายงาน HTML | [html_report.py](../tests/product/html_report.py) และ [report_browser.py](../tests/product/report_browser.py) |
| การเปรียบเทียบ commit และการเปลี่ยน policy | [gate.py](../tests/product/gate.py) |

ตัวทดลองใน [research](../research/README.md) มี implementation และชุดข้อมูลของตัวเอง การเพิ่มกฎใน POC จะไม่เพิ่มคำสั่งในแพ็กเกจโดยอัตโนมัติ

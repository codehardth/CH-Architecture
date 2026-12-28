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

[Report](../src/product/Cli/Report.cs) แปลงผลเดียวกันเป็น text, JSON หรือ SARIF ส่วน [Baseline](../src/product/Cli/Baseline.cs) สแกนใหม่เพื่อเก็บตัวระบุและจำนวนที่เปรียบเทียบได้ แม้ตำแหน่งบรรทัดเปลี่ยนไป ผลการสแกนเต็มกับผลเปรียบเทียบจึงอาจต่างกัน [ดูตัวอย่าง](baseline.th.md)

[Gate](../src/product/Cli/Gate.cs) ใช้ [GitSnapshot](../src/product/Cli/GitSnapshot.cs) อ่านไฟล์จาก merge base และ head ลงในโฟลเดอร์ชั่วคราวคนละชุด แล้วสแกนทั้งสองด้วย CLI ตัวเดียวกัน ผลตัดสินของ [PR](ci-cd.th.md#pull-request-gate) ขึ้นกับปัญหาที่เพิ่มและการเปลี่ยน policy

| เปลี่ยนอะไร | การทดสอบที่เกี่ยวข้อง |
|---|---|
| การติดตั้ง การอ่าน policy และรหัสผล | [consumer.py](../tests/product/consumer.py) และ [editor checks](../tests/product/policy/verify.mjs) |
| ทิศทาง reference และวงจร | [solution.py](../tests/product/solution.py) |
| การจับคู่ปัญหาเดิมกับปัญหาใหม่ | [baseline.py](../tests/product/baseline.py) |
| การเปรียบเทียบ commit และการเปลี่ยน policy | [gate.py](../tests/product/gate.py) |

ตัวทดลองใน [research](../research/README.md) มี implementation และชุดข้อมูลของตัวเอง การเพิ่มกฎใน POC จะไม่เพิ่มคำสั่งในแพ็กเกจโดยอัตโนมัติ

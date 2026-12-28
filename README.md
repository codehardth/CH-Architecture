# CH-Architecture

**CH-Architecture** ช่วยทีมกำหนดกฎสถาปัตยกรรมซอฟต์แวร์เป็นไฟล์ YAML ใน Git แล้วตรวจโค้ด C# ด้วยกฎเดียวกันทั้งบนเครื่องนักพัฒนาและใน CI/CD แนวทางนี้เรียกว่า **Architecture as Code**

ตัวอย่างเช่น ทีมกำหนดให้ Core ตัดสินกฎธุรกิจจากข้อมูลที่รับมา และห้ามอ้างถึงโปรเจกต์ฐานข้อมูล เมื่อมีคนเพิ่ม `DateTime.UtcNow` ใน Core หรือเพิ่ม `ProjectReference` ผิดทิศทาง เครื่องมือจะรายงานจุดที่ควรแก้ ทีมที่มีปัญหาเดิมสะสมไว้สามารถใช้ Baseline ติดตามรายการใหม่ระหว่างทยอยปรับโค้ดได้

[เริ่มใช้ในโปรเจกต์ C#](docs/getting-started.th.md) · [ลองกับตัวอย่าง](docs/use-cases.md) · [คำสั่ง CLI](docs/cli-reference.th.md) · [Roadmap](ROADMAP.md) · [Changelog](CHANGELOG.md)

<a id="capabilities"></a>
## เลือกสิ่งที่ต้องการตรวจ

| ปัญหา | วิธีใช้ | ผลที่ได้ |
|---|---|---|
| เทสต์ผ่านบางวัน เพราะกฎธุรกิจอ่านนาฬิกาเอง | [ตรวจ Core หนึ่งโปรเจกต์](docs/getting-started.th.md#demo) | `FC012` ชี้จุดอ่านเวลา ส่วน callback ที่วิเคราะห์ไม่ได้จะได้ `FC012U` |
| Core อ้างถึงโปรเจกต์ที่ไม่ได้รับอนุญาต | [เพิ่ม dependencies.allowProjects](docs/getting-started.th.md#dependencies) | `AR004` ระบุ reference ที่ผิดกฎ แม้ยังไม่มีโค้ดเรียกใช้ |
| ต้องการให้ทุกโปรเจกต์มีทิศทางการอ้างอิงที่ชัดเจน | [ตรวจ Solution](docs/use-cases.md#solution) | `AR004` ระบุเส้นที่ผิดกฎ และ `AR002` แสดงเส้นทางที่วนกลับมา |
| ระบบเดิมมีปัญหาหลายร้อยจุด | [ทยอยแก้ด้วย Baseline](docs/use-cases.md#legacy) | เห็นจำนวนปัญหาเดิม ปัญหาเพิ่ม และปัญหาที่แก้แล้ว |
| ต้องคง reference ผิดชั้นไว้ระหว่างย้ายระบบ | [กำหนดข้อยกเว้นชั่วคราว](docs/use-cases.md#exception) | จำกัดเฉพาะคู่โปรเจกต์ ระบุเหตุผลและวันหมดอายุ |
| อยากบล็อกเฉพาะปัญหาที่ PR เพิ่ม | [เทียบสอง commit ด้วย gate](docs/ci-cd.th.md#pull-request-gate) | เห็นปัญหาใหม่และการเปลี่ยน policy โดยไม่ต้องสร้าง baseline |
| อยากตรวจ YAML ก่อนรอ build | [ตั้งค่า IntelliSense และ validate](docs/getting-started.th.md#editor) | ตรวจรูปแบบไฟล์และ path ได้โดยไม่ต้อง build |

```mermaid
flowchart TD
    Policy["architecture.yaml"] --> Profile{"เลือก profile"}
    Profile -->|fcis-core| Core["Release build ของ Core"]
    Profile -->|solution| Graph["อ่าน ProjectReference ด้วย MSBuild"]
    Core --> Purity["ตรวจ purity และกฎ reference ที่เปิดไว้"]
    Graph --> Edges["ตรวจทิศทางและวงจร"]
    Purity --> Report["ผลตรวจและ exit code"]
    Edges --> Report
```

**ใช้ทั้งสองแบบได้ใน repo เดียว** เก็บ `architecture.yaml` สำหรับ Core และ `solution.yaml` สำหรับ Solution แล้วรันแยกกัน การตรวจ Solution อ่านเฉพาะ reference โดยตรงของโปรเจกต์ C# ใน `.sln` หรือ `.slnx` โดยไม่คอมไพล์โค้ด การตรวจว่า Core เรียก API อะไรบ้างต้องใช้ `fcis-core`

## เริ่มใช้งาน

ใช้ .NET SDK 10 หรือ 11 กับโปรเจกต์ C# แบบ target เดียวที่เชื่อถือได้ [ติดตั้งแพ็กเกจ Preview](docs/getting-started.th.md#install) จาก artifact **CH-Architecture-product** ของ [workflow บน main](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml) แล้วรันจาก root ของแอป เปลี่ยน path ให้ตรงกับไฟล์จริง

```bash
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
ch-arch validate
ch-arch check
```

`init` สร้าง policy และเพิ่มหรือใช้ analyzer ที่เข้ากันได้ ตรวจ diff ก่อน commit ส่วน `validate` ตรวจการตั้งค่า ถ้าอยากเห็นตัวตรวจจับปัญหาจริง ลอง [เพิ่มการอ่านนาฬิกาแล้วแก้ให้ผ่าน](docs/getting-started.th.md#demo)

| Exit ของ `check` | ความหมาย | ทำอะไรต่อ |
|---:|---|---|
| 0 · pass | ผ่านกฎในขอบเขตที่เลือก | รันเทสต์พฤติกรรมธุรกิจ |
| 1 · block | พบการละเมิดกฎ | ดูรหัสและแก้โค้ดหรือ reference |
| 2 · check-failed | ได้ข้อมูลไม่ครบ | ตรวจ policy, restore, build และ analyzer |
| 3 · review | ต้องให้คนตรวจเพิ่ม | ตามดู callback, entity หรือ generator ที่รายงาน |

### เปิดรายงานและนำกฎเข้า CI

```bash
ch-arch check --format html > architecture.html
```

เปิด `architecture.html` แบบออฟไลน์เพื่อค้นหารหัส กรองปัญหา และดาวน์โหลด JSON จากการตรวจรอบเดียวกัน คำสั่งยังคืน exit code เดิมแม้เขียนไฟล์สำเร็จ [HTML](docs/cli-reference.th.md#html-reports) ใช้ได้กับ `validate`, `check` และ `gate` ส่วน [baseline](docs/baseline.th.md) ใช้ text หรือ JSON

ใช้ [เทมเพลต GitHub Actions หรือ Azure Pipelines](docs/ci-cd.th.md#templates) เพื่อให้ CI ตรวจด้วย policy เดียวกับบนเครื่อง เริ่มด้วย `mode: check` ใน PR ที่เพิ่ม policy ครั้งแรก แล้วเปลี่ยนเป็น `auto` หลัง merge เพื่อบล็อกปัญหาใหม่ใน PR ถัดไป

โครงการนี้ [ใช้แพ็กเกจของตัวเองตรวจ Product](docs/architecture.md#self-hosting) ทั้งการตรวจ Core และกราฟโปรเจกต์ พร้อมตรวจ PR ซ้ำด้วยเครื่องมือที่สร้างจากสาขาปลายทาง

## สถานะและเอกสาร

| สำหรับ | เอกสาร |
|---|---|
| ทีมแอปพลิเคชัน | [เริ่มใช้งาน](docs/getting-started.th.md) · [ตัวอย่างการใช้งาน](docs/use-cases.md) · [Policy v1](docs/policy-reference.th.md) · [CLI](docs/cli-reference.th.md) |
| ทีมรีวิวและดูแลระบบ | [รหัสผลตรวจ](docs/diagnostics.th.md) · [Baseline](docs/baseline.th.md) · [GitHub Actions และ Azure Pipelines](docs/ci-cd.th.md) |
| ผู้พัฒนาเครื่องมือ | [สถาปัตยกรรมภายใน](docs/architecture.md) · [Analyzer](src/README.md) · [Build, test และ release](docs/product.md) |
| ทีมวิจัย | [สารบัญและหลักฐานการทดลอง](research/README.md) · [แผน R&D](ROADMAP.md#research) |

<a id="roadmap"></a>
<a id="product-development"></a>

**Product Preview** ดู [สิ่งที่ใช้ได้ใน main](CHANGELOG.md) และ [เป้าหมายแต่ละรุ่น](ROADMAP.md#release-targets) เมื่อติดตั้งจาก CI ให้ยึดเวอร์ชันใน `manifest.json` และใช้ CLI กับ analyzer จากชุดเดียวกัน

<a id="rd"></a>
<a id="research"></a>
<a id="research-sequence"></a>
<a id="research-status"></a>
<a id="framework-implementation"></a>
<a id="five-minute-installation-goal"></a>
<a id="ai-coding-and-architecture-governance"></a>
<a id="database-track"></a>
<a id="messaging-track"></a>
<a id="identity-and-access-management-track"></a>
<a id="architecture-discovery-track"></a>
<a id="sonarqube-community-build-track"></a>
<a id="experiments"></a>
<a id="try-the-gate"></a>

**งานวิจัย** เช่น [การใช้ type ข้ามเลเยอร์](docs/use-cases.md#try-the-gate), [REST และ gRPC](research/README.md#fcis), [การค้นหา endpoint และการตรวจสิทธิ์](research/README.md#discovery-iam) และ [สิทธิ์บน RabbitMQ](research/messaging/poc-mq09/README.md) มีชุดทดลองแยกจาก `ch-arch check` ดู [แผน R&D](ROADMAP.md#research)

[MIT License](LICENSE)

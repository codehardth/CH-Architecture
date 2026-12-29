# CH-Architecture

**[Internal Preview 2](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235)** · `0.1.0-preview.2` · [English quick start](docs/getting-started.md) · [ตารางความสามารถและงานวิจัย](docs/capability-matrix.md)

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
| ต้องเริ่มใช้กับโปรเจกต์เดิม | [สำรวจด้วย adopt](docs/adoption.th.md) | ตรวจครั้งแรก รีวิว Entity และดูหนี้เดิมก่อนอนุมัติ baseline |
| คลาสไหนเป็น Entity หรือ Aggregate Root ได้บ้าง | [ค้นหาด้วย discover](docs/discovery.th.md) | เห็นหลักฐานจาก marker, repository และเจ้าของ collection พร้อมสิ่งที่ยังต้องตัดสินใจ |
| ถ้าอนุมัติ Entity แล้วจะเหลืออะไรที่บล็อก | [ดูผลล่วงหน้าด้วย adopt --entity](docs/examples.md) | เปรียบเทียบสอง policy จากการสแกนครั้งเดียว แยกการเขียนค่าออกจากการอ่านเวลา |
| ระบบเดิมมีปัญหาหลายร้อยจุด | [สร้าง Baseline](docs/baseline.th.md) | เห็นจำนวนปัญหาเดิม ปัญหาเพิ่ม และปัญหาที่แก้แล้ว |
| อยากบล็อกเฉพาะปัญหาที่ PR เพิ่ม | [เทียบสอง commit ด้วย gate](docs/ci-cd.th.md#pull-request-gate) | เห็นปัญหาใหม่และการเปลี่ยน policy โดยไม่ต้องสร้าง baseline |
| ต้องเทียบ Analyzer หลายรุ่น | [ดูความแม่นยำของ Analyzer](docs/dashboard.th.md#accuracy) | เทียบคำตอบกับเคสที่ตรวจแล้ว ดูจุดที่พลาด เวลา และหน่วยความจำแยกตาม policy |
| ต้องติดตามผลหลาย repo ของทีม | [สร้าง Team Dashboard](docs/dashboard.th.md) | ดูสถานะราย repo ค้นหา rule และแยกปัญหาทั้งหมดจากรายการที่ PR เพิ่ม |
| อยากดูผลตรวจใน VS Code และเปิดบรรทัดที่ผิด | [ติดตั้งส่วนขยาย CH.Architecture](docs/getting-started.th.md#vscode) | ดู rule ใน Problems และตรวจ policy ตอนบันทึกได้ |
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

## ใช้กับ AI Coding Agent

สำหรับงานที่ยังไม่ commit ให้สร้างและทบทวน baseline ก่อน แล้วใช้ `ch-arch baseline diff --format llm --include-warnings` ระหว่างแก้โค้ด และใช้ `gate --guardrails` ตรวจ commit ใน CI ดู [คู่มือ Agent ภาษาไทย](docs/agents.th.md) และ [hook พร้อมตัวอย่างการจำกัดรอบแก้ไข](docs/agents.md)

## เริ่มใช้งาน

ใช้ .NET SDK 10 หรือ 11 กับโปรเจกต์ C# แบบ target เดียวที่เชื่อถือได้ [ติดตั้ง CLI และ analyzer รุ่นเดียวกัน](docs/getting-started.th.md#install) จาก GitHub Packages หรือ artifact ของรุ่นที่เลือก แล้วรันจาก root ของแอป

**โปรเจกต์เดิม** เริ่มจากรายงานออฟไลน์ได้ทันทีโดยแทนพาธด้วยโปรเจกต์ที่เก็บกฎธุรกิจ

```bash
ch-arch adopt --project src/Shop.Domain/Shop.Domain.csproj --format html > adoption.html
```

เปิดรายงานแม้ได้ exit 1 หรือ 3 เพราะคำสั่งรายงานตามผลสแกนจริง ขั้นนี้ไม่แก้ policy, baseline หรือไฟล์โปรเจกต์ แต่ MSBuild อาจสร้างไฟล์ระหว่าง build ดู [วิธีทบทวน Entity และสร้าง baseline](docs/adoption.th.md)

**ตั้งค่ากฎสำหรับ Core** เมื่อพร้อมเพิ่ม analyzer และยังไม่มี policy ให้เปลี่ยนพาธให้ตรงกับแอป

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

`check` ส่งออก text, JSON, SARIF, HTML และข้อความสำหรับ Agent ด้วย `--format llm` ดู [วิธีอ่านผล](docs/diagnostics.th.md) และ [ใช้ผลตรวจใน CI](docs/ci-cd.th.md) คำสั่ง `baseline diff` มี [เกณฑ์คืน exit แยกจาก check](docs/baseline.th.md)

## สถานะและเอกสาร

| สำหรับ | เอกสาร |
|---|---|
| ทีมแอปพลิเคชัน | [เริ่มใช้งาน](docs/getting-started.th.md) · [ตัวอย่างการใช้งาน](docs/use-cases.md) · [Policy v1](docs/policy-reference.th.md) · [CLI](docs/cli-reference.th.md) |
| ทีมรีวิวและดูแลระบบ | [รหัสผลตรวจ](docs/diagnostics.th.md) · [Baseline](docs/baseline.th.md) · [GitHub Actions และ Azure Pipelines](docs/ci-cd.th.md) |
| ผู้พัฒนาเครื่องมือ | [สถาปัตยกรรมภายใน](docs/architecture.md) · [Analyzer](src/README.md) · [Build, test และ release](docs/product.md) |
| ทีมวิจัย | [สารบัญและหลักฐานการทดลอง](research/README.md) · [แผน R&D](ROADMAP.md#research) |

<a id="roadmap"></a>
<a id="product-development"></a>

**Preview 2** เพิ่มหลักฐาน DDD และการเปรียบเทียบผลก่อนอนุมัติ Pragmatic ดู [สิ่งที่เปลี่ยนจาก Preview 1](CHANGELOG.md) และ [สถานะการทดลองใช้](ROADMAP.md#dev-18-pilot) แพ็กเกจจาก CI มีเวอร์ชันอยู่ใน `manifest.json` ใช้ CLI และ analyzer จากชุดเดียวกัน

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

**งานวิจัย** เช่น [การใช้ type ข้ามเลเยอร์](docs/use-cases.md#try-the-gate), [REST และ gRPC](research/README.md#fcis) และ [Wolverine กับ RabbitMQ](research/README.md#messaging) มีชุดทดลองเฉพาะ ผลเหล่านี้ยังอยู่นอกขอบเขตของ `ch-arch check` ดูแผนแต่ละสายใน [Roadmap](ROADMAP.md#research) เช่น [Framework](ROADMAP.md#framework-implementation) · [AI](ROADMAP.md#ai-coding-and-architecture-governance) · [Database](ROADMAP.md#database-track) · [Messaging](ROADMAP.md#messaging-track) · [IAM](ROADMAP.md#identity-and-access-management-track) · [Discovery](ROADMAP.md#architecture-discovery-track) · [SonarQube](ROADMAP.md#sonarqube-community-build-track)

[MIT License](LICENSE)

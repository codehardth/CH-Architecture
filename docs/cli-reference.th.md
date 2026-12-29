# ch-arch · CLI reference

[ติดตั้ง](getting-started.th.md#install) · [Policy](policy-reference.th.md) · [ผลตรวจ](diagnostics.th.md) · [CI/CD](ci-cd.th.md) · [English](cli-reference.md)

รันจาก root ของ repo แอปที่เชื่อถือได้ ตัวอย่างใช้ global tool หากทีม commit tool manifest ไว้ ให้รัน `dotnet tool restore` แล้วเรียก `dotnet tool run ch-arch` แทน `ch-arch`

## รูปแบบคำสั่ง

วงเล็บเหลี่ยมคือส่วนที่เลือกใส่ได้ เครื่องหมาย `|` แยกตัวเลือก ดู [ตัวรับคำสั่งของรุ่นนี้](../src/product/Cli/Program.cs) หรือรัน `ch-arch --help` จากเครื่องที่ติดตั้ง

[คู่มือ Agent](agents.th.md) · ใช้ `--max-items 1..100` (ค่าเริ่มต้น 15) และ `--include-warnings` กับ `--format llm` เท่านั้น เพิ่ม `--protect` แยกตามไฟล์เมื่อใช้ `gate --guardrails`

```text
ch-arch --help
ch-arch --version
ch-arch init --template fcis [--project path/to/Core.csproj]
ch-arch init --template solution --solution path/to/App.slnx [--policy path/to/solution.yaml]
ch-arch schema
ch-arch validate [--policy path/to/policy.yaml] [--format text|json|sarif|html]
ch-arch check [--policy path/to/policy.yaml] [--format text|json|sarif|html|llm]
ch-arch gate --base commit-sha [--head commit-sha] [--policy path/to/policy.yaml] [--guardrails [--protect path ...]] [--format text|json|sarif|html|llm]
ch-arch adopt --project path/to/Domain.csproj [--policy path/to/policy.yaml] [--baseline path.json] [--entity Namespace.Type ... | --approve-baseline digest] [--format text|json|html]
ch-arch discover --project path/to/Domain.csproj [--policy path/to/policy.yaml] [--entity Namespace.Type ...] [--approve digest] [--format text|json|html]
ch-arch dashboard --input team.json [--format html|json]
ch-arch baseline create|update [--policy path/to/policy.yaml] [--baseline path.json] [--format text|json]
ch-arch baseline diff [--policy path/to/policy.yaml] [--baseline path.json] [--format text|json|llm]
```

| คำสั่ง | ทำอะไร | มีผลกับไฟล์ใด |
|---|---|---|
| `init --template fcis` | เลือก Core ชื่อ `Core` หรือชื่อลงท้าย `.Core` ถ้ามีตัวเดียว ถ้าไม่พบจะเลือกโปรเจกต์ C# เดียวใน repo ได้ | สร้าง `architecture.yaml` และเพิ่มหรือใช้ reference ของ analyzer ในโปรเจกต์ |
| `init --template solution` | อ่านสมาชิกใน `.sln` หรือ `.slnx` เริ่มด้วย allowlist ว่างทุกตัว | สร้างเฉพาะ YAML ระบุ `--policy` เพื่อแยกจาก Core |
| `schema` | ส่ง JSON Schema ที่มากับ CLI ออกทาง stdout | ใช้ `> architecture.schema.json` เพื่อบันทึก |
| `validate` | อ่าน policy และตรวจ path รวมถึงสมาชิก solution | ไม่เรียก MSBuild หรือ restore |
| `check` | ตรวจโค้ด Core หรือกราฟโปรเจกต์ตาม profile | อาจสร้างไฟล์ build ในโหมด Core ไม่ปรับ policy หรือ baseline |
| `gate` | เทียบปัญหาใน [merge base กับ head](ci-cd.th.md#pull-request-gate) | ใช้ไฟล์จาก Git ในโฟลเดอร์ชั่วคราว ไม่ใช้ baseline หรือการแก้ไขที่ยังไม่ได้ commit |
| [`adopt`](adoption.th.md) | สำรวจโปรเจกต์เดิม ตรวจ Entity และดู baseline | สร้าง baseline ใหม่เมื่อยืนยันเท่านั้น |
| [`discover`](#discovery) | รวบรวมหลักฐาน Entity และ Aggregate Root จากการ build | แก้ policy เมื่อยืนยัน preview ด้วย `--approve` เท่านั้น |
| [`dashboard`](dashboard.th.md) | รวมผล check และ gate หรือ[เทียบความแม่นยำของ Analyzer](dashboard.th.md#accuracy) | อ่านเฉพาะรายงานและพิมพ์ HTML หรือ JSON |
| `baseline create` | สแกนแล้วบันทึกปัญหาปัจจุบัน รวมคำเตือน | สร้างไฟล์ใหม่ ไม่ทับไฟล์เดิม |
| `baseline diff` | สแกนแล้วเทียบกับรายการที่บันทึก | ไม่เขียน snapshot |
| `baseline update` | สแกนแล้วตัดรายการที่แก้ไขออก ถ้ามีรายการเพิ่มจะปฏิเสธทั้งรอบ | เขียนเมื่ออนุญาตให้ปรับเท่านั้น |

## Options

| Option | ความหมาย |
|---|---|
| `--approve-baseline` | ใช้รหัสจาก adopt เพื่อสร้าง baseline ครั้งแรก ห้ามใช้พร้อม `--entity` |
| `--entity`, `--approve` | เลือกชื่อเต็มทีละตัวสำหรับ preview แล้วใช้รหัสที่ได้เพื่อยืนยัน |
| `--project` | จำเป็นสำหรับ `discover` และ `adopt` ใช้กับ `init --template fcis` เพื่อเลือกโปรเจกต์ให้ชัดเจน โดยเฉพาะ repo ที่มี Core หลายตัว |
| `--solution` | ต้องระบุหลัง `init --template solution` |
| `--policy` | เลือก YAML หนึ่งฉบับแทน `architecture.yaml` ไม่มีการ merge ใช้กับ solution init, discover, adopt, validate, check, gate และ baseline |
| `--format` | ค่าเริ่มต้น `text` ใช้ `json` กับสคริปต์ หรือ `sarif` กับเครื่องมือรีวิว ใช้ `html` เปิดรายงานออฟไลน์ เฉพาะ validate, check และ gate รองรับ SARIF ส่วน discover และ adopt รองรับ HTML ด้วย ส่วน dashboard ใช้ HTML เป็นค่าเริ่มต้นและรองรับ JSON ใช้ `llm` กับ check, baseline diff หรือ gate ได้ |
| `--input` | ต้องระบุสำหรับ dashboard เป็นไฟล์ JSON ที่[ระบุ repo และรายงาน](dashboard.th.md) |
| `--base` | ต้องระบุ SHA เต็มของ commit ฝั่งปลายทางสำหรับ gate เครื่องมือจะหา merge base ให้ |
| `--head` | SHA เต็มของ commit ที่ต้องการตรวจสำหรับ gate ค่าเริ่มต้นคือ HEAD |
| `--baseline` | ค่าเริ่มต้น `architecture.baseline.json` ใช้ไฟล์ `.json` คนละไฟล์สำหรับคนละขอบเขต |
| `--accept-new` | ใช้เฉพาะ `baseline update` หลังทบทวนรายการใหม่แล้ว จะบันทึกทุกปัญหาที่พบปัจจุบัน |

ใช้ path จาก root ของ repo คั่นด้วย `/` หลีกเลี่ยง symlink, path แบบ absolute และส่วน `./` หรือ `../` สร้างโฟลเดอร์ปลายทางของ policy หรือ baseline ก่อนเริ่ม

## Exit codes

| คำสั่ง | 0 | 1 | 2 | 3 |
|---|---|---|---|---|
| `adopt` | ผ่าน | บล็อก | ตรวจไม่สำเร็จหรือปฏิเสธการบันทึก | รอรีวิว |
| `discover` | สร้างรายงานสำเร็จ | — | ตรวจไม่สำเร็จหรือปฏิเสธการแก้ไข | — |
| `validate` | ไฟล์ถูกต้อง | — | ตรวจไม่ได้หรือไฟล์ผิด | — |
| `check`, Team Dashboard | pass | block | check-failed | review |
| รายงานความแม่นยำแบบเดี่ยว | สร้างรายงานสำเร็จ | — | ข้อมูลไม่ถูกต้อง | — |
| `gate` | ไม่มีปัญหาเพิ่ม ไม่เปลี่ยน policy และไม่มีคำเตือนจาก guardrails | มีปัญหาใหม่ที่บล็อก | เทียบไม่ได้ | มีคำเตือนใหม่ เปลี่ยน policy หรือมีคำเตือนจาก guardrails โดยไม่มีผลบล็อก |
| `baseline create` | สร้างสำเร็จ | — | สร้างไม่ได้ | — |
| `baseline diff` | ไม่มีรายการเพิ่ม | มีรายการเพิ่ม | เทียบไม่ได้ | — |
| `baseline update` | อัปเดตสำเร็จ | มีรายการเพิ่มที่ยังไม่ได้ยอมรับ | อัปเดตไม่ได้ | — |

`baseline diff` นับคำเตือนใหม่เป็นรายการเพิ่มด้วย จึงคืน 1 ได้แม้ `check` คืน 3 ดู [ตัวอย่างการเทียบ](baseline.th.md)

## ตัวอย่างเก็บผล

สมมติมี policy สำหรับ Core ที่ root และ policy สำหรับ Solution ที่ `solution.yaml` รันแต่ละคำสั่งเป็นขั้นแยกกันเพื่อเก็บ exit code ของแต่ละรอบ

```bash
ch-arch validate --policy solution.yaml
ch-arch check --policy solution.yaml --format json > dependencies.json
ch-arch check --format sarif > core.sarif
```

ดู `status` ก่อนอ่าน `diagnostics` และ [ตรวจว่ารายงานถูกสรุปหรือไม่](diagnostics.th.md#large-reports) สำหรับ JSON จาก baseline ที่สำเร็จ ให้ดู `scanStatus` กับ `exit` แยกกัน

## รายงาน HTML

```bash
ch-arch check --format html > architecture.html
ch-arch gate --base "$BASE_SHA" --format html > changes.html
```

ใช้ SHA เต็มของสาขาปลายทางใน `BASE_SHA` รันแต่ละคำสั่งแยกกันเพื่อรักษา exit code เดิม แม้ผลเป็น block, review หรือ check-failed ก็เปิดไฟล์ดูได้ หากรันใน CI ให้เก็บไฟล์แม้งานไม่ผ่าน

เปิดไฟล์ในเบราว์เซอร์ได้โดยไม่ต้องเชื่อมต่ออินเทอร์เน็ต ค้นหาด้วยชื่อไฟล์ ข้อความ หรือรหัสกฎ กรองความรุนแรง แล้วคลิกตำแหน่งเพื่อสร้างลิงก์ไปยังรายการนั้นภายในรายงาน ลิงก์อ้างอิงรายการในไฟล์ฉบับนี้เท่านั้น รายงาน Solution มีลิงก์ระหว่างโปรเจกต์ด้วย ปุ่ม **Download JSON** บันทึกผลจากการตรวจครั้งเดียวกันได้โดยไม่ต้อง build ใหม่ เมื่อปิด JavaScript ยังอ่านรายการทั้งหมดได้

`gate` แสดงปัญหาที่เพิ่ม การเปลี่ยน policy และคำเตือนเมื่อเปิด [guardrails](ci-cd.th.md#guardrails) ให้ดูผลของแต่ละ commit ใน Comparison ด้วย ส่วน `validate` ตรวจแค่การตั้งค่าและเส้นทาง หากรายงานถูกสรุปจะเห็นจำนวนครั้งและตำแหน่งแรกในแต่ละกลุ่ม ตรวจชื่อไฟล์และข้อความก่อนส่งรายงานออกนอกทีม

<a id="discovery"></a>
## ค้นหา Entity และ Aggregate Root

[คู่มือ Discovery](discovery.th.md) · [ตัวอย่างการเทียบสอง policy](examples.md)

รันจาก root ของ repo ที่เชื่อถือได้ เพราะคำสั่งนี้ build แบบ Release และอาจเขียนไฟล์ build ได้ เริ่มค้นหาได้โดยยังไม่ต้องติดตั้ง analyzer ในโปรเจกต์ ระบบตรวจคลาสระดับบนสุดที่เป็น concrete และไม่เป็น generic ในโปรเจกต์เดียว รวมถึงตาม marker จาก assembly ที่อ้างอิง

```sh
ch-arch discover --project Shop.Domain/Shop.Domain.csproj --format html > discovery.html
ch-arch discover --project Shop.Domain/Shop.Domain.csproj --entity Shop.Stock --format json
```

ถ้าความสัมพันธ์วนกลับมาที่เจ้าของเดิม หรือมีหลักฐานขัดกันว่าใครเป็นเจ้าของ ระบบจะให้ตรวจทั้งสองฝั่งก่อนเลือก Entity ชนิดจาก assembly อื่นจะแสดงชื่อกำกับ เช่น `Other::Shop.Line` เพื่อแยกจากคลาสชื่อเดียวกันในโปรเจกต์

Aggregate Root ที่ไม่มี marker ยังพบได้จาก Id การเปลี่ยนสถานะ และ interface ที่ใช้บันทึก ระบบนับ `Save` บน interface ทุกชื่อ ส่วน `Add`, `AddAsync` และ `SaveAsync` นับเฉพาะ interface ชื่อ `I…Repository` รวมถึงแบบ `IOrderRepository : IRepository<Order>` หรือคลาสที่ implement `IRepository<Order>` โดยตรง ช่อง `reasons` บอกว่าพบหลักฐานใดและยังขาดอะไร หากมีแค่ marker ให้ตรวจว่าใส่ไว้ด้วยเหตุผลทางเทคนิคหรือไม่ ช่อง `scope` แสดงโปรเจกต์ที่ตรวจและโปรเจกต์ที่อ้างอิงแต่ยังไม่ได้ตรวจ ให้รันแยกทีละโปรเจกต์

ระบบเสนอว่าคลาสหนึ่งเป็นเจ้าของสมาชิกใน list เมื่อ list เริ่มจากว่าง และสมาชิกทุกตัวที่เพิ่มเข้าไปเพิ่งสร้างใหม่ ทั้งแบบสร้างตรง ผ่านตัวแปร ผ่าน factory method ที่ override ไม่ได้ หรือผ่าน private method ของคลาสเดียวกัน ถ้ารับสมาชิกมาจากผู้เรียก เก็บสมาชิกไว้ที่อื่นด้วย หรือเปลี่ยน list ทั้งก้อน ผลจะเป็น `Unresolved` พร้อม `reasons` ที่บอกสาเหตุและตำแหน่งในโค้ด

หากต้องการเลือก Entity ให้มี policy แบบ `fcis-core` ตรงกับโปรเจกต์ก่อน ตรวจ `proposal.diff` กับเนื้อหาเต็มใน `proposal.after` แล้วเรียกคำสั่งเดิมพร้อม `--approve` ตามด้วยค่า `proposal.approval` หากไม่ยอมรับให้หยุดที่ preview หรือเลือกชื่อใหม่ เมื่อ policy หลักฐาน หรือไฟล์ C# ที่คอมไพเลอร์อ่านเปลี่ยนไป รวมถึงไฟล์ที่สร้างอัตโนมัติ ให้ตรวจ preview ใหม่แม้คะแนนจะเท่าเดิม รายงานที่มี preview จะรวมเนื้อหา policy ทั้งไฟล์

การอนุมัติจะเปลี่ยน Strict เป็น Pragmatic หรือเพิ่มชื่อเข้า list ที่มีอยู่ เมื่อใช้ Pragmatic การ build ทั่วไปจะแจ้งข้อมูล ให้ใช้ `ch-arch check` ใน CI เพื่อบังคับกฎเสมอ ดู[คะแนน การตั้งค่า marker และข้อจำกัดของกราฟ](discovery.md)

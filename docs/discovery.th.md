# ค้นหา Entity และ Aggregate Root ใน Preview 2

[English](discovery.md) · [เริ่มใช้งาน](getting-started.th.md) · [ตัวอย่าง Stock](examples.md) · [เริ่มจากโปรเจกต์เดิม](adoption.th.md)

ใช้ `discover` เมื่อต้องการทราบว่าในโปรเจกต์มี Entity อะไรบ้าง ใช้ `adopt` เมื่อต้องการดูว่าการเลือก Entity จะเปลี่ยนผลตรวจอย่างไร และใช้ `check` เพื่อตัดสินตาม policy ที่ใช้อยู่

## เริ่มจากหลักฐานในโค้ด

รันที่ root ของ repo ที่เชื่อถือได้ เลือกโปรเจกต์ C# แบบ SDK ที่มี target framework เดียว ตัวค้นหามาพร้อม CLI จึงเริ่มได้ก่อนมี policy และก่อนเพิ่ม analyzer ในโปรเจกต์ การ build แบบ Release สามารถรันโค้ดของโปรเจกต์และสร้างไฟล์ได้

```bash
p=src/Shop.Domain/Shop.Domain.csproj
ch-arch discover --project "$p" --format html > discovery.html
```

เปิด HTML แล้วดาวน์โหลด JSON จากรายงานเดียวกัน `scope.analyzed` ระบุโปรเจกต์ที่ตรวจ ส่วน `scope.notAnalyzed` แสดง direct references ที่ไม่ได้วิเคราะห์ทั้งโปรเจกต์ ระบบยังอ่าน marker จาก assembly ที่อ้างถึงได้ จึงควรตรวจขอบเขตก่อนสรุปว่าไม่มี repository หรือผู้เรียกภายนอก

## อ่านคะแนนและสถานะ

ระบบประเมินคลาสระดับบนสุดที่สร้าง instance ได้และไม่เป็น generic เมื่อคะแนนถึง 3 ให้ตรวจ `classification`, `reasons`, `evidence` และ `review` ประกอบกัน ตัวอย่าง Stock ได้ 6 คะแนนจาก Id, การเปลี่ยนสถานะ และ IAggregateRoot แต่ยังต้องยืนยันว่าใครแก้สถานะได้

| สถานะ Root | หลักฐานที่ควรตรวจ |
|---|---|
| Conflict | มีหลายเจ้าของ หรือมีหลักฐานว่าเป็นทั้ง Child และ Root |
| Declared | ตรงกับ marker ที่ตั้งใน policy |
| Candidate | พบ `IAggregateRoot`, `AggregateRoot` หรือ `AggregateRoot<T>` ตาม convention |
| Inferred | พบ Id การเปลี่ยนสถานะ และสัญญาบันทึก โดยไม่พบเจ้าของหรือความสัมพันธ์ที่ยังไม่ชัด |
| Uncertain | หลักฐานยังไม่พอ |

`Save` นับจาก interface ทั่วไป ส่วน `Add`, `AddAsync` และ `SaveAsync` ต้องมีสัญญาจาก interface กลุ่ม `I…Repository` และชนิดที่พิจารณาต้องเป็นพารามิเตอร์แรก ดู [เงื่อนไข generic และการระบุ assembly](discovery.md#read-the-evidence)

หากทีมใช้ชื่ออื่น ให้เพิ่มเฉพาะส่วนที่ตรงกับโค้ดใน policy แบบ `fcis-core` ที่มีอยู่ ตัวอย่างนี้ใช้ interface และ base class ของทีมสมมติ

```yaml
ddd:
  aggregateRoots:
    interfaces: [Shop.Domain.IRoot]
    baseClasses: ['Shop.Domain.Root<>']
```

Marker เพิ่มหลักฐานสำหรับค้นหาเท่านั้น ตรวจ `ownership` ของฟิลด์ `private readonly List<T>` ที่เริ่มจากรายการว่าง ระบบตามการสร้างสมาชิกผ่าน factory หรือตัวช่วย private บางรูปแบบไปยัง `Add` หรือ `Insert` ได้ ถ้ารับสมาชิกจากภายนอกหรือมีหลายรายการที่เก็บชนิดเดียวกัน ให้ดูเหตุผลของแต่ละ edge ก่อนสรุป การเป็นเจ้าของสมาชิกยังไม่อนุญาตให้แก้ collection อัตโนมัติ

## เปรียบเทียบก่อนอนุมัติ

เมื่อมี policy และ analyzer ตรงกับโปรเจกต์แล้ว ให้แทนชื่อด้วยชนิดที่ `selectable` เป็นจริง

```bash
ch-arch adopt --project "$p" --entity Shop.Domain.Stock --format json > impact.json
```

ดู `impact.current`, `impact.proposed` และ `impact.changes` ตัวอย่างการเขียน `UpdatedAt = DateTime.UtcNow` อาจเปลี่ยนเฉพาะการเขียนเป็น FC012M ส่วนการอ่านเวลายังเป็น FC012 ผลรวมและ exit ของ `adopt` ยึด policy ปัจจุบัน

ตรวจ `discovery.proposal.diff` และเนื้อหา policy เต็มก่อนใช้คำสั่ง `discover --approve` จาก `nextSteps` หากต้องการคง Strict ให้หยุดที่ preview การอนุมัติจะเปลี่ยน policy แต่ไม่สร้าง baseline จากนั้นรัน `ch-arch check` อีกครั้งและตรวจ Git diff เก็บรายงานที่มีเนื้อหา policy ไว้ภายในทีม

`discover` คืน 0 เมื่อรวบรวมหลักฐานสำเร็จแม้ยังมี Conflict และคืน 2 เมื่อตรวจไม่ครบหรือปฏิเสธการเปลี่ยนแปลง ดู [วิธีแก้ตามรหัส](diagnostics.th.md)

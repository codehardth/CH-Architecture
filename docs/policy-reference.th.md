# เลือกและเขียน policy · architecture.yaml v1

[เริ่มต้น](getting-started.th.md) · [CLI](cli-reference.th.md) · [รหัสผลตรวจ](diagnostics.th.md) · [Schema ต้นฉบับ](../src/product/schemas/architecture.v1.schema.json) · [English](policy-reference.md)

ใช้ policy หนึ่งไฟล์ต่อการตรวจหนึ่งขอบเขต รันจาก root ของ repo เสมอ ตัวอย่างด้านล่างใช้ `ch-arch` สำหรับ global tool หรือแทนด้วย `dotnet tool run ch-arch` เมื่อติดตั้งแบบ local

| คีย์ | `fcis-core` | `solution` |
|---|---|---|
| `version`, `profile` | `1` และ `fcis-core` | `1` และ `solution` |
| `project`, `unresolved` | ต้องระบุ path ของ Core และ `review` หรือ `block` | ห้ามใส่ |
| `dependencies.allowProjects` | ไม่ใส่ทั้งส่วนเพื่อปิด AR004 หรือใส่ `[]` เพื่อห้ามทุก direct reference | ใช้กฎใน `projects` แทน |
| [`ddd.aggregateRoots`](discovery.th.md) | เลือกกำหนด marker สำหรับ discover ได้ ไม่มีผลต่อการตัดสินของ check | ห้ามใส่ |
| `purity`, `acceptedGenerators` | เลือกได้ ดูตัวอย่างด้านล่าง | ห้ามใส่ |
| `solution`, `projects` | ห้ามใส่ | ต้องระบุไฟล์ solution และสมาชิกทุกตัว |
| `projects[].project`, `projects[].allowProjects` | ห้ามใส่ | ต้องระบุทั้งสองคีย์ต่อสมาชิกหนึ่งตัว |
| `exceptions` | AR004, FC012U, FC012M, FC012G | AR004 |

### ตัวอย่าง policy สำหรับ Domain ที่มี entity

```yaml
version: 1
profile: fcis-core
project: Domain/Core.csproj
unresolved: review
dependencies:
  allowProjects: []
purity:
  profile: pragmatic
  entities: [Shop.Domain.Order]
```

หากไม่ใส่ `purity` จะใช้ Strict ซึ่งบล็อกการแก้สถานะที่ผิดกฎ หากใส่ `profile: strict` ภายใน `purity` ห้ามใส่ `entities` ส่วน Pragmatic ต้องระบุชื่อเต็มของคลาสที่มีอยู่จริงอย่างน้อยหนึ่งชื่อ ตรงตัวพิมพ์และไม่มี wildcard เฉพาะ[การแก้สถานะโดยตรงที่เข้าเกณฑ์](diagnostics.th.md#writes)จะเปลี่ยนเป็น `FC012M` รวมถึงค่าที่สืบทอดจาก base class ในโปรเจกต์เดียวกัน การอ่านนาฬิกายังเป็น `FC012` และชื่อที่ไม่ตรงกับคลาสที่รองรับจะได้ `SPEC007` ดู [ตัวอย่างขอบเขตการแก้ state](../research/fcis/poc-14b/README.md#policy-decision)

`unresolved: block` ยกระดับผลรวมที่ต้องรีวิวเป็น block รวมถึง `FC012M` และ generator ที่ยังไม่ได้รับการยอมรับ [acceptedGenerators](diagnostics.th.md#generated-code) ใช้ชื่อ assembly ตรงตัวหลังตรวจโค้ดที่สร้างแล้ว

**ข้อควรระวังในการ build** ในโหมด Pragmatic การ build ปกติจะแสดงปัญหา purity เป็นข้อมูล ให้ใช้ `check` ตัดสินผลใน CI ตัว [MSBuild targets](../src/product/Purity/CH.Architecture.Purity.targets) ของการ build ปกติอ่าน `architecture.yaml` ที่ใกล้ที่สุดจากโฟลเดอร์โปรเจกต์ขึ้นไป การเลือก `--policy ci/core.yaml` มีผลเฉพาะคำสั่ง CLI ที่ระบุไฟล์นั้น

## ข้อยกเว้นชั่วคราว

ใช้ `exceptions` ที่ระดับบนสุดเมื่อทีมต้องยอมรับปัญหาเฉพาะจุดระหว่างย้ายระบบ แต่ละรายการต้องมี `reason` เป็นเหตุผลหนึ่งบรรทัดและ `expires` เป็นวันที่แบบ `YYYY-MM-DD` โดยใช้ปี ค.ศ. หากใส่ปี พ.ศ. เช่น 2570 ข้อยกเว้นจะยังไม่หมดอายุไปอีกหลายร้อยปี วันดังกล่าวคือ **วันสุดท้ายที่ใช้ได้ตาม UTC** หากไม่มีข้อยกเว้นให้ละส่วนนี้ได้เลย

```yaml
version: 1
profile: fcis-core
project: Domain/Core.csproj
unresolved: block
dependencies:
  allowProjects: []
exceptions:
  - rule: AR004
    project: Domain/Core.csproj
    target: Store/Store.csproj
    reason: "รอย้ายส่วนอ่านข้อมูลไปที่ Shell ในงาน CH-42"
    expires: "2027-03-31"
```

ตัวอย่างนี้อนุญาตเฉพาะ Core อ้างถึง Store โดยตรงถึงสิ้นวันที่ 31 มีนาคม 2027 ตาม UTC สำหรับ solution ให้วาง `exceptions` ระดับเดียวกับ `projects` และเลือกต้นทางกับปลายทางที่เป็นสมาชิกคนละตัว วงจรยังถูกบล็อกเสมอ หากปลายทางอยู่ใน `allowProjects` แล้ว ต้องนำสิทธิ์ถาวรนั้นออกก่อน

สำหรับคำเตือนใน Core ให้รัน `ch-arch baseline create --baseline review.json` โดยใช้ชื่อไฟล์ใหม่ เลือกปัญหาที่รีวิวแล้ว คัดลอก `rule`, `file`, `subject` และ `detail` จาก `findings[].key` เพิ่ม `project`, `reason` และ `expires` ใส่เครื่องหมายคำพูดครอบค่า `detail` ดู[ตัวอย่าง FC012U](policy-reference.md#time-limited-exceptions)

- รองรับคำเตือน FC012U, FC012M ในโหมด Pragmatic และ FC012G ที่ตรงกับชุดการทำงานของ generator ที่รีวิวไว้ ใช้ตำแหน่งไฟล์จริงและข้อมูลประจำตัวเดียวกับ baseline การย้ายไฟล์หรือเปลี่ยนชื่อเมมเบอร์ทำให้ข้อมูลนี้เปลี่ยน จึงต้องคัดลอกค่าใหม่ใน PR เดียวกัน หนึ่งรายการยกเว้นได้หนึ่งครั้งและห้ามระบุซ้ำ เมมเบอร์ที่ทำสิ่งเดียวกันสองครั้งจึงยังเหลือหนึ่งปัญหา FC012U ที่โปรเจกต์ยกระดับเป็น error เช่นด้วย `TreatWarningsAsErrors` ใช้ข้อยกเว้นไม่ได้ การละเมิด FC012 โดยตรง วงจร AR002 และการตรวจที่ไม่สมบูรณ์ยังต้องแก้ไข
- `validate` ตรวจรูปแบบและวันหมดอายุโดยไม่ build แล้วแสดง `configured` ผลสแกนแสดง `applied` พร้อมหลักฐานเดิม หรือ `unused` เมื่อไม่มีรายการตรงกัน ดูที่ `exceptions` ใน JSON, `runs[0].properties.exceptions` ใน SARIF หรือ Evidence ใน HTML
- เมื่อขึ้นวันถัดไปตาม UTC จะได้ SPEC008 และ exit 2 แม้รายการนั้นไม่ได้ถูกใช้ การสั่ง baseline update พร้อม `--accept-new` ก็เขียนทับไม่ได้ ส่วน gate ตรวจวันหมดอายุที่ฝั่ง PR และยังเทียบกับสิทธิ์เดิมใน base ได้ หากลบข้อยกเว้นแล้วปัญหายังอยู่ ระบบจะรายงานเป็นปัญหาที่เพิ่มเข้ามา การเปลี่ยน policy ยังต้องรีวิวตาม GATE003

ควรรันตรวจเป็นระยะแม้โค้ดไม่เปลี่ยน ลบข้อยกเว้นที่ไม่ใช้แล้ว และตรวจด้วย CLI เพราะ editor ตรวจวันหมดอายุและรายการซ้ำได้ไม่ครบ การตั้งค่าเดิมของ `allowProjects`, `acceptedGenerators`, `purity.entities` และกฎของ compiler ยังทำงานตามเดิม

## อ่านต่อ

| เรื่อง | คู่มือภาษาไทย | รายละเอียดภาษาอังกฤษ |
|---|---|---|
| IntelliSense และ `validate` | [ตั้งค่า VS Code](getting-started.th.md#editor) | [Editor and validation](policy-reference.md#editor-and-validation) |
| กฎ `ProjectReference` ของ Core | [เพิ่ม allowProjects](getting-started.th.md#dependencies) | [Policy selection](policy-reference.md#policy-selection) |
| ทิศทางและวงจรใน Solution | [ตรวจ Solution](getting-started.th.md#solution) | [Solution dependencies](policy-reference.md#solution-dependencies) |

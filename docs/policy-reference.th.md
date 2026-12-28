# เลือกและเขียน policy · architecture.yaml v1

[เริ่มต้น](getting-started.th.md) · [CLI](cli-reference.th.md) · [รหัสผลตรวจ](diagnostics.th.md) · [Schema ต้นฉบับ](../src/product/schemas/architecture.v1.schema.json) · [English](policy-reference.md)

ใช้ policy หนึ่งไฟล์ต่อการตรวจหนึ่งขอบเขต รันจาก root ของ repo เสมอ ตัวอย่างด้านล่างใช้ `ch-arch` สำหรับ global tool หรือแทนด้วย `dotnet tool run ch-arch` เมื่อติดตั้งแบบ local

| คีย์ | `fcis-core` | `solution` |
|---|---|---|
| `version`, `profile` | `1` และ `fcis-core` | `1` และ `solution` |
| `project`, `unresolved` | ต้องระบุ path ของ Core และ `review` หรือ `block` | ห้ามใส่ |
| `dependencies.allowProjects` | ไม่ใส่ทั้งส่วนเพื่อปิด AR004 หรือใส่ `[]` เพื่อห้ามทุก direct reference | ใช้กฎใน `projects` แทน |
| `purity`, `acceptedGenerators` | เลือกได้ ดูตัวอย่างด้านล่าง | ห้ามใส่ |
| `solution`, `projects` | ห้ามใส่ | ต้องระบุไฟล์ solution และสมาชิกทุกตัว |
| `projects[].project`, `projects[].allowProjects` | ห้ามใส่ | ต้องระบุทั้งสองคีย์ต่อสมาชิกหนึ่งตัว |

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

หากไม่ใส่ `purity` จะใช้ Strict ซึ่งบล็อกการแก้สถานะที่ผิดกฎ หากใส่ `profile: strict` ภายใน `purity` ห้ามใส่ `entities` ส่วน Pragmatic ต้องระบุชื่อเต็มของคลาสที่มีอยู่จริงอย่างน้อยหนึ่งชื่อ ตรงตัวพิมพ์และไม่มี wildcard เฉพาะการแก้สถานะโดยตรงที่เข้าเกณฑ์จะเปลี่ยนเป็น `FC012M` การอ่านนาฬิกายังเป็น `FC012` และชื่อที่ไม่ตรงกับคลาสที่รองรับจะได้ `SPEC007` ดู [ตัวอย่างขอบเขตการแก้ state](../research/fcis/poc-14b/README.md#policy-decision)

`unresolved: block` ยกระดับผลรวมที่ต้องรีวิวเป็น block รวมถึง `FC012M` และ generator ที่ยังไม่ได้รับการยอมรับ [acceptedGenerators](diagnostics.th.md#generated-code) ใช้ชื่อ assembly ตรงตัวหลังตรวจโค้ดที่สร้างแล้ว

**ข้อควรระวังในการ build** ในโหมด Pragmatic การ build ปกติจะแสดงปัญหา purity เป็นข้อมูล ให้ใช้ `check` ตัดสินผลใน CI ตัว [MSBuild targets](../src/product/Purity/CH.Architecture.Purity.targets) ของการ build ปกติอ่าน `architecture.yaml` ที่ใกล้ที่สุดจากโฟลเดอร์โปรเจกต์ขึ้นไป การเลือก `--policy ci/core.yaml` มีผลเฉพาะคำสั่ง CLI ที่ระบุไฟล์นั้น

## อ่านต่อ

| เรื่อง | คู่มือภาษาไทย | รายละเอียดภาษาอังกฤษ |
|---|---|---|
| IntelliSense และ `validate` | [ตั้งค่า VS Code](getting-started.th.md#editor) | [Editor and validation](policy-reference.md#editor-and-validation) |
| กฎ `ProjectReference` ของ Core | [เพิ่ม allowProjects](getting-started.th.md#dependencies) | [Policy selection](policy-reference.md#policy-selection) |
| ทิศทางและวงจรใน Solution | [ตรวจ Solution](getting-started.th.md#solution) | [Solution dependencies](policy-reference.md#solution-dependencies) |

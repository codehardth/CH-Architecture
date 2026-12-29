# เริ่มใช้ CH.Architecture กับโปรเจกต์เดิม

[English](adoption.md) · [ตัวอย่างเทียบสอง policy](use-cases.md#stock) · [คำสั่ง CLI](cli-reference.th.md) · [ตัวอย่างทดสอบ](../tests/product/adoption.py)

รันจาก root ของ repo ที่เชื่อถือได้ รองรับโปรเจกต์ C# แบบ SDK ที่มี target framework เดียว หากติดตั้งเป็น local tool ให้ใช้ `dotnet tool run ch-arch` แทน `ch-arch`

## 1. สำรวจโปรเจกต์ก่อนเปลี่ยนไฟล์

```sh
ch-arch adopt --project Shop.Domain.csproj --format html > adoption.html
```

เปิดรายงานดู framework, project references, เวอร์ชัน analyzer, กลุ่มปัญหา และหลักฐานของ Entity ดาวน์โหลด JSON ได้จากหน้าเดียวกัน แต่ละกลุ่มและแต่ละรายการแสดงรหัสกฎคู่กับหมวด เช่น `FC012 · clock-read` หรือ `FC012 · self-write` เพราะรหัสกฎอย่างเดียวไม่บอกว่าต้องแก้อะไร ดู[ความหมายของหมวดการเขียนค่า](diagnostics.th.md#writes) หากยังไม่ได้ตั้งค่า CLI จะใช้ analyzer ที่มากับเครื่องมือชั่วคราวและใช้ Strict เป็นค่าเริ่มต้น คำสั่ง preview ไม่แก้ไฟล์โปรเจกต์ policy หรือ baseline แต่ MSBuild สามารถรันโค้ดโปรเจกต์ restore แพ็กเกจและสร้างไฟล์ build ได้

หากโปรเจกต์ใช้ทั้ง `CustomAfterMicrosoftCSharpTargets` และ `CustomAfterMicrosoftCommonTargets` อยู่แล้ว คำสั่งจะหยุดเพื่อรักษาการตั้งค่า build เดิม โปรเจกต์ที่อ้างอิงยังใช้ targets ของตัวเองได้ หากสแกนไม่สำเร็จ ให้ดูตำแหน่งไฟล์และรายการข้อยกเว้นที่หมดอายุใน diagnostics

Exit code สะท้อนผลตรวจเต็มเสมอ รวมถึงหลังบันทึก baseline สำเร็จ โดย 0 ผ่าน, 1 บล็อก, 2 ตรวจไม่สำเร็จหรือปฏิเสธคำสั่ง และ 3 รอรีวิว ตรวจ `baseline.written` เพื่อดูว่ามีการสร้างไฟล์จริงหรือไม่

## 2. เลือก Entity และตรวจ policy

หากยังไม่ได้ตั้งค่า ให้ทบทวนการเปลี่ยนแปลงของ `init` ก่อนรัน กรณีมี policy อยู่แล้วให้ข้ามขั้นนี้ ระบุ `--policy` เมื่อต้องการใช้ไฟล์อื่นที่มีอยู่และตรงกับโปรเจกต์

```sh
ch-arch init --template fcis --project Shop.Domain.csproj
ch-arch adopt --project Shop.Domain.csproj --entity Shop.Stock --format json
```

ดู `discovery.proposal.diff` และ[หลักฐานที่พบ](cli-reference.th.md#discovery) คะแนนสูงไม่ได้แปลว่าคลาสนั้นผ่าน ช่อง `review` บอกว่ายังต้องตัดสินใจเรื่องใด ใช้ `--entity` ซ้ำเพื่อเลือกหลายตัว รายงานที่มีข้อเสนอจะมีเนื้อหา policy เต็มรวมคอมเมนต์ ควรตรวจข้อมูลก่อนแชร์

ส่วน `impact` ใช้ผลสแกนชุดเดียวกันเทียบ policy ปัจจุบันกับ policy ที่เสนอ จึงเห็นเฉพาะผลจากการเปลี่ยน policy `changes` บอกว่าจุดใดเปลี่ยนระดับและเพราะอะไร `added` กับ `removed` บอกจุดที่เพิ่มหรือหายไป ส่วน `entities` บอกว่าแต่ละคลาสที่เลือกมีกี่จุดย้ายไปรอรีวิว และยังเหลืออะไรที่ block หากเลือกแล้วไม่มีจุดใดย้ายหรือหายไป ก็ไม่จำเป็นต้องเลือกคลาสนั้น การอ่านเวลา การสร้าง ID และการแก้ object อื่นยัง block เหมือนเดิม คำสั่งนี้ไม่แก้ไฟล์โปรเจกต์ policy หรือ baseline และ exit code ยังเป็นของ policy ปัจจุบัน

หากต้องการคง Strict ให้ข้ามการอนุมัติ หากยอมรับให้ใช้คำสั่ง `discover --approve` ตามที่แสดงใน `nextSteps` แล้วรัน `ch-arch check` อีกครั้ง เมื่อเลือก Pragmatic การแก้สถานะของตัวเองที่เข้าเงื่อนไขจะรอรีวิว การ build ปกติจะแสดงคำแนะนำ จึงต้องใช้ `check` ใน CI

## 3. บันทึกเฉพาะหนี้เดิมที่ตรวจแล้ว

```sh
ch-arch adopt --project Shop.Domain.csproj --format json
```

รอบแรก `baseline.pending` คือจำนวนรายการรอทบทวน ดูรายละเอียดใน `baseline.changes` โดยปัญหาซ้ำจะรวมเป็นกลุ่มและแสดงจำนวนครั้ง ต้องมี policy และ analyzer รุ่นที่ตรงกันก่อน และไม่มีการเลือก Entity ค้างในคำสั่งนี้ จึงจะได้รหัสสำหรับสร้าง baseline

แทนค่าต่อไปนี้ด้วย `baseline.approval` จาก preview ที่ยอมรับ หากใช้ `--policy` หรือ `--baseline` ให้ระบุพาธเดิมทุกครั้ง

```sh
ch-arch adopt --project Shop.Domain.csproj --approve-baseline REVIEWED_BASELINE_DIGEST
ch-arch baseline diff
```

หากโค้ด policy หรือ snapshot เปลี่ยน เครื่องมือจะปฏิเสธรหัสเดิมก่อนเรียกคำสั่ง baseline ปกติ เมื่อรหัสตรงกัน ระบบจะตรวจซ้ำว่าทั้งสองรอบได้รายการปัญหาและจำนวนครั้งตรงกัน รวมถึง target framework ชื่อ assembly ค่าคงที่ที่ใช้คอมไพล์ พาธของโปรเจกต์ที่อ้างอิงโดยตรง และพาธกับเนื้อหาของไฟล์ในรายการ `Compile` ของ MSBuild หากรอบใดรอบหนึ่งตัดไฟล์ออก ระบบจะไม่สร้าง baseline แม้ทั้งสองรอบจะพบปัญหา 0 รายการ

หากมีไฟล์อยู่แล้วจะแสดงผลเปรียบเทียบเท่านั้น แยกหนี้เดิม รายการเพิ่ม และรายการที่แก้แล้ว ดูวิธี[จัดการ baseline](baseline.th.md)

## 4. บล็อกปัญหาใหม่ใน PR

Commit การตั้งค่าและ baseline ที่ตรวจแล้ว จากนั้นให้ CI ดึงประวัติ Git ครบและกำหนด SHA เต็มทั้งสองฝั่งตาม[คู่มือ PR Gate](ci-cd.th.md#pull-request-gate)

```sh
ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA"
```

Gate ใช้ commit เปรียบเทียบกับ merge base โดยตรง ตัวอย่างเช่น แก้ปัญหาการสร้าง GUID เดิมหนึ่งจุดแล้วเพิ่มการแก้ list ที่รับจากภายนอกหนึ่งจุด จำนวนรวมเท่าเดิม แต่ Gate ยังบล็อกการแก้ list ที่เพิ่มเข้ามา

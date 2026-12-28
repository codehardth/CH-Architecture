# Changelog

[ภาพรวม](README.md) · [แผนงานและเป้าหมายแต่ละรุ่น](ROADMAP.md#release-targets) · [ขั้นตอนเผยแพร่](docs/product.md#release-procedure)

รายการนี้เริ่มจากการแยก Product ออกจากชุดทดลอง และสรุปความเปลี่ยนแปลงสำคัญใน `main` สำหรับผู้ใช้ CLI ตามด้วยงานวิจัยที่เกี่ยวข้อง เวอร์ชันที่ติดตั้งจริงตรวจได้จาก `ch-arch --version` และ `manifest.json` ของ [Product workflow](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml)

## Unreleased

### Product Preview

เลขรุ่นด้านล่างบอกขอบเขตใน [Roadmap](ROADMAP.md#release-targets) หากต้องการทดลองใช้ก่อนออกรุ่น ให้เลือก [แพ็กเกจจาก CI](docs/getting-started.th.md#install) ที่รวมความสามารถที่ต้องการแล้ว

| ขอบเขตรุ่นเป้าหมาย | สิ่งที่รวมเข้า main แล้ว | หลักฐาน |
|---|---|---|
| v0.1.0 | แยก Core, CLI และแพ็กเกจ analyzer จาก POC สร้างและทดสอบแพ็กเกจคู่เดียวกันบน SDK 10 และ 11 | [DEV-01 และ DEV-02](https://github.com/codehardth/CH-Architecture/pull/40) |
| v0.1.0 | เลือก policy สำหรับ Core เพิ่มกฎ `AR004` ในการตรวจ purity และส่งออก Schema v1 พร้อม `validate` | [DEV-03](https://github.com/codehardth/CH-Architecture/pull/41) · [DEV-04](https://github.com/codehardth/CH-Architecture/pull/43) |
| v0.2.0 | ตรวจ direct references และวงจรใน Solution ที่ประกอบด้วยโปรเจกต์ C# | [DEV-05](https://github.com/codehardth/CH-Architecture/pull/45) |
| v0.3.0 | สร้าง เปรียบเทียบ และปรับ baseline โดยเก็บจำนวนแยกตามตัวระบุ | [DEV-06](https://github.com/codehardth/CH-Architecture/pull/47) |
| v0.3.0 | เทียบผลจาก merge base กับ head ของ PR ด้วย `gate` ตรวจรายการเพิ่มและแจ้งเมื่อ policy เปลี่ยน | [DEV-07](https://github.com/codehardth/CH-Architecture/pull/49) |
| v0.3.0 | [เทมเพลต GitHub Actions และ Azure Pipelines](docs/ci-cd.th.md#templates) เลือก `gate` ใน PR หรือ `check` และ `baseline diff` บน branch ตามการตั้งค่า | [DEV-08](https://github.com/codehardth/CH-Architecture/pull/53) |
| v0.3.0 | [Product ตรวจตัวเอง](docs/architecture.md#self-hosting) ด้วยแพ็กเกจที่สร้างใน CI และตรวจ PR ด้วยเครื่องมือจากสาขาปลายทาง | [DEV-08B](https://github.com/codehardth/CH-Architecture/pull/55) |
| v0.4.0 | [รายงาน HTML ออฟไลน์](docs/cli-reference.th.md#html-reports) สำหรับ `validate`, `check` และ `gate` ค้นหา กรอง และดาวน์โหลด JSON ได้ | [DEV-09](https://github.com/codehardth/CH-Architecture/pull/58) |
| v0.4.0 | [ข้อยกเว้นชั่วคราว](docs/use-cases.md#exception) สำหรับ `AR004` หรือคำเตือน Core เฉพาะจุด ต้องระบุเหตุผลและวันหมดอายุ วันถัดไปตาม UTC จะได้ `SPEC008` และ exit 2 | [DEV-10](https://github.com/codehardth/CH-Architecture/pull/60) |

**การย้ายจาก CORE05** ใช้ artifact `CH-Architecture-product` สำหรับแอปจริง หากเคยติดตั้งรุ่นทดลองอยู่ ให้เลือก feed ของ Product ตรวจ CLI และ reference ของ `CH.Architecture.Purity` ให้ตรงกัน แล้วรัน `validate` และ `check` อีกครั้ง [ดูวิธีอัปเกรด](docs/getting-started.th.md#upgrade)

### Documentation

- แยก [คู่มือผู้ใช้](docs/getting-started.th.md), [เอกสารสำหรับผู้พัฒนา](docs/architecture.md), [Roadmap](ROADMAP.md) และ [งานวิจัย](research/README.md) พร้อมตัวอย่าง Solution และการติดตามปัญหาเดิม
- เพิ่มคำแนะนำเรื่อง [เลือกวิธีตรวจระบบเดิม](docs/use-cases.md#legacy) และ [อ่านผลการทดลอง Discovery กับ IAM](research/README.md#discovery-iam)

### Research

| กลุ่ม | การเปลี่ยนแปลง |
|---|---|
| โครงสร้าง | [ย้าย POC ไปไว้ใน research ตามกลุ่ม](https://github.com/codehardth/CH-Architecture/pull/46) ปรับ path ของสคริปต์เดิม เช่น `poc-04/` เป็น `research/fcis/poc-04/` |
| รายงาน | [POC-14C](https://github.com/codehardth/CH-Architecture/pull/38) ทดลองรักษายอดรวมและผลตัดสินเมื่อข้อมูลมีขนาดใหญ่ |
| Messaging | [MQ03–MQ08](research/README.md#messaging) ครอบคลุม Outbox, การส่งซ้ำ, retry, topology, ลำดับการประมวลผล และ saga ผลของชุดทดลองเหล่านี้ยังไม่ใช่กฎใน CLI |
| Discovery | [POC-DISC01](https://github.com/codehardth/CH-Architecture/pull/51) ทดลองเก็บสิ่งที่ตรวจพบไว้ในกราฟกลาง พร้อมแหล่งที่มาและข้อมูลที่ยังยืนยันไม่ได้ |
| Discovery | [DISC02](https://github.com/codehardth/CH-Architecture/pull/54) ตรวจ endpoint ของ ASP.NET Core และ [DISC03](https://github.com/codehardth/CH-Architecture/pull/56) อ่าน client, role และ scope จาก Keycloak realm export |
| IAM | [IAM01](https://github.com/codehardth/CH-Architecture/pull/57) ตรวจการเลือก scheme และการตรวจ JWT ส่วน [IAM02](https://github.com/codehardth/CH-Architecture/pull/59) แยก endpoint ที่ต้องล็อกอินออกจาก endpoint ที่กำหนด role หรือ permission เริ่มตรวจได้โดยไม่ต้องเขียน YAML |
| Messaging | [MQ09](https://github.com/codehardth/CH-Architecture/pull/61) เทียบการส่งและรับข้อความกับสิทธิ์บน RabbitMQ พบ [7 กรณี](research/messaging/poc-mq09/results/outcomes.md) ที่การตรวจ topology ของ MQ06 ผ่าน แต่สิทธิ์ที่วัดได้ขัดกับข้อตกลง |

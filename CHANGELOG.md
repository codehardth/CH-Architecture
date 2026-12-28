# Changelog

[ภาพรวม](README.md) · [แผนงานและเป้าหมายแต่ละรุ่น](ROADMAP.md#release-targets) · [ขั้นตอนเผยแพร่](docs/product.md#release-procedure)

รายการนี้เริ่มจากการแยก Product ออกจากชุดทดลอง และสรุปความเปลี่ยนแปลงสำคัญใน `main` สำหรับผู้ใช้ CLI ตามด้วยงานวิจัยที่เกี่ยวข้อง เวอร์ชันที่ติดตั้งจริงตรวจได้จาก `ch-arch --version` และ `manifest.json` ของ [Product workflow](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml)

## Unreleased

### Product Preview

| ขอบเขตรุ่นเป้าหมาย | สิ่งที่รวมเข้า main แล้ว | หลักฐาน |
|---|---|---|
| v0.1.0 | แยก Core, CLI และแพ็กเกจ analyzer จาก POC สร้างและทดสอบแพ็กเกจคู่เดียวกันบน SDK 10 และ 11 | [DEV-01 และ DEV-02](https://github.com/codehardth/CH-Architecture/pull/40) |
| v0.1.0 | เลือก policy สำหรับ Core เพิ่มกฎ `AR004` ในการตรวจ purity และส่งออก Schema v1 พร้อม `validate` | [DEV-03](https://github.com/codehardth/CH-Architecture/pull/41) · [DEV-04](https://github.com/codehardth/CH-Architecture/pull/43) |
| v0.2.0 | ตรวจ direct references และวงจรใน Solution ที่ประกอบด้วยโปรเจกต์ C# | [DEV-05](https://github.com/codehardth/CH-Architecture/pull/45) |
| v0.3.0 บางส่วน | สร้าง เปรียบเทียบ และปรับ baseline โดยเก็บจำนวนแยกตามตัวระบุ | [DEV-06](https://github.com/codehardth/CH-Architecture/pull/47) |
| v0.3.0 บางส่วน | เทียบผลจาก merge base กับ head ของ PR ด้วย `gate` ตรวจรายการเพิ่มและแจ้งเมื่อ policy เปลี่ยน | [DEV-07](https://github.com/codehardth/CH-Architecture/pull/49) |

**การย้ายจาก CORE05** ใช้ artifact `CH-Architecture-product` สำหรับแอปจริง หากเคยติดตั้งรุ่นทดลองอยู่ ให้เลือก feed ของ Product ตรวจ CLI และ reference ของ `CH.Architecture.Purity` ให้ตรงกัน แล้วรัน `validate` และ `check` อีกครั้ง [ดูวิธีอัปเกรด](docs/getting-started.th.md#upgrade)

### Documentation

- แยก [คู่มือผู้ใช้](docs/getting-started.th.md), [เอกสารสำหรับผู้พัฒนา](docs/architecture.md), [Roadmap](ROADMAP.md) และ [งานวิจัย](research/README.md) พร้อมตัวอย่าง Solution และการติดตามปัญหาเดิม

### Research

| กลุ่ม | การเปลี่ยนแปลง |
|---|---|
| โครงสร้าง | [ย้าย POC ไปไว้ใน research ตามกลุ่ม](https://github.com/codehardth/CH-Architecture/pull/46) ปรับ path ของสคริปต์เดิม เช่น `poc-04/` เป็น `research/fcis/poc-04/` |
| รายงาน | [POC-14C](https://github.com/codehardth/CH-Architecture/pull/38) ทดลองรักษายอดรวมและผลตัดสินเมื่อข้อมูลมีขนาดใหญ่ |
| Messaging | [MQ03–MQ08](research/README.md#messaging) ครอบคลุม Outbox, การส่งซ้ำ, retry, topology, ลำดับการประมวลผล และ saga ผลของชุดทดลองเหล่านี้ยังไม่ใช่กฎใน CLI |
| Discovery | [POC-DISC01](https://github.com/codehardth/CH-Architecture/pull/51) ทดลองเก็บสิ่งที่ตรวจพบไว้ในกราฟกลาง พร้อมแหล่งที่มาและข้อมูลที่ยังยืนยันไม่ได้ |

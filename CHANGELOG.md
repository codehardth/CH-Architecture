# Changelog

[ภาพรวม](README.md) · [แผนงานและเป้าหมายแต่ละรุ่น](ROADMAP.md#release-targets) · [ขั้นตอนเผยแพร่](docs/product.md#release-procedure)

รายการนี้เริ่มจากการแยก Product ออกจากชุดทดลอง และสรุปความเปลี่ยนแปลงสำคัญใน `main` สำหรับผู้ใช้ CLI ตามด้วยงานวิจัยที่เกี่ยวข้อง เวอร์ชันที่ติดตั้งจริงตรวจได้จาก `ch-arch --version` และ `manifest.json` ของ [Product workflow](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml)

## 0.1.0-preview.2 · 29 ธันวาคม 2026

[แพ็กเกจและผลการเผยแพร่](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) · [โค้ดประจำรุ่น](https://github.com/codehardth/CH-Architecture/tree/v0.1.0-preview.2) · [วิธีอัปเกรด](docs/getting-started.th.md#upgrade)

| งาน | ผลต่อผู้ใช้ |
|---|---|
| [DEV-18A](https://github.com/codehardth/CH-Architecture/pull/97) | discover แสดงขอบเขตโปรเจกต์ เหตุผลของสถานะ Root และหลักฐานจาก repository contract |
| [DEV-18B](https://github.com/codehardth/CH-Architecture/pull/98) | ติดตามการสร้างและเพิ่มสมาชิกผ่าน factory, ตัวแปร local และ private method พร้อมอธิบายความสัมพันธ์ที่ยังสรุปไม่ได้ |
| [DEV-18C](https://github.com/codehardth/CH-Architecture/pull/101) | Pragmatic รองรับการเขียนฟิลด์และ automatic property ที่สืบทอดในโปรเจกต์เดียวกัน เพิ่มการบล็อก operator บางแบบที่เปลี่ยนวัตถุอื่นได้ |
| [DEV-18D](https://github.com/codehardth/CH-Architecture/pull/99) | `adopt --entity` แสดง `impact` จากผลตรวจชุดเดียวกันก่อนแก้ policy |
| [DEV-18E](https://github.com/codehardth/CH-Architecture/pull/106) | รายงานแสดง rule กับหมวดปัญหาและคำถามที่ยังต้องทบทวน Dashboard เปรียบเทียบรุ่นและแสดงคำตัดสินของทีมได้ |

**ก่อนอัปเดต baseline** รัน [baseline diff](docs/baseline.th.md#preview-2) ด้วยรุ่นใหม่บนโค้ดเดิม ตรวจการสลับ FC012 กับ FC012M ทีละรายการ การเปลี่ยนรหัสทำให้รายการเดิมหายและเกิดรายการใหม่ได้แม้โค้ดคงเดิม ดู [ตัวอย่างที่รันซ้ำได้](docs/examples.md)

[การทดลองใช้สอง repo](ROADMAP.md#dev-18-pilot) และการตรวจคำตอบโดยผู้เชี่ยวชาญอิสระยังเปิดอยู่

## 0.1.0-preview.1 · 29 ธันวาคม 2026

[ผลการเผยแพร่](https://github.com/codehardth/CH-Architecture/actions/runs/52493775715) · [โค้ดประจำรุ่น](https://github.com/codehardth/CH-Architecture/tree/v0.1.0-preview.1)

รุ่นนี้รวมงานด้านล่างไว้แล้ว เลข v0.x ในตารางเดิมเป็นเป้าหมายของแผนพัฒนา ให้ใช้เวอร์ชันจากแพ็กเกจที่ติดตั้งจริง

| ขอบเขตรุ่นเป้าหมาย / งาน | สิ่งที่รวมเข้า main แล้ว | หลักฐาน |
|---|---|---|
| v0.1.0 | แยก Core, CLI และแพ็กเกจ analyzer จาก POC สร้างและทดสอบแพ็กเกจคู่เดียวกันบน SDK 10 และ 11 | [DEV-01 และ DEV-02](https://github.com/codehardth/CH-Architecture/pull/40) |
| v0.1.0 | เลือก policy สำหรับ Core เพิ่มกฎ `AR004` ในการตรวจ purity และส่งออก Schema v1 พร้อม `validate` | [DEV-03](https://github.com/codehardth/CH-Architecture/pull/41) · [DEV-04](https://github.com/codehardth/CH-Architecture/pull/43) |
| v0.2.0 | ตรวจ direct references และวงจรใน Solution ที่ประกอบด้วยโปรเจกต์ C# | [DEV-05](https://github.com/codehardth/CH-Architecture/pull/45) |
| v0.3.0 บางส่วน | สร้าง เปรียบเทียบ และปรับ baseline โดยเก็บจำนวนแยกตามตัวระบุ | [DEV-06](https://github.com/codehardth/CH-Architecture/pull/47) |
| v0.3.0 บางส่วน | เทียบผลจาก merge base กับ head ของ PR ด้วย `gate` ตรวจรายการเพิ่มและแจ้งเมื่อ policy เปลี่ยน | [DEV-07](https://github.com/codehardth/CH-Architecture/pull/49) |
| DEV-08 และ 08B | เทมเพลต GitHub Actions และ Azure Pipelines และการตรวจ Product ด้วยแพ็กเกจของตัวเอง | [CI](docs/ci-cd.md) · [Self-check](docs/product.md#product-self-hosting) |
| DEV-09 และ 10 | รายงาน HTML ออฟไลน์และข้อยกเว้นที่มีเหตุผลและวันหมดอายุ | [รายงาน](docs/cli-reference.md#html-reports) · [ข้อยกเว้น](docs/policy-reference.md#time-limited-exceptions) |
| DEV-11 และ 12 | ส่วนขยาย VS Code แยกเป็น VSIX และ Dashboard รวมผลหลาย repo | [VS Code](docs/getting-started.th.md#vscode) · [Dashboard](docs/dashboard.th.md) |
| DEV-13 | ค้นหา Entity และ Aggregate Root พร้อมยืนยันการเปลี่ยน YAML | [Discovery](docs/discovery.th.md) |
| DEV-14, 14B และ 15 | แสดงหลักฐาน แนวแก้ ตัวอย่างทดสอบ และเทียบผล analyzer | [Diagnostics](docs/diagnostics.th.md) · [ชุดเปรียบเทียบ](docs/dashboard.th.md#accuracy) |
| DEV-16 และ 17 | สำรวจโปรเจกต์เดิม อนุมัติ baseline ครั้งแรก ส่งรายงาน LLM และตรวจไฟล์ควบคุมใน PR | [Adoption](docs/adoption.th.md) · [Agent](docs/agents.th.md) |

**การย้ายจาก CORE05** ใช้ artifact `CH-Architecture-product` สำหรับแอปจริง หากเคยติดตั้งรุ่นทดลองอยู่ ให้เลือก feed ของ Product ตรวจ CLI และ reference ของ `CH.Architecture.Purity` ให้ตรงกัน แล้วรัน `validate` และ `check` อีกครั้ง [ดูวิธีอัปเกรด](docs/getting-started.th.md#upgrade)

### Documentation

- แยก [คู่มือผู้ใช้](docs/getting-started.th.md), [เอกสารสำหรับผู้พัฒนา](docs/architecture.md), [Roadmap](ROADMAP.md) และ [งานวิจัย](research/README.md) พร้อมตัวอย่าง Solution และการติดตามปัญหาเดิม

## งานวิจัยใน main

งานต่อไปนี้มีวิธีรันและหลักฐานแยกจากแพ็กเกจ ดู [สิ่งที่ CLI รองรับ](docs/capability-matrix.md) ก่อนเลือกใช้

| กลุ่ม | การเปลี่ยนแปลง |
|---|---|
| โครงสร้าง | [ย้าย POC ไปไว้ใน research ตามกลุ่ม](https://github.com/codehardth/CH-Architecture/pull/46) ปรับ path ของสคริปต์เดิม เช่น `poc-04/` เป็น `research/fcis/poc-04/` |
| รายงาน | [POC-14C](https://github.com/codehardth/CH-Architecture/pull/38) ทดลองรักษายอดรวมและผลตัดสินเมื่อข้อมูลมีขนาดใหญ่ |
| Messaging | [MQ03–MQ08](research/README.md#messaging) ครอบคลุม Outbox, การส่งซ้ำ, retry, topology, ลำดับการประมวลผล และ saga ผลของชุดทดลองเหล่านี้ยังไม่ใช่กฎใน CLI |
| Discovery | [POC-DISC01](https://github.com/codehardth/CH-Architecture/pull/51) ทดลองเก็บสิ่งที่ตรวจพบไว้ในกราฟกลาง พร้อมแหล่งที่มาและข้อมูลที่ยังยืนยันไม่ได้ |
| FCIS | [FCIS และ 14R–14S](research/README.md#fcis) ครอบคลุมการทดสอบย้อนหลัง การวิเคราะห์ข้ามชั้น และสัญญา `[Pure]` |
| DDD และ Graph | [DDD](research/README.md#domain-driven-design) และ [Graph](research/README.md#architecture-graph) ศึกษาความเป็นเจ้าของและการเปลี่ยนแปลงของ Context Map |
| Agent | [AI03 และ AI05](research/README.md#ai) ตรวจการแก้โค้ดกับเทสต์ที่แยกไว้ |
| การเชื่อมต่อ | [Messaging](research/README.md#messaging), [IAM](research/README.md#iam), [Discovery](research/README.md#discovery), [MongoDB และ Redis](research/README.md#database) และ [SonarQube](research/README.md#sonarqube) |

# เลือกใช้ความสามารถของ CH-Architecture

[คู่มือไทย](getting-started.th.md) · [English quick start](getting-started.md) · [ประวัติรุ่น](../CHANGELOG.md) · [Roadmap](../ROADMAP.md)

ตารางนี้อ้างอิง [Internal Preview 2](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) รุ่น `0.1.0-preview.2` ตรวจรุ่นที่ติดตั้งด้วย `ch-arch --version` และใช้ analyzer รุ่นเดียวกัน

## ใช้งานได้ใน Preview 2

| ต้องการทราบ | ใช้อะไร | ขอบเขตที่ต้องรู้ |
|---|---|---|
| โปรเจกต์เดิมจะถูกบล็อกเพราะอะไร | [adopt](adoption.th.md) | ตรวจครั้งแรกได้ก่อน init ดูสถานะและรายการรอทบทวน การสร้าง baseline ต้องยืนยันแยก |
| คลาสไหนอาจเป็น Entity หรือ Aggregate Root | [discover](discovery.th.md) | ดู marker, repository, การสืบทอดและเจ้าของ collection ในโปรเจกต์ที่เลือก การพบหลักฐานยังต้องให้คนตัดสิน |
| เลือก Entity แล้วผลจะเปลี่ยนอย่างไร | [adopt --entity](examples.md) | ดู `impact` บนผลสแกนเดียวกัน ใช้ `discover --approve` จึงจะเขียน policy |
| Core อ่านเวลาหรือเปลี่ยนสถานะที่ใด | [check · fcis-core](diagnostics.th.md) | Strict เป็นค่าเริ่มต้น Pragmatic ส่งการเขียนที่เข้าเกณฑ์ให้ทบทวน การอ่านเวลายังถูกบล็อก |
| การอ้างอิงระหว่างโปรเจกต์ผิดทิศหรือวนกลับไหม | [check · solution](policy-reference.md#solution-dependencies) | ตรวจ direct ProjectReference ใน Release สำหรับโปรเจกต์ C# ที่มี target เดียว ไม่วิเคราะห์ call graph ทั้งระบบ |
| งานที่ยังไม่ commit เพิ่มปัญหาไหม | [baseline diff](baseline.th.md) | รวม warning ที่เพิ่มและนับจำนวนซ้ำ การเปลี่ยน signature อาจปรากฏเป็นรายการเก่าหายและรายการใหม่เพิ่ม |
| PR เพิ่มปัญหาหรือเปลี่ยนไฟล์ควบคุมไหม | [gate](ci-cd.md#pull-request-gate) และ [--guardrails](agents.th.md) | เทียบ merge base กับ head ที่ commit แล้ว ไฟล์ควบคุมอาจทำให้ต้องรีวิวแม้จำนวนปัญหาเพิ่มเป็นศูนย์ |
| ให้ Agent อ่านผลได้อย่างไร | [--format llm](agents.md) | ใช้กับ check, baseline diff และ gate ตัวอย่าง hook อยู่ใน repo ต้องตั้งค่าเอง |
| ทีมเห็นผลร่วมกันอย่างไร | [Dashboard](dashboard.th.md) และ [VS Code](getting-started.th.md#vscode) | Dashboard อ่านรายงานที่บันทึกไว้ ส่วนขยาย VS Code เป็น VSIX แยกจากแพ็กเกจ CLI |

## มีผลทดลองแล้ว

| หัวข้อ | หลักฐานและข้อจำกัด |
|---|---|
| การตรวจสัญญา `[Pure]` | [14R](../research/fcis/poc-14r/README.md) และ [14S](../research/fcis/poc-14s/README.md) ตรวจคำประกาศและพฤติกรรม การติด attribute ไม่ได้ยกเว้นกฎ CLI |
| การวิเคราะห์ข้ามเลเยอร์ | [14O](../research/fcis/poc-14o/README.md) บันทึกขอบเขตที่ตรวจได้ การผ่านกฎ dependency ไม่ยืนยัน purity ทั้ง solution |
| Bounded Context และกราฟสถาปัตยกรรม | [DDD03A](../research/ddd/poc-ddd03a/README.md), [DDD16A](../research/ddd/poc-ddd16a/README.md) และ [GRAPH01–06](../research/README.md#architecture-graph) มีการทดลองค้นหาเส้นทาง เทียบ snapshot และวัดต้นทุน ต้องยืนยันขอบเขตกับเจ้าของโดเมน |
| การส่งข้อความและสิทธิ์ | [Messaging](../research/README.md#messaging), [IAM](../research/README.md#iam) และ [OPA](../research/discovery/poc-disc09/README.md) ใช้ชุดทดสอบเฉพาะ การตรวจ solution ไม่ยืนยันสิทธิ์ขณะรัน |
| MongoDB, Redis และ SonarQube | [DB03](../research/database/poc-db03/README.md), [DB04](../research/database/poc-db04/README.md) และ [SQ04](../research/sonarqube/poc-sq04/README.md) มีวิธีรันแยกจาก CLI |
| คุณภาพงานแก้ของ Agent | [AI03](../research/ai/poc-ai03/README.md) และ [AI05](../research/ai/poc-ai05/README.md) ตรวจกรณีตัวอย่าง ต้องทดสอบพฤติกรรมซ้ำในโครงการที่นำไปใช้ |

## งานที่ยังต้องพิสูจน์

[การทดลองใช้ DEV-18](../ROADMAP.md#dev-18-pilot) ยังต้องประเมินกับสอง repo และคำตอบอ้างอิงจากผู้ตรวจอิสระ ทีมต้องตัดสินใจใช้จากผลของตนเอง ค่าใน [ชุดเปรียบเทียบ](dashboard.md#accuracy) มาจากตัวอย่างที่กำหนดไว้ ส่วน Graph Explorer และการบังคับขอบเขต DDD อยู่ใน [แผน Product](../ROADMAP.md#product-development)

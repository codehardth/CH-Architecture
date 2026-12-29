# Team Dashboard

[ภาพรวม](../README.md) · [CLI](cli-reference.th.md) · [CI/CD](ci-cd.th.md) · [JSON contract](dashboard.md#contract) · [English](dashboard.md)

ใช้ `ch-arch dashboard` รวมผลจากหลาย repository เป็น HTML ไฟล์เดียว เปิดบนเครื่องได้โดยไม่ต้องต่อเครือข่าย เลือกสถานะเพื่อกรองรายชื่อ ค้นหาชื่อ repo, rule หรือ path แล้วกดที่แถวเพื่อดู policy ตำแหน่งที่พบปัญหาและข้อยกเว้น กด **Download JSON** เพื่อเก็บผลรวมทั้งหมด รวมถึงแถวที่กรองออก

ลองเปิด `dashboard-demo.html` จาก artifact **product-self-check** ของ [Product workflow](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml) แถว `codehardth/CH-Architecture` มาจากการตรวจ Product ส่วน `demo/*` เป็นชุดทดสอบที่ตั้งใจให้พบปัญหาและการแก้ policy

## รวมผลจาก GitHub Actions หรือ Azure Pipelines

1. รัน `ch-arch check --format json > check.json` ในแต่ละ repo หรือใช้ `ch-arch gate --base "$BASE_SHA" --format json > gate.json` สำหรับ PR เก็บไฟล์และ SHA ของ commit ที่ตรวจเป็น artifact แม้คำสั่งจะจบด้วย exit code อื่นที่ไม่ใช่ 0
2. ดาวน์โหลดรายงานจาก CI ที่เชื่อถือได้แยกโฟลเดอร์ตาม repo แล้วสร้าง `team.json` ตามตัวอย่างด้านล่าง ใช้ชื่อ repo ที่ระบุเจ้าของหรือโปรเจกต์เสมอเพื่อแยกชื่อซ้ำ เก็บรายการ repo ที่คาดหวังไว้แม้ดาวน์โหลดบางไฟล์ไม่ได้ เพื่อให้ Dashboard แจ้งว่าไฟล์ขาด
3. ใส่ revision จริงของแต่ละ repo ถ้าเป็น gate ให้ใช้ค่าเต็มจาก `gate.head` ถ้ามีหลาย policy ใน repo เดียวให้ระบุทุกไฟล์ด้วย revision เดียวกัน

```json
{
  "schema": "ch.architecture.team/1",
  "reports": [
    {"repository": "shop/orders", "revision": "release-42", "file": "orders/core.json"},
    {"repository": "shop/orders", "revision": "release-42", "file": "orders/solution.json"},
    {"repository": "shop/catalog", "revision": "70fb15144a43abeb39af08972468a7e0e8bb9462", "file": "catalog/gate.json"}
  ]
}
```

เลือกคำสั่งตามรูปแบบผลลัพธ์ที่ต้องการ

```bash
ch-arch dashboard --input team.json > dashboard.html
ch-arch dashboard --input team.json --format json > dashboard.json
```

แยกขั้นตอนอัปโหลด artifact ใน CI ให้ทำงานแม้ขั้นตอนก่อนหน้าล้มเหลว เช่น `if: always()` ใน GitHub Actions หรือ `condition: always()` ใน Azure Pipelines เก็บ exit code เดิมของการตรวจแต่ละ repo ไว้ด้วย ตรวจสิทธิ์ก่อนแชร์ไฟล์ เพราะรายงานมีชื่อโปรเจกต์ path ข้อความวินิจฉัยและเหตุผลของข้อยกเว้น

## อ่านผล

| สิ่งที่เห็น | วิธีตีความ |
|---|---|
| Pass, Block, Review, Check failed | นับ repository ครั้งเดียวตามผลที่ต้องจัดการก่อน |
| Check findings | จำนวนครั้งที่ตรวจพบจากการสแกนเต็ม นับตาม `count` ในรายงานที่ย่อแล้ว ถ้าหลาย policy ตรวจโค้ดส่วนเดียวกัน ผลอาจซ้ำกัน |
| PR additions | จำนวนปัญหาใหม่จาก `gate.total.added` การเปลี่ยน policy หรือ [คำเตือนจาก guardrails](ci-cd.th.md#guardrails) อาจทำให้ต้องรีวิวแม้ไม่มีปัญหาเพิ่ม |
| เครื่องหมายขีด | ไม่มีรายงานประเภทนั้นที่ตรวจเสร็จ ผลบางส่วนจากการตรวจที่ล้มเหลวจะแสดงในรายละเอียดเท่านั้น |

PR ที่ผ่านอาจยังมีปัญหาเดิม ดู `Head` และจำนวนปัญหาเดิมในรายละเอียด สถานะรวมของทีมและของแต่ละ repo ใช้ลำดับเดียวกัน เริ่มจาก `check-failed` (2) ตามด้วย `block` (1), `review` (3) และ `pass` (0)

## เมื่ออ่านไฟล์ไม่ได้

- `DASH001` หมายถึงอ่าน `team.json` ไม่ได้หรือข้อมูลขัดแย้งกัน เช่น repo เดียวมีสอง revision คำสั่งจะจบด้วย exit 2 และไม่สร้าง Dashboard
- `DASH002` หมายถึงรายงานของ repo หนึ่งขาด เสียหาย หรือไม่ตรงกับ revision ที่ระบุ แถวนั้นจะแสดง Check failed ส่วน repo อื่นยังดูได้ตามปกติ
- ไฟล์ที่บันทึกจาก Windows PowerShell 5.1 เป็น UTF-16 ใช้ได้เลย ไม่ต้องแปลงก่อน

ดูขีดจำกัดของขนาดไฟล์ path และรูปแบบ JSON ใน [Snapshot contract](dashboard.md#contract) ภาษาอังกฤษ

<a id="accuracy"></a>
## เปรียบเทียบความแม่นยำของ Analyzer

เปิด `accuracy-demo.html` จาก artifact **product-self-check** หรือรันคำสั่งต่อไปนี้ที่ root ของโครงการด้วย CLI ที่ติดตั้งแล้ว

```bash
ch-arch dashboard --input tests/product/accuracy.json > accuracy.html
ch-arch dashboard --input tests/product/accuracy.json --format json > results.json
```

เลือกชุดทดสอบพร้อม revision, policy และรุ่นที่ต้องการเทียบ ระบบเก็บรุ่นอ้างอิงไว้ในตารางเสมอ ตัวเลขใต้ผลแต่ละรุ่นคือค่าของรุ่นนั้นลบด้วยค่าอ้างอิง เช่น ถ้าพลาด 5 เคสในรุ่นแรก และรุ่นใหม่พลาด 0 เคส จะแสดง −5 การพิมพ์และปุ่ม **Download JSON** แสดงข้อมูลการทดสอบทุกรุ่น แม้ตัวกรองจะซ่อนทุกรายการอยู่

[ไฟล์ตัวอย่าง](../tests/product/accuracy.json) ใช้ผลเดิมจาก [POC-14H](../research/fcis/poc-14h/README.md#public-regression) จำนวน 40 เคสต่อ policy และ[ผลรวมจาก Domain ใน Phase 1](../research/fcis/poc-14e/README.md#real-domain-replay) โดยแยกเป็นคนละชุด ผล Domain มีเฉพาะจำนวนจุดที่ยังสรุปไม่ได้ เวลา และหน่วยความจำ จึงยังสรุปความแม่นยำของโครงการจริงไม่ได้ การเปิดรายงานนี้ไม่สั่งสแกนซ้ำ

### เทียบ Preview 1 กับโค้ดก่อนเผยแพร่ Preview 2

[Preview 2 เผยแพร่แล้ว](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) ตัวเลขด้านล่างมาจากการทดสอบก่อนออกรุ่น

[ไฟล์เทียบสองรุ่น](../tests/product/preview2.json) วัดจากโค้ดตัวอย่างสาธารณะ ทั้งสองรุ่น build จาก source โดย Preview 1 ใช้ tag ของรุ่นนั้น ภายใต้ Strict ทั้งสองรุ่นให้ผลตรงทุกเคส ภายใต้ Pragmatic ชุดการเขียนค่าใน entity ตรงเพิ่มจาก 25 เป็น 34 จาก 34 เคส และจุดที่ควรบล็อกแต่พลาดลดจาก 2 เหลือ 0 จาก 24 เคส

ชุดการเขียนค่าใน entity เขียนขึ้นพร้อมกับการแก้ครั้งนี้ จึงบอกได้ว่าอะไรเปลี่ยน แต่ยังไม่บอกความแม่นยำกับโค้ดอื่น การรันกับ solution จริง คำตอบจากผู้รู้ domain และการทดลองใช้กับทีมยังไม่ได้ทำ ไฟล์จึงบันทึกผล pilot เป็น `undecided`

ไฟล์แบบเดี่ยวใส่ `pilot` ได้ โดย `decision` เป็น `undecided`, `adopt`, `extend` หรือ `stop` และต้องมี `reason` คนเป็นผู้ตัดสินใจเรื่องนี้ เครื่องมือเพียงแสดงผลและไม่คำนวณจากตัวเลข

### วิธีเตรียมข้อมูล

ใช้ `schema` เป็น `ch.architecture.accuracy/1` และใส่กลุ่มใน `accuracy` หรือเพิ่ม `accuracy` ข้าง `reports` ในไฟล์ทีมเดิมเพื่อแสดงทั้งสองส่วนในหน้าเดียวกัน แต่ละกลุ่มต้องระบุ `fixture`, `revision` และ `policy` ให้ชัดเจน ล็อกชุดคำตอบอ้างอิงไปพร้อมกับ revision และเปลี่ยนชื่อหรือ hash ของ policy เมื่อปรับกฎ รายการแรกใน `runs` คือรุ่นอ้างอิง ระบุ `analyzer` ไม่ซ้ำกันภายในกลุ่ม

| ข้อมูล | วิธีอ่าน |
|---|---|
| `labels` | ระบุ `reviewed` เป็นจำนวนเคสที่ตรวจคำตอบแล้ว รวมเคสที่เครื่องมือไม่แจ้งด้วย `exact` คือจำนวนเคสที่ตรงกับคำตอบทั้งหมด |
| `falsePositives / clean` | จำนวนเคสที่แจ้งผิดเทียบกับเคสที่ควรสะอาด |
| `missedViolations / requiredBlocks` | จำนวนเคสที่ควรบล็อกแต่ไม่มี error เทียบกับเคสที่ต้องบล็อกทั้งหมด รวมกรณีที่ได้เพียง warning |
| `unresolved` | จำนวน finding ที่ยังสรุปไม่ได้ แยกจากจำนวนที่แจ้งผิด |
| `performance` | ระบุเครื่องและวิธีวัดใน `runner` จำนวนรอบใน `samples` ค่ามัธยฐานของเวลาใน `medianMs` และของหน่วยความจำสูงสุดใน `medianPeakMiB` ซึ่งต้องมีค่าตั้งแต่ศูนย์ขึ้นไปและเก็บใน `decimal` ของ .NET ได้โดยไม่ต้องปัดเศษ |

หากไม่มีหลักฐานให้ละฟิลด์นั้นทั้งกลุ่ม เช่น ละ `labels` เมื่อยังไม่ได้ตรวจคำตอบ ถ้ารันไม่สำเร็จให้ใส่เฉพาะ `analyzer` และเหตุผลใน `unavailable` JSON แสดงรายการที่ขาดใน `missing` ค่า 0 หมายถึงวัดแล้วได้ศูนย์ ส่วนขีดในตารางหมายถึงไม่มีข้อมูลหรือตัวหารเป็นศูนย์ ระบบคำนวณผลต่างของคำตอบเฉพาะเมื่อจำนวนเคสและตัวหารตรงกัน และคำนวณผลต่างของเวลาและหน่วยความจำเฉพาะเมื่อใช้ runner เดียวกัน

รายงานเดี่ยวใช้ exit 0 เมื่อสร้างรายงานสำเร็จ หากข้อมูลผิดรูปแบบจะได้ `DASH001` และ exit 2 เมื่อแนบผลกับรายงานทีม ตัวเลข Benchmark จะไม่เปลี่ยนผลตรวจของ repo ดู[ข้อกำหนดและขีดจำกัด](dashboard.md#accuracy) หลีกเลี่ยงการใส่ชื่อโครงการส่วนตัวหรือข้อมูลดิบของลูกค้า

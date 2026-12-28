# Team Dashboard

[ภาพรวม](../README.md) · [CLI](cli-reference.th.md) · [CI/CD](ci-cd.th.md) · [JSON contract](#contract)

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
| PR additions | จำนวนปัญหาใหม่จาก `gate.total.added` การเปลี่ยน policy เพียงอย่างเดียวอาจต้องรีวิวแม้ไม่มีปัญหาเพิ่ม |
| เครื่องหมายขีด | ไม่มีรายงานประเภทนั้นที่ตรวจเสร็จ ผลบางส่วนจากการตรวจที่ล้มเหลวจะแสดงในรายละเอียดเท่านั้น |

PR ที่ผ่านอาจยังมีปัญหาเดิม ดู `Head` และจำนวนปัญหาเดิมในรายละเอียด สถานะรวมของทีมและของแต่ละ repo ใช้ลำดับเดียวกัน เริ่มจาก `check-failed` (2) ตามด้วย `block` (1), `review` (3) และ `pass` (0)

<a id="contract"></a>
## Snapshot contract

- A trusted collector supplies one UTF-8 JSON manifest, up to 1 MiB and 1–200 entries. Use distinct JSON files below its directory. Paths use forward slashes without symlinks, absolute paths or dot segments. Limit each report to 16 MiB and all reports together to 64 MiB.
- Keep repository names, revision labels and file paths within 256 characters. Supply at most one completed report per repository, operation and policy. An omitted policy means `architecture.yaml`. Gate revisions must match the full head SHA. For checks the collector provides provenance. The CLI cannot verify a check's revision or discover omitted repositories.
- Supported inputs are `ch.architecture/1` JSON from `check` and `gate`. A validation or baseline comparison cannot establish the same coverage. The CLI reads only local inputs. It does not clone repositories, fetch artifacts, execute project code or keep history.
- A malformed or ambiguous manifest produces `DASH001` on stderr and exits 2 without a dashboard. Missing, invalid or incompatible report files produce a visible `DASH002` failure while keeping the other reports available. Fix the listed file or regenerate it with a compatible CLI.
- The output schema is `ch.architecture.dashboard/1`. It includes `status`, `exit`, `reportCount` and `repositories[]` with their source reports. The team and repository fields `findings` and `added` are omitted when no corresponding check or gate completed. Filtering changes only the view.

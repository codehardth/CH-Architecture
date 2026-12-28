# ตัวอย่างการใช้งาน CH-Architecture

[เริ่มติดตั้ง](getting-started.th.md#install) · [เลือก policy](policy-reference.th.md) · [วิธีอ่านผล](diagnostics.th.md)

## 1. ทดสอบกฎส่งฟรีได้ทุกวัน

สมมติร้านให้ส่งฟรีทุกวันที่ 1 ตามเวลา UTC ถ้า `IsFree()` อ่าน `DateTime.UtcNow` เอง เทสต์เดียวกันอาจผ่านวันนี้และพรุ่งนี้กลับล้มเหลว คนรีวิวต้องตามหาว่ากฎนี้อ่านเวลาจากไหน แม้โค้ดจะคอมไพล์ได้ตามปกติก่อนติดตั้งตัวตรวจ

แนวทาง **Functional Core, Imperative Shell (FCIS)** แยกหน้าที่ให้ทดสอบได้ตรงจุด

```csharp
// Core ก่อนแก้ — ch-arch รายงาน FC012 ที่การอ่านนาฬิกา
public static bool IsFree() => System.DateTime.UtcNow.Day == 1;

// Core หลังแก้ — ลองส่ง 1 กับ 2 เพื่อทดสอบได้ทุกวัน
public static bool IsFree(int utcDay) => utcDay == 1;
```

**Shell** อ่านเวลาแล้วเรียก `Shipping.IsFree(System.DateTime.UtcNow.Day)` ส่วน **Core** ตัดสินจากค่าที่รับมา

[ทดลองแก้โค้ดแล้วตรวจซ้ำ](getting-started.th.md#demo) ถ้ามีปัญหาแบบนี้อยู่หลายจุด ให้ [เก็บ Baseline](baseline.th.md) หลังตรวจรายงานเต็ม

<a id="solution"></a>
## 2. ตรวจทิศทางการอ้างอิงใน Solution

สมมติทีมกำหนดให้ API เรียกใช้ Store และให้ Store อ้างถึง Core ได้เท่านั้น ลูกศรทึบคือ reference ที่อนุญาต เส้นประคือตัวอย่างการเพิ่ม reference ผิดกฎ ลองเพิ่มทีละเส้น

```mermaid
flowchart TD
    API["Web / Api"] --> Store["IO / Store"]
    Store --> Core["Domain / Core"]
    API -. "A · ข้าม Store" .-> Core
    Core -. "B · วนกลับ API" .-> API
```

เริ่มจากโฟลเดอร์ใหม่บน .NET SDK 10 หรือ 11 ที่ติดตั้ง [Product CLI](getting-started.th.md#install) แล้ว ตัวอย่างใช้ class library ทั้งสามตัวเพื่อแยกปัญหา reference ออกจากการทำงานของเว็บ

```bash
dotnet new classlib -n Core -o Domain
dotnet new classlib -n Store -o IO
dotnet new classlib -n Api -o Web
dotnet new sln -n Shop --format slnx
dotnet sln Shop.slnx add Domain/Core.csproj IO/Store.csproj Web/Api.csproj
dotnet add IO/Store.csproj reference Domain/Core.csproj
dotnet add Web/Api.csproj reference IO/Store.csproj
dotnet restore Shop.slnx -m:1
ch-arch init --template solution --solution Shop.slnx --policy solution.yaml
ch-arch validate --policy solution.yaml
ch-arch check --policy solution.yaml
```

รอบแรก `validate` ผ่าน แต่ `check` คืน 1 พร้อม `AR004` สองรายการ เพราะ `init` เริ่มด้วย `allowProjects: []` ทุกโปรเจกต์ ใส่ [กฎอนุญาตสองเส้นนี้](policy-reference.md#solution-dependencies) ใน `solution.yaml` ตรวจซ้ำแล้วควรได้ 0 จากนั้นลองตัวอย่างด้านล่างทีละชุดโดยปิด `set -e` ใน shell ทดลอง เพราะตั้งใจให้พบปัญหา

**A · เพิ่มเส้นที่ข้าม Store** แม้ API จะเข้าถึง Core ทางอ้อมอยู่แล้ว การเพิ่ม reference โดยตรงจะได้ `AR004`

```bash
dotnet add Web/Api.csproj reference Domain/Core.csproj
ch-arch check --policy solution.yaml --format json
dotnet remove Web/Api.csproj reference Domain/Core.csproj
```

**B · ทำให้เกิดวงจร** Core → API → Store → Core ทำให้ได้ทั้ง `AR004` และ `AR002` หากอนุญาตเส้นใหม่นี้ใน policy จะยังพบวงจรอยู่ วิธีแก้คือตัด reference ที่ย้อนกลับ

```bash
dotnet add Domain/Core.csproj reference Web/Api.csproj
ch-arch check --policy solution.yaml --format json
dotnet remove Domain/Core.csproj reference Web/Api.csproj
ch-arch check --policy solution.yaml
```

<a id="legacy"></a>
## 3. เริ่มตรวจระบบเก่าที่ยังแก้ไม่ครบ

สมมติร้านต้องใช้เวลาหนึ่งรอบพัฒนาเพื่อย้ายการอ่านข้อมูลไปที่ Store ระหว่างนี้ `Web/Api.csproj` ยังอ้างถึง `Domain/Core.csproj` โดยตรง ลองทำต่อจาก [ข้อ 2](#solution) เมื่อ `check` ผ่านและเหลือเฉพาะสองเส้นที่อนุญาต

```bash
dotnet add Web/Api.csproj reference Domain/Core.csproj
ch-arch check --policy solution.yaml --format html > before.html
```

คำสั่งสุดท้ายควรคืน 1 เปิด `before.html` แล้วค้นหา `AR004` จะพบต้นทาง API และปลายทาง Core ให้เลือกวิธีตามสิ่งที่ทีมต้องการตัดสิน

```mermaid
flowchart TD
    Q{"ทีมต้องการตรวจอะไร"}
    Q -->|หนี้เดิมเพิ่มไหม| B["baseline diff"]
    Q -->|PR เพิ่มอะไร| G["gate"]
    Q -->|ต้องให้ check ผ่านชั่วคราว| E{"ยกเว้นได้หรือไม่"}
    B --> Count["เทียบกับ snapshot"]
    G --> Commits["เทียบ merge base กับ head"]
    E -->|ได้| Permit["ระบุจุด เหตุผล และวันหมดอายุ"]
    E -->|ไม่ได้| Fix["แก้โค้ดหรือ reference"]
```

### ติดตามปัญหาเดิมด้วย Baseline

หากทีมต้องการเห็นปัญหาเดิมในรายงานเต็มต่อไป ให้ตรวจรายการแล้วสร้าง snapshot ครั้งเดียว ใช้ชื่อไฟล์ใหม่และเก็บไฟล์ไว้ใน Git

```bash
ch-arch baseline create --policy solution.yaml --baseline shop.baseline.json
ch-arch baseline diff --policy solution.yaml --baseline shop.baseline.json
```

รอบนี้ `check` ยังบล็อก แต่ `diff` คืน 0 เพราะมี `1 existing` และ `0 added` เมื่อเอา reference ออกแล้ว `diff` จะรายงาน `1 resolved` จึงค่อยรัน `ch-arch baseline update --policy solution.yaml --baseline shop.baseline.json` และรีวิวไฟล์ที่เปลี่ยน ดู [ตัวอย่างเพิ่มปัญหาในเมธอดเดิม](baseline.th.md) ส่วน [gate](ci-cd.th.md#pull-request-gate) สแกนสอง commit ใหม่ จึงไม่ใช้จำนวนที่ทีมบันทึกไว้ใน snapshot

<a id="exception"></a>
### อนุญาตเฉพาะเส้นที่ต้องใช้ระหว่างย้ายระบบ

เริ่มจากกรณีที่ `before.html` แสดง `AR004` โดยยังมีเส้น API → Core อยู่ วิธีนี้ใช้ได้โดยไม่ต้องสร้าง baseline

เพิ่มส่วนต่อไปนี้ท้าย `solution.yaml` ให้ `exceptions` อยู่ระดับเดียวกับ `projects` คง `allowProjects` เดิมไว้ เลือกวันสิ้นสุดที่ทีมตกลงกัน หากวันที่ในตัวอย่างผ่านไปแล้วให้เปลี่ยนก่อนทดลอง

```yaml
exceptions:
  - rule: AR004
    project: Web/Api.csproj
    target: Domain/Core.csproj
    reason: "SHOP-42 ย้ายการอ่านข้อมูลจาก API ไปที่ Store"
    expires: "2027-03-31"
```

```bash
ch-arch validate --policy solution.yaml --format json
ch-arch check --policy solution.yaml --format html > exception.html
```

| จังหวะที่ตรวจ | ผลที่ควรเห็นเมื่อไม่มีปัญหาอื่น |
|---|---|
| `validate` ก่อนหมดอายุ | `configured` ยืนยันรูปแบบและวันที่ ยังไม่ได้ตรวจ reference |
| `check` ขณะยังมีเส้น API → Core | exit 0 และ `applied` ใน Evidence ของ `exception.html` ยังเปิดดู `AR004` ที่ยกเว้นได้ |
| เอาเส้นออกขณะที่ข้อยกเว้นยังใช้ได้ | exit 0 และ `unused` ให้ลบข้อยกเว้นออกจาก policy |
| เก็บข้อยกเว้นตัวอย่างไว้ถึง 1 เมษายน 2027 ตาม UTC | `SPEC008` และ exit 2 แม้เลิกใช้เส้นนี้แล้ว |

เมื่องาน SHOP-42 เสร็จ ให้ตรวจว่าไม่ต้องใช้ข้อยกเว้นแล้ว

```bash
dotnet remove Web/Api.csproj reference Domain/Core.csproj
ch-arch check --policy solution.yaml --format json
```

ลบรายการ `SHOP-42` ออก ถ้าไม่มีรายการอื่นให้ลบคีย์ `exceptions` ด้วย แล้วรัน `ch-arch check --policy solution.yaml` อีกครั้งก่อน commit เมื่อเปรียบเทียบกับ commit ที่มีข้อยกเว้นอยู่ การเปลี่ยน policy จะทำให้ `gate` รายงาน `GATE003` เพื่อให้คนตรวจ หากลบเฉพาะข้อยกเว้นแต่ยังคง reference ไว้ `gate` จะนับเป็นปัญหาเพิ่ม

**ข้อจำกัด** ข้อยกเว้นครอบคลุม `AR004` ทีละคู่หรือคำเตือน Core [บางประเภท](policy-reference.th.md#exceptions) เท่านั้น วงจร `AR002` และการอ่านเวลาโดยตรงที่ผิดกฎ `FC012` ยังต้องแก้ หากใช้ baseline ร่วมด้วย จำนวนที่ลดลงอาจเกิดจากข้อยกเว้นที่เพิ่งมีผล ให้ตรวจหลักฐานก่อนสรุปว่าแก้โค้ดแล้ว

## 4. เมื่อรับคำสั่งซื้อ ใครตัดสินใจ ใครบันทึกผล

กรณีนี้เป็น **งานวิจัย POC-04** ซึ่งตรวจการใช้ type และการจัดการ Union เพิ่มเติมจากขอบเขต Product ใช้ checkout ของ CH-Architecture และไฟล์ YAML ที่มากับ POC แยกจากแอปร้านค้าในข้อ 2

ใน [ตัวอย่างสามเลเยอร์](../research/fcis/poc-04/README.md) [Shell](../research/fcis/poc-04/Demo/Shell/Program.cs) ส่งคำสั่งซื้อให้ [Core](../research/fcis/poc-04/Demo/Core/Orders.cs) ตัดสินจากยอดเงินหน่วยเซนต์ แล้วนำผลที่ได้ไปบันทึกใน [Outbox](../research/fcis/poc-04/Demo/Infrastructure/Outbox.cs) ที่เก็บข้อมูลในหน่วยความจำ

```mermaid
sequenceDiagram
    participant S as Shell
    participant C as Core
    participant I as Infrastructure
    S->>C: Orders.Decide(order)
    alt ยอดไม่เกิน 0
        C-->>S: RejectOrder
    else ยอด 1–100,000
        C-->>S: SaveOrder
    else ยอดเกิน 100,000
        C-->>S: RequestReview
    end
    S->>I: Outbox.Send(id, message)
    I-->>S: คืนข้อความที่บันทึกไว้
```

เช่น ยอด 100,001 เซนต์ทำให้ Core คืน `RequestReview` จากนั้น Shell ส่งข้อความ `review` ไปยัง Outbox ทีมจึงทดสอบเกณฑ์ยอดเงินได้โดยไม่ต้องสร้าง Outbox

## Try the gate

ทดลองตรวจระบบรับคำสั่งซื้อสามเลเยอร์จาก root ของ CH-Architecture บน Linux ที่มี Python 3.12 และ .NET SDK 11.0.101 ใช้ repo ฉบับเต็มที่เชื่อถือได้ เพราะ MSBuild รันคำสั่งของโปรเจกต์ได้ ตัวอย่างนี้มี [policy ของตัวเอง](../research/fcis/poc-04/architecture.yaml) และรันได้โดยไม่ต้องติดตั้ง CLI

```bash
cd research/fcis/poc-04
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 gate.py --json
```

ตัวอย่างเดิมควรได้ `"status": "pass"` และ `diagnostics` เป็นรายการว่าง ลองเทียบ `projectReferences` กับ `observedUses` เพื่อดูความต่างระหว่างสิ่งที่โปรเจกต์อ้างถึงกับสิ่งที่โค้ดใช้จริง ใน [กรณี forbidden-unused](../research/fcis/poc-04/results/outcomes.md) Core อ้างถึง Infrastructure โดยไม่ได้เรียกใช้เลย จึง build ผ่าน แต่ตัวตรวจรายงาน AR004 ให้ลบ reference ที่ผิดกฎออก

ตัวตรวจแยกผลเป็นผ่าน (0) บล็อก (1) ตรวจไม่ครบ (2) และต้องให้คนรีวิว (3) อ่าน [policy](../research/fcis/poc-04/architecture.yaml) และ [ข้อจำกัดของขอบเขต](../research/fcis/poc-04/README.md#limits) ก่อนนำผลไปใช้ การตรวจที่ไม่พบปัญหายังพิสูจน์ไม่ได้ว่าทุกเส้นทางเป็น pure

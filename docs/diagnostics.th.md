# อ่านผลตรวจและแก้ปัญหา

[CLI](cli-reference.th.md) · [Policy](policy-reference.th.md) · [Baseline](baseline.th.md) · [ตัวอย่างที่ลองได้](getting-started.th.md#demo) · [English](diagnostics.md)

เริ่มจาก `status` และ `exit` ของ `check` แล้วดู `covered` และ `diagnostics` ถ้ารายงานมีหลายระดับ ลำดับที่ใช้ตัดสินคือ `check-failed` ก่อน `block` ก่อน `review` ก่อน `pass` ตัวเลข exit ใช้ระบุสถานะเท่านั้น

| รหัสหรืออาการ | ตรวจอะไรต่อ |
|---|---|
| `FC012` | ดู[คำแนะนำเรื่องเวลา](#clock-read) หรือ API หรือการเขียนค่าที่ถูกชี้ ลองส่งค่าที่ต้องใช้เข้ามา หรือคืนผลให้ Shell นำไปทำงานต่อ |
| `FC012U` | เช่น `f()` ที่รับ `Func<int>` มาจากผู้เรียก ให้ตามดูว่า callback ทำอะไร ถ้าทำได้ให้ส่งผลลัพธ์เข้ามาแทน การตั้ง `unresolved: block` จะเปลี่ยนผลที่ต้องรีวิวเป็นการบล็อก |
| `FC012M` | ใน Pragmatic ให้ตรวจว่าการเปลี่ยนสถานะของ entity มีผลกับผู้ใช้รายอื่นหรือทำให้กฎของ entity ผิดหรือไม่ |
| `FC012G` | ตรวจชื่อและจำนวนปัญหาของ [source generator](#generated-code) ก่อนยอมรับ generator นั้น |
| `CLI002` หรือ `SPEC000` | ตรวจโฟลเดอร์ปัจจุบัน ตำแหน่ง YAML และ path ของโปรเจกต์ ถ้ามีหลายโปรเจกต์ ให้ระบุ `--project` ตอน init |
| `AR002` | ไล่ตามวงจรที่รายงานแล้วตัด reference ที่ทำให้ย้อนกลับมายังโปรเจกต์ต้นทาง |
| `AR004` | ดูชื่อโปรเจกต์ปลายทางในข้อความ ตรวจ `ProjectReference` และไฟล์ import แล้วลบ reference ที่ผิดทิศทาง หรือทบทวนสิทธิ์ใน `allowProjects` กับทีม |
| `AR006` | สำหรับ solution ให้ตรวจว่าอ่าน MSBuild ของทุกโปรเจกต์ได้และใช้ target เดียว ถ้า `gate` แจ้งว่า `Package restore failed` ให้ตรวจว่า build ในโฟลเดอร์ชั่วคราวเข้าถึง package feed และ credentials ได้ แล้วลอง `dotnet restore` กับ solution เดียวกัน สำหรับ Core ให้รัน Release build ของโปรเจกต์ที่เลือก ตรวจเวอร์ชันแพ็กเกจกับ `ch-arch --version` และตรวจว่าไม่มีการปิด analyzer หรือซ่อนผลด้วย pragma |
| restore หาแพ็กเกจไม่เจอ | รัน `dotnet nuget list source` ใน root แอป ตรวจว่าไฟล์ยังอยู่และ `NuGet.Config` ที่มี `<clear />` ไม่ได้ตัด source ออก หากถูกตัด ให้เพิ่ม source ใน config ที่แอปใช้งาน |
| `SPEC001` / `SPEC002` | ใช้ YAML เอกสารเดียว ไม่ใช้ tag, anchor, alias หรือ merge key และลบคีย์ที่ซ้ำ |
| `SPEC003` / `SPEC004` | ตรวจคีย์ที่ขาดหรือเกิน รูปแบบค่า path และรายชื่อสมาชิกของ solution ใช้ `version: 1` โดยไม่ใส่เครื่องหมายคำพูด |
| `SPEC006` | ลบรายการซ้ำในรายชื่อ entity, generator, โปรเจกต์ หรือปลายทางที่อนุญาต |
| `SPEC007` | ตรวจชื่อเต็มและตัวพิมพ์ของ entity ใน Pragmatic ถ้าไม่ตรงกับชนิดที่รองรับจะต้องรีวิว |
| `SPEC008` | [ข้อยกเว้นหมดอายุ](policy-reference.th.md#ข้อยกเว้นชั่วคราว) ตรวจตำแหน่งใน YAML แล้วลบออกหรือรีวิวเหตุผลกับวันสิ้นสุดใหม่ |
| `CLI001` | ตรวจชื่อและลำดับ option ด้วย `ch-arch --help` เช่น baseline รองรับเฉพาะ text และ JSON |
| `CLI003` | ตรวจข้อความของ MSBuild, การอ่านไฟล์, target framework และความขัดแย้งของเวอร์ชันตอน init |
| `CLI004` | ตรวจว่า baseline มีอยู่สำหรับ diff หรือ update ใช้ชื่อไฟล์ใหม่สำหรับ create และตรวจว่า policy, project และชุดกฎตรงกับตอนสร้าง |
| `GATE001` | ตรวจว่า Git ใช้งานได้ มีประวัติครบและใช้ SHA เต็มของ commit ทั้งสองฝั่ง |
| `GATE002` | ตรวจว่ามี policy ที่ path เดียวกันและใช้ profile เดียวกันทั้งสอง commit หากเพิ่งเริ่มใช้ policy ให้รัน `check` ใน PR แรก |
| `GATE003` | ตรวจ diff ของ policy รวมถึงคอมเมนต์และการขึ้นบรรทัดใหม่ กฎที่เปลี่ยนอาจซ่อนปัญหาหรือทำให้รายการเก่าถูกนับเป็นรายการเพิ่ม ดู [วิธีอ่านผล gate](ci-cd.th.md#pull-request-gate) |
| `DASH001` | อ่าน[ไฟล์รายชื่อของทีม](dashboard.th.md)ไม่ได้หรือข้อมูลขัดแย้งกัน แก้ไฟล์นี้ก่อน เพราะยังไม่มีการสร้าง Dashboard |
| `DASH002` | รายงานหนึ่งไฟล์ขาด เสียหาย หรือมาจาก revision อื่น ดูเหตุผลในข้อความ แล้วสร้างรายงานใหม่หรือแก้รายการในไฟล์รายชื่อ |

<a id="writes"></a>
## FC012 จากการเขียนค่า

`adopt` บอกว่าการเขียนแต่ละจุดไปถึงอะไร เฉพาะสองแบบแรกเท่านั้นที่เปลี่ยนเป็น `FC012M` ได้ และต้องอยู่ในเมธอดปกติของคลาสระดับบนสุดที่ไม่เป็น generic ซึ่ง policy ระบุชื่อไว้

| หมวด | สิ่งที่ถูกเขียน |
|---|---|
| `self-write` | field หรือ automatic property ที่คลาสประกาศเอง ใน object ของตัวเอง |
| `inherited-write` | ที่เก็บค่าแบบเดียวกันใน base class ของโปรเจกต์เดียวกัน ใน object ของตัวเอง |
| `own-member-write` | object ของตัวเอง แต่ยืนยันไม่ได้ว่าเป็นที่เก็บค่าธรรมดา เช่น setter แบบ virtual หรือเขียนเอง, partial หรือ `ref` property, สมาชิกของ field ที่เป็น struct, parameter ของ constructor ที่ถูกเก็บไว้ใช้, base class จากโปรเจกต์อื่น, lambda ที่อาจรันทีหลัง หรือ `+=` หรือ `++` ที่ใช้ operator หรือ conversion จากโปรเจกต์อื่น |
| `member-object-write` | object ที่ตัวเองอ้างถึง อาจเป็นลูกหรือ aggregate อื่น รวมถึง instance operator ของ C# 14 เช่น `wallet += 1` ซึ่งแก้ object นั้น |
| `other-object-write` | parameter, object ในตัวแปร หรือ object อื่น |
| `static-write` | ค่า static หรือ object ที่เข้าถึงผ่านค่า static |

หมวดเป็นคำอธิบายเท่านั้น ไม่เปลี่ยนผลตรวจ การระบุ base class ใน policy ไม่ครอบคลุมคลาสที่สืบทอดไป เมื่ออัปเกรดจาก v0.1.0-preview.1 ผลของ Pragmatic จะเปลี่ยนบางจุด และ baseline จะแสดงจุดเดิมเป็นหายหนึ่งและเพิ่มหนึ่ง

- `inherited-write` เปลี่ยนจาก `FC012` เป็น `FC012M`
- `+=` หรือ `++` ที่ใช้ instance operator ของ C# 14 หรือใช้ operator หรือ implicit conversion จากโปรเจกต์ที่ไม่ได้วิเคราะห์ เปลี่ยนจาก `FC012M` เป็น `FC012` เพราะอาจแก้มากกว่าตัว entity จึงกลับมาบล็อก ส่วน operator ของชนิดค่าใน framework เช่น `DateTimeOffset` ไม่ได้รับผลกระทบ

<a id="clock-read"></a>
## FC012 เมื่อ Core อ่านเวลา

ถ้า `Order.IsDue` อ่าน `DateTime.UtcNow` ผลจาก `check` และ `gate` จะระบุชื่อเมธอดและ property ที่ Roslyn ตรวจพบ พร้อมบอกผลกระทบที่อาจเกิดขึ้น เช่น ค่าที่ส่งเข้าเหมือนกันอาจได้ผลต่างกันเมื่อเลยกำหนดเวลา การตรวจโค้ดเพียงอย่างเดียวยังบอกไม่ได้ว่าระบบเรียกเส้นทางนี้จริงหรือธุรกิจนับเวลาที่ตรงกับกำหนดอย่างไร

ตัวอย่างนี้ถือว่าถึงกำหนดเมื่อเวลาเท่ากับหรือเกินจุดตัด ให้ Shell อ่านเวลา UTC แล้วส่งค่าเข้า Core

```csharp
// Core
public static bool IsDue(DateTime cutoff, DateTime nowUtc) => nowUtc >= cutoff;

// ในเมธอดของ Shell
var due = Order.IsDue(cutoff, DateTime.UtcNow);
```

ทดสอบด้วยเวลาคงที่ก่อนกำหนดหนึ่ง tick ตรงกำหนด และหลังกำหนดหนึ่ง tick ผลที่คาดหวังของตัวอย่างนี้คือ `false`, `true`, `true` ตรวจเงื่อนไขทางธุรกิจของระบบก่อนใช้ตัวอย่าง

| จุดที่ตรวจพบ | สิ่งที่ควรตรวจเพิ่ม |
|---|---|
| `DateTime.UtcNow`, `DateTimeOffset.UtcNow` | อ่านเวลา UTC ครั้งเดียวต่อการตัดสินใจและคงชนิดข้อมูลเดิม |
| `DateTime.Now`, `DateTimeOffset.Now` | ยืนยันเขตเวลาและ offset กับผู้เรียก แล้วทดสอบเวลาเดียวกันบนเครื่องที่ตั้งเขตเวลาต่างกัน |
| `DateTime.Today` | ส่งวันที่ตามเขตเวลาธุรกิจ ทดสอบก่อนและหลังเที่ยงคืนในช่วงที่วันที่ UTC ต่างจากวันที่ธุรกิจ |

อ่านคำแนะนำจาก `diagnostics[].guidance` ใน JSON หรือ `runs[].results[].properties.guidance` ใน SARIF ได้ที่ [รายละเอียดฟิลด์](diagnostics.md#clock-read) ส่วน CLI, HTML, Dashboard และ VS Code Problems แสดงข้อมูลเดียวกันโดยไม่แก้โค้ดให้เอง ผลแบบสรุปแสดงคำแนะนำเฉพาะจุดแรกของกลุ่ม

ถ้าอ่านเวลาในฟังก์ชันซ้อน ฟิลด์ `member` จะแสดงทั้งเมธอดที่ครอบอยู่และชื่อ local function หรือคำว่า `anonymous function` ตรวจจังหวะที่เรียกฟังก์ชันก่อนย้ายจุดอ่านเวลา เพราะ callback ที่ทำงานภายหลังอาจต้องรับเวลาใหม่ทุกครั้ง

โค้ดที่ generator สร้างขึ้น การเรียกที่ระบุปลายทางไม่ได้ การอ้างชื่อใน `nameof` และ lambda ที่แปลงเป็น expression tree จะไม่มีคำแนะนำเรื่องเวลา เพราะตัวแปล query อาจแปลงนิพจน์โดยไม่เรียก getter ใน .NET กฎเดิมยังแจ้ง `FC012` ได้ เงื่อนไขของ baseline, exception และ exit code คงเดิม

Dashboard และ VS Code ยังอ่านรายงานเก่าที่ไม่มีคำแนะนำได้ และจะรับคำแนะนำเรื่องเวลาเฉพาะเมื่อข้อมูลครบ เป็นข้อผิดพลาดระดับ error ของ FC012 และชื่อ property ตรงกับข้อความที่ตรวจพบ หากข้อมูลเสริมทำให้เกินขนาดที่ adapter รับได้ หรือทำให้ JSON เกินเพดาน 16 MiB ของ Dashboard ตัว CLI จะละคำแนะนำในทุกรูปแบบเพื่อเก็บรายการปัญหาไว้ก่อน โดยยังใช้[ข้อจำกัดของรายงานขนาดใหญ่](#large-reports) ตามเดิม

<a id="effect-guidance"></a>
## คำแนะนำเพิ่มเติม 5 กลุ่ม

ดูข้อมูลใน JSON และ SARIF ตรงฟิลด์เดียวกับ[ตัวอย่างการอ่านเวลา](#clock-read) ระบบยังใช้กฎและ exit code เดิม โดยเพิ่มคำแนะนำหลังเปรียบเทียบ baseline ตรวจข้อยกเว้น และคัดรายการสำหรับ PR แล้ว

| กลุ่ม | หลักฐานที่พบใน Core | แนวทางแก้และทดสอบ |
|---|---|---|
| `id-generation` | เรียก `Guid.NewGuid()` หรือ `Guid.CreateVersion7` ทั้งสองรูปแบบ | สร้าง ID ใน Shell แล้วลองส่งคำสั่งเดิมซ้ำด้วย ID เดิม |
| `randomness` | เรียก `System.Random.Next`, `NextInt64`, `NextSingle`, `NextDouble` หรือ `NextBytes` | ส่งค่าที่สุ่มแล้วเข้า Core และทดสอบค่าทั้งสองด้านของเกณฑ์ การอ่าน `Random.Shared` อย่างเดียวยังไม่ได้สุ่มค่า |
| `external-mutation` | พบการเรียกเมธอดที่แก้ไข `List<T>` และตามที่มาถึงข้อมูลภายนอกได้ | คืนรายการเปลี่ยนแปลงให้ Shell นำไปใช้ครั้งเดียว ทดสอบว่าคำนวณซ้ำแล้วข้อมูลต้นทางยังคงเดิม ถ้าเป็นลิสต์ภายในหรือยังระบุเจ้าของไม่ได้จะไม่มีคำแนะนำกลุ่มนี้ |
| `mutable-global-state` | ประกาศหรืออ้างถึงฟิลด์ static ที่เปลี่ยนค่าได้ หรือประกาศ property แบบ static ที่มี setter | ส่งค่าที่ต้องใช้เข้า Core ลองสลับอัตราสองค่าแล้วกลับมาใช้อัตราแรก |
| `unresolved-call` | พบ FC012U เมื่อเรียกเมธอดที่ต้องเลือก implementation ขณะรัน เช่น interface หรือ delegate | ตรวจ implementation และตัวแปรที่จับไว้ ถ้าต้องอ่านข้อมูลภายนอก ให้ Shell อ่านเฉพาะเมื่อจำเป็น |

การพบ FC012U ยังไม่ยืนยันว่ามีผลข้างเคียง คำแนะนำนี้ใช้ได้ทั้ง `unresolved: review` และ `unresolved: block` หาก `Price` เป็นเมธอด virtual กฎเดิมอาจรายงานทั้ง `base.Price()` และ `source.Price()` แต่เฉพาะการเรียกแบบ virtual ผ่าน `source` จะได้คำแนะนำเรื่องการเลือก implementation ส่วน `base.Price()` และการเรียกเมธอด static ที่มี implementation บน interface โดยตรงมีเป้าหมายแน่นอนอยู่แล้ว

คลาสจะเรียก constructor ของคลาสแม่เสมอ แม้ในโค้ดไม่ได้เขียน `: base()` กฎจะรายงานการเรียกนี้ที่ชื่อ constructor หรือที่ชื่อคลาสถ้าไม่ได้เขียน constructor เช่น `class Dice : Random { }` จะได้ FC012 ส่วนคลาสแม่จากโปรเจกต์อื่นหรือ library ที่กฎไม่รู้จักจะได้ FC012U เหมือนตอนเขียน `: base()` เอง

การเก็บ `Guid.NewGuid` ไว้ใน delegate กับการเรียก `Guid.NewGuid()` อาจได้ FC012 เหมือนกัน แต่เฉพาะการเรียกจริงจะได้คำแนะนำเรื่อง ID โค้ดจาก generator, `nameof` และ lambda ใน expression tree จะไม่มีคำแนะนำเรื่องการเรียกเมธอด

ใช้ Dashboard รุ่นที่ตรงกับ CLI และ VS Code extension ตั้งแต่ 0.1.2 เพื่ออ่านคำแนะนำใหม่ ทั้งคู่ยังอ่านรายงานเดิมที่ไม่มีคำแนะนำได้ ดู[การทดสอบตัวอย่างจากแพ็กเกจ](../tests/product/effect_guidance.py)

<a id="large-reports"></a>
## เมื่อรายงานมีหลายพันรายการ

สำหรับ Core หากข้อมูลที่ process ลูกส่งกลับเกิน 16 MiB ตัวตรวจจะพยายามสรุปโดยรวมรายการตามไฟล์ รหัส ระดับความรุนแรง และชนิดเจ้าของที่เกี่ยวข้อง เก็บตำแหน่งแรกของแต่ละกลุ่ม ถ้าส่งหลักฐานที่ครบถ้วนไม่ได้ ผลจะเป็น `check-failed`

| ข้อมูล | JSON จาก `check` | SARIF |
|---|---|---|
| สถานะ | `status`, `exit` | `runs[0].properties.status`, `runs[0].invocations[0].exitCode` |
| รายการ | `diagnostics[]` | `runs[0].results[]` |
| จำนวนในกลุ่ม | `count` ถ้ามี | `occurrenceCount` ถ้ามี |
| สรุปจาก compiler | `summary.findings`, `summary.entries` | `runs[0].properties.summary` |
| กราฟ Solution ที่ตรวจครบ | `projects` | `runs[0].properties.projects` |
| ข้อยกเว้นชั่วคราว | `exceptions` ถ้า policy มีรายการ | `runs[0].properties.exceptions` |

เช่น หาก `summary.findings` เป็น 12,000 และ `summary.entries` เป็น 30 แปลว่า 30 กลุ่มนั้นแทนปัญหาจาก compiler 12,000 จุด ดูรายการจากกฎอื่น เช่น `AR004` และส่วน `generated` แยกด้วย เพราะ CLI ประกอบผลเหล่านี้เพิ่มภายหลัง ไม่ควรใช้ขนาด array แทนจำนวนปัญหาทั้งหมด [ดูวิธีสร้างรายงาน](../src/product/Cli/Adapter.cs)

การสแกนเพื่อทำ baseline ใช้เพดาน 64 MiB และต้องได้ข้อมูลรายจุด คำสั่ง `check` ที่ policy มีข้อยกเว้นสำหรับคำเตือนใน Core ก็เช่นกัน หากเหลือเฉพาะผลสรุป CLI จะปฏิเสธการเทียบหรือเขียนไฟล์ด้วย exit 2 ให้ทยอยแก้กลุ่มใหญ่แล้วลองใหม่

## Generated code

เมื่อปัญหามาจากโค้ดที่ source generator สร้าง CLI จะรวมเป็น `FC012G` ต่อ generator รายงานชื่อ จำนวน และตำแหน่งตัวอย่าง ภายใต้ `unresolved: review` จะได้ผล review ถ้าไม่มีปัญหาที่รุนแรงกว่า ตรวจ generator ก่อนยอมรับโดยใช้ชื่อ assembly ใน policy เช่น

```yaml
acceptedGenerators: [System.Text.RegularExpressions.Generator]
```

เมื่อยอมรับ generator แล้ว จำนวนปัญหายังคงแสดงในรายงานทุกแบบ แต่ไม่มีผลต่อผลตัดสิน ส่วน generator อื่นยังต้องผ่านการรีวิว หรือจะถูกบล็อกถ้าเลือก `unresolved: block`

เฉพาะไฟล์ที่ compiler สร้างไว้ในไดเรกทอรีของ generator เท่านั้นที่ใช้กฎนี้ได้ การใส่หัวไฟล์ `<auto-generated>` ไม่มีผล หากนำไฟล์ที่ใช้คอมไพล์ไปวางในไดเรกทอรีนั้นเอง หรือปิด `FC012G` จะได้ `check-failed` พร้อมรหัส `AR006`

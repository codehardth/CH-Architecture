# เริ่มใช้ CH-Architecture กับโปรเจกต์ C#

[ภาพรวม](../README.md) · [ติดตั้ง](#install) · [ลองกับแอปตัวอย่าง](#demo) · [ใช้กับแอปของทีม](#adopt) · [ตรวจ solution](#solution) · [อ่านผล](#results) · [ใช้ใน CI](#ci)

สมมติร้านมีโปรส่งฟรีทุกวันที่ 1 ตามเวลา UTC ทีมต้องการทดสอบทั้งวันที่ได้และไม่ได้สิทธิ์ โดยไม่ต้องรอให้วันที่เปลี่ยน ถ้าโค้ดตัดสินสิทธิ์อ่านนาฬิกาเอง เวลาจะกลายเป็นข้อมูลที่มีผลต่อคำตอบแต่ผู้เรียกกำหนดไม่ได้

ในคู่มือนี้เราจะใช้ `ch-arch` หาจุดที่อ่านนาฬิกา ย้ายการอ่านไปที่ **Shell** ซึ่งติดต่อกับระบบภายนอก แล้วให้ **Core** ซึ่งเก็บกฎธุรกิจรับวันเป็นตัวเลข ผลที่ควรเห็นคือ `pass → block → pass`

> มีโปรเจกต์อยู่แล้วให้ [ติดตั้ง](#install) แล้วข้ามไป [ใช้กับแอปของทีม](#adopt) ได้เลย ถ้าต้องการตรวจว่าโปรเจกต์ไหนอ้างถึงกันได้ ให้ไปที่ [ตรวจ solution](#solution)

<a id="install"></a>
## 1. ติดตั้ง CLI และเตรียม analyzer

ตัวอย่างใช้ Bash และ Python 3 บน Linux กับ .NET SDK 10 หรือ 11 ตรวจด้วย `dotnet --version` จากโฟลเดอร์ที่จะทำงาน เพราะ `global.json` อาจเลือก SDK ต่างจากที่อื่น ใช้เฉพาะโค้ดและแพ็กเกจที่เชื่อถือได้ เพราะ MSBuild รันคำสั่งในโปรเจกต์และไฟล์ที่ import ได้

1. ลงชื่อเข้าใช้ GitHub แล้วเปิด [CH-Architecture product](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml) เลือก run ที่สำเร็จบน `main` และดาวน์โหลด **CH-Architecture-product** ในส่วน Artifacts
2. แตกไฟล์ให้ `$HOME/ch-product` มี `manifest.json` และไฟล์ `.nupkg` สองไฟล์จาก run เดียวกันโดยตรง ได้แก่ `CH.Architecture` สำหรับคำสั่ง CLI และ `CH.Architecture.Purity` สำหรับ Roslyn analyzer ที่ทำงานตอน build ใช้โฟลเดอร์ใหม่ที่เก็บไว้ได้ตลอด เพราะ NuGet ต้องใช้ตอน restore
3. รันชุดคำสั่งนี้ครั้งแรกเพื่อเพิ่ม NuGet source ระดับผู้ใช้และติดตั้ง CLI แบบ global รุ่น preview นี้ใช้ไฟล์แพ็กเกจในเครื่อง ยังไม่มีรุ่นเผยแพร่บน NuGet.org

```bash
feed="$HOME/ch-product"
version=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["version"])' "$feed/manifest.json")
dotnet nuget add source "$feed" --name ch-product
dotnet tool install --global CH.Architecture --source "$feed" --version "$version"
export PATH="$HOME/.dotnet/tools:$PATH"
ch-arch --version
```

เก็บเลขเวอร์ชันที่พิมพ์ออกมาไว้ใช้ใน CI ถ้าเปิด terminal ใหม่แล้วหา `ch-arch` ไม่เจอ ให้รันบรรทัด `export PATH` อีกครั้ง หากติดตั้งไว้แล้ว ให้ตรวจเวอร์ชันก่อนอัปเดต เพราะ CLI และ analyzer ต้องตรงกัน

หากยังไม่มี artifact บน `main` หรือ artifact หมดอายุ ผู้พัฒนาที่มี SDK ทั้งสองรุ่นสามารถ [สร้างและทดสอบแพ็กเกจจากซอร์ส](product.md#build-and-test) แล้วใช้ไฟล์จาก `../ch-feed` แทน

<a id="demo"></a>
## 2. ลองให้ตัวตรวจจับปัญหา แล้วแก้ให้ผ่าน

ใช้โฟลเดอร์ใหม่แยกจากแอปจริง ตัวอย่างถัดไปจะเขียนไฟล์ `Shipping.cs` สองครั้ง ให้รันทีละชุดใน terminal เดียวกัน

### เริ่มจากโปรเจกต์ที่ไม่มีปัญหา

```bash
mkdir -p "$HOME/ch-arch-demo"
cd "$HOME/ch-arch-demo"
dotnet new classlib -n Shop.Core -o src/Shop.Core
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
ch-arch check
```

ควรเห็น `pass · src/Shop.Core/Shop.Core.csproj · 0 diagnostic(s)` ถ้าได้ `check-failed` ให้ [แก้ปัญหาการตั้งค่า](#results) ก่อนทดลองต่อ

### ใส่กฎที่อ่านเวลาจากใน Core

```bash
cat > src/Shop.Core/Shipping.cs <<'CS'
public static class Shipping
{
    public static bool IsFree() => System.DateTime.UtcNow.Day == 1;
}
CS
ch-arch check
echo "$?"
```

รอบนี้ตั้งใจให้คำสั่งคืน exit code 1 ถ้าใช้สคริปต์ที่เปิด `set -e` ให้รันขั้นตอนนี้แยกจากสคริปต์

```text
src/Shop.Core/Shipping.cs(3,36): error FC012: Restricted API: System.DateTime.UtcNow. Pass values to Core and perform effects in Shell
block · src/Shop.Core/Shop.Core.csproj · 1 diagnostic(s)
1
```

เปิด `Shipping.cs` บรรทัด 3 คอลัมน์ 36 จุดที่เครื่องมือชี้คือการอ่าน `UtcNow` ส่วนการเปรียบเทียบกับวันที่ 1 เป็นกฎที่ควรเก็บไว้ใน Core

### ให้ผู้เรียกส่งวันเข้ามา

```bash
cat > src/Shop.Core/Shipping.cs <<'CS'
public static class Shipping
{
    public static bool IsFree(int utcDay) => utcDay == 1;
}
CS
ch-arch check
```

ผลควรกลับเป็น `pass` และ exit code 0 เมื่อนำไปใช้ในแอป ให้โค้ดฝั่ง Shell อ่านเวลาเพียงครั้งเดียวต่อการตัดสินใจ เช่น

```csharp
var now = System.DateTime.UtcNow;
var freeShipping = Shipping.IsFree(now.Day);
```

ตัวอย่างข้างบนเป็นโค้ดของผู้เรียกใน Shell ให้เก็บไว้นอก `Shop.Core` ส่วนใน unit test ให้ตรวจว่า `Shipping.IsFree(1)` คืน `true` และ `Shipping.IsFree(2)` คืน `false` หากเผลอเปลี่ยนเงื่อนไขเป็น `utcDay == 2` ตัวตรวจสถาปัตยกรรมก็ยังผ่านได้ เทสต์ธุรกิจจึงยังจำเป็น

<a id="adopt"></a>
## 3. ใช้กับแอปของทีม

กลับไปที่ root ของ repo แอป เลือกโปรเจกต์ที่เก็บกฎธุรกิจ เช่น `Shop.Domain` หรือ `Shop.Core` เลือกไฟล์ UTF-8 แบบ SDK-style ที่มี target framework เดียว ถ้าเริ่มจาก Web API ที่รวมการอ่านเวลา ฐานข้อมูล และกฎธุรกิจไว้ด้วยกัน การตรวจจะครอบคลุมโค้ดทั้งหมดในโปรเจกต์นั้นด้วย

ตรวจว่า Release build เดิมผ่าน จากนั้นแทน path ตัวอย่างด้วย path จริงที่สัมพันธ์กับ root ใช้ `/` และไม่ต้องนำหน้าด้วย `./`

```bash
dotnet build src/Shop.Core/Shop.Core.csproj -c Release
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
git status --short
git diff -- src/Shop.Core/Shop.Core.csproj
cat architecture.yaml
ch-arch check
```

ตรวจการเปลี่ยนแปลงก่อน commit

- **`architecture.yaml`** ระบุโปรเจกต์เดียวและวิธีจัดการจุดที่ตัวตรวจยังสรุปไม่ได้ ให้รัน `check` จากโฟลเดอร์ที่มีไฟล์นี้เสมอ
- **`.csproj`** ได้ reference ของ `CH.Architecture.Purity` แบบระบุเวอร์ชันแน่นอนพร้อม `PrivateAssets="all"` หากมี reference ที่เข้ากันได้อยู่แล้ว `init` จะใช้ของเดิม รันซ้ำกับโปรเจกต์เดิมได้
- **กรณีใช้ Central Package Management** ตัวติดตั้งใช้เวอร์ชันกลางที่ตรงกันหรือ `VersionOverride` ตามการตั้งค่า ถ้าไม่อนุญาตให้ override ให้เพิ่มรายการตามข้อความที่ CLI แจ้งใน `Directory.Packages.props` แล้วรันใหม่ ดู [กรณีที่รองรับ](../research/fcis/poc-14d/README.md#result) และอัปเดต `packages.lock.json` ตามขั้นตอนของทีมถ้าใช้ locked mode

ไฟล์เริ่มต้นสำหรับตัวอย่างนี้คือ

```yaml
version: 1
profile: fcis-core
project: "src/Shop.Core/Shop.Core.csproj"
unresolved: review
```

ค่าเริ่มต้นใช้ **Strict** การละเมิด FC012 ทำให้ `dotnet build` ปกติล้มเหลวได้ ลองบน branch แยกก่อน หากทีมใช้ entity ที่เปลี่ยนสถานะตัวเอง อ่าน [เงื่อนไขของ Pragmatic](../research/fcis/poc-14b/README.md#policy-decision) ก่อนเลือกใช้ โหมดนี้ส่งการเขียนบางชนิดให้คนรีวิว และลดระดับรายงานทั้งหมดของ purity analyzer ใน build ปกติ จึงต้องใช้ `ch-arch check` ใน CI เพื่อบังคับกฎ

<a id="editor"></a>
### เปิด IntelliSense ใน VS Code และตรวจไฟล์โดยไม่ build

ติดตั้งส่วนขยาย **YAML by Red Hat** (`redhat.vscode-yaml`) แล้วรันจาก root ของ repo เพื่อเก็บ Schema รุ่นเดียวกับ CLI ไว้ในเครื่อง

```bash
ch-arch schema > architecture.schema.json
```

เพิ่มบรรทัดนี้ไว้บนสุดของ `architecture.yaml` แล้วเปิดไฟล์ใน VS Code

```yaml
# yaml-language-server: $schema=./architecture.schema.json
```

ลองกด Ctrl+Space หลัง `unresolved: ` เพื่อเลือก `review` หรือ `block` วางเมาส์เหนือชื่อ field เพื่อดูคำอธิบายและตัวอย่าง ลองพิมพ์ `ignore` เพื่อดูคำเตือน แล้วแก้กลับเป็น `review` ก่อนบันทึก

เก็บไฟล์ Schema ใน Git และส่งออกใหม่เมื่ออัปเกรด CLI ตำแหน่ง Schema ในคอมเมนต์นับจากไฟล์ YAML ถ้าใช้ `ci/core.yaml` ให้เปลี่ยนเป็น `../architecture.schema.json` ส่วน path ของโปรเจกต์ให้นับจาก root ของ repo เสมอ ทีมที่มีหลาย policy ใช้ [การตั้งค่า VS Code ร่วมกัน](product.md#editor-and-validation) ได้

| Property | ตัวอย่าง | ความหมาย |
|---|---|---|
| `version` | `1` | รุ่นของรูปแบบไฟล์ ใช้เลข 1 โดยไม่ใส่เครื่องหมายคำพูด |
| `profile` | `fcis-core` | ตรวจ C# Core ทีละโปรเจกต์ |
| `project` | `src/Shop.Core/Shop.Core.csproj` | ไฟล์โปรเจกต์ที่มีอยู่จริง |
| `unresolved` | `review` หรือ `block` | ส่งให้คนตรวจหรือบล็อกเมื่อยังสรุปไม่ได้ |
| `acceptedGenerators` | `[MyTeam.Contracts.Generator]` | รายชื่อ generator ที่ทีมตรวจและยอมรับแล้ว |
| `purity.profile` | `strict` หรือ `pragmatic` | เลือกวิธีจัดการการเปลี่ยนสถานะของ entity |
| `purity.entities` | `[Shop.Domain.Order]` | ต้องระบุอย่างน้อยหนึ่งชื่อเมื่อใช้ `pragmatic` และห้ามระบุเมื่อใช้ `strict` |
| `dependencies.allowProjects` | `[]` | เปิด AR004 และห้ามอ้างถึงโปรเจกต์อื่นโดยตรง ถ้าต้องการอนุญาต ให้ใส่ path ในรายการ |

ถ้า path หรือชื่อ generator ขึ้นต้นด้วยตัวเลข ให้ใส่เครื่องหมายคำพูด เช่น `project: "3rdParty.Core/3rdParty.Core.csproj"` เพราะ editor จะไม่เตือน แต่ CLI จะแจ้ง SPEC004

```bash
ch-arch validate
ch-arch validate --format json
```

`validate` คืน exit 0 ถ้าอ่าน policy และตรวจ path ผ่าน หรือ 2 ถ้าไฟล์ไม่ถูกต้อง ใช้ `--policy` เลือกไฟล์ และ `--format sarif` เก็บตำแหน่งข้อผิดพลาดได้ คำสั่งนี้ไม่ restore หรือ build จึงยังต้องรัน `ch-arch check` เพื่อตรวจโค้ดจริง

<a id="dependencies"></a>
### ตรวจ ProjectReference พร้อมกับ purity

ถ้าทีมกำหนดว่า `Shop.Core` ห้ามอ้างถึงโปรเจกต์อื่น ให้คัดลอกไฟล์เดิมแล้วเพิ่มกฎสำหรับ CI

```bash
mkdir -p ci
cp architecture.yaml ci/core.yaml
sed -i 's|\$schema=\./architecture.schema.json|$schema=../architecture.schema.json|' ci/core.yaml
cat >> ci/core.yaml <<'YAML'
dependencies:
  allowProjects: []
YAML
ch-arch validate --policy ci/core.yaml
ch-arch check --policy ci/core.yaml --format json
```

ถ้าอ้างถึง `Contracts` ได้ ให้เปลี่ยนเป็น `allowProjects: [src/Contracts/Contracts.csproj]` โดยใช้ path ของโปรเจกต์ที่มีอยู่จริง นับจาก root ของ repo เสมอ รหัส `AR004` จะอยู่ใน `covered` เมื่อตรวจครบ กฎนี้อ่าน `ProjectReference` จาก Release build ของ Core ที่เลือก รวมถึงรายการจากไฟล์ import แม้โค้ดยังไม่ได้เรียกใช้

กฎนี้ตรวจเฉพาะ reference โดยตรง ถ้า `Contracts` อ้างถึง `Shared` อีกทอด ไม่ต้องใส่ `Shared` ในรายการ ส่วนการอ้างถึงไฟล์ DLL โดยตรงด้วย `<Reference>` และ `HintPath` รวมถึงแพ็กเกจ NuGet กฎนี้ยังไม่ตรวจ

`--policy` เลือกใช้ไฟล์ทั้งฉบับเฉพาะการรันครั้งนั้น ถ้าอ่านไม่ได้จะคืน exit 2 ถ้าไม่ระบุจะใช้ `architecture.yaml` ตามเดิม ไฟล์ `fcis-core` ที่ไม่มี `dependencies` จะตรวจเฉพาะ purity ส่วน `init` และ build ปกติยังใช้ไฟล์เดิม ถ้าไฟล์ที่เลือกชี้ไปโปรเจกต์อื่น ให้เพิ่ม analyzer ในโปรเจกต์นั้นเองตามบรรทัดที่ `AR006` แสดง

<a id="solution"></a>
### ตรวจทิศทาง dependency ทั้ง solution

สมมติว่า `Shop.slnx` มี Core, Store และ API ทีมกำหนดให้ Store อ้างถึง Core ได้ และให้ API อ้างถึง Store ได้ ส่วน Core ต้องไม่มี reference ไปยังโปรเจกต์อื่น

รันจาก root ของ repo ที่เชื่อถือได้ ใช้ `--policy solution.yaml` เพื่อเก็บกฎนี้แยกจาก `architecture.yaml` ของ Core เปลี่ยนชื่อ solution เป็น `.sln` ได้เช่นกัน

```bash
ch-arch init --template solution --solution Shop.slnx --policy solution.yaml
ch-arch validate --policy solution.yaml
```

`init` อ่านรายชื่อโปรเจกต์และตั้ง `allowProjects: []` ให้ทุกตัวโดยไม่แก้ `.csproj` เปิด `solution.yaml` แล้วใส่ปลายทางที่ทีมอนุญาตให้แต่ละโปรเจกต์อ้างถึงโดยตรง

```yaml
version: 1
profile: solution
solution: Shop.slnx
projects:
  - project: Domain/Core.csproj
    allowProjects: []
  - project: IO/Store.csproj
    allowProjects: [Domain/Core.csproj]
  - project: Web/Api.csproj
    allowProjects: [IO/Store.csproj]
```

```bash
ch-arch validate --policy solution.yaml
ch-arch check --policy solution.yaml --format json
```

ถ้า API อ้างถึง Core โดยตรงจะได้ `AR004` แม้ API จะเข้าถึง Core ผ่าน Store อยู่แล้ว ถ้าเพิ่ม Core → API จะเกิดวงจร Core → API → Store → Core และได้ `AR002` ด้วย แม้อนุญาตทุกเส้นในวงจรแล้วก็ยังต้องตัดวงจรออก

- ใส่ทุกโปรเจกต์ใน solution ให้ครบและไม่ซ้ำ ใช้ path จาก root ของ repo ถ้าเพิ่มโปรเจกต์ใหม่ให้เพิ่มกฎของโปรเจกต์นั้นด้วย `init` จะไม่เขียนทับไฟล์เดิม
- `validate` ตรวจรายชื่อโดยไม่เรียก MSBuild ส่วน `check` อ่านรายการ `ProjectReference` ที่ MSBuild ประเมินใน Release รวมเงื่อนไขกับไฟล์ import ที่มีอยู่หลัง restore
- ทุกโปรเจกต์ใน solution ต้องเป็น `.csproj` ถ้ามีชนิดอื่น เช่น `docker-compose.dcproj` คำสั่งจะหยุดด้วย `SPEC004` ให้แยกไฟล์ solution ที่มีเฉพาะโปรเจกต์ C# มาใช้ตรวจ
- รองรับ C# แบบ target เดียว ตรวจเฉพาะ reference โดยตรงที่มีอยู่ตอนประเมินโปรเจกต์ การเพิ่ม reference ระหว่างรัน target, การใช้ type จริง, DLL และ NuGet อยู่นอกขอบเขตนี้
- หากต้องการตรวจ purity ด้วย ให้เก็บคำสั่ง `ch-arch check` สำหรับ `fcis-core` ไว้อีกขั้นใน CI ใช้ [คู่มือภาษาอังกฤษ](product.md#solution-dependencies) สำหรับตัวอย่างและขอบเขตรายงาน

<a id="results"></a>
## 4. อ่านผลแล้วตัดสินใจ

เริ่มจากดูว่าตรวจได้ครบหรือไม่ แล้วจึงดูว่าพบอะไร หากพบทั้งข้อที่ต้องแก้และข้อที่ต้องรีวิวในรอบเดียวกัน ผลรวมจะเป็น `block` รายงานยังเก็บรายละเอียดของทั้งสองข้อไว้

```mermaid
flowchart TD
    Check["ch-arch check"] -->|ตรวจไม่ครบ| Failed["2 · check-failed"]
    Check -->|ตรวจครบ| Result{"พบอะไรบ้าง"}
    Result -->|ไม่พบปัญหา| Pass["0 · pass"]
    Result -->|มีข้อผิดพลาด| Block["1 · block"]
    Result -->|มีเฉพาะคำเตือน| Mode{"ค่า unresolved"}
    Mode -->|block| Block
    Mode -->|review| Review["3 · review"]
```

| Exit | ผลรวม | สิ่งที่ควรทำ |
|---:|---|---|
| 0 | `pass` | ตรวจว่าเลือกโปรเจกต์ถูกตัว แล้วรัน unit test และ integration test ต่อ |
| 1 | `block` | แก้จุดที่ละเมิดกฎ เช่น ย้ายการอ่านนาฬิกาไปไว้ใน Shell จากนั้นตรวจซ้ำ |
| 2 | `check-failed` | ยังเชื่อผลตรวจไม่ได้ ให้แก้การตั้งค่าหรือ build ก่อน |
| 3 | `review` | อ่านเหตุผลและตรวจโค้ดที่เกี่ยวข้อง ผลนี้ยังเป็น nonzero ใน CI |

ถ้าผลไม่ตรงที่คาด ให้ดูรหัสของแต่ละรายการ

| รหัสหรืออาการ | ตรวจอะไรต่อ |
|---|---|
| `FC012` | ดู API หรือการเขียนค่าที่ถูกชี้ ลองส่งค่าที่ต้องใช้เข้ามา หรือคืนผลให้ Shell นำไปทำงานต่อ |
| `FC012U` | เช่น `f()` ที่รับ `Func<int>` มาจากผู้เรียก ให้ตามดูว่า callback ทำอะไร ถ้าทำได้ให้ส่งผลลัพธ์เข้ามาแทน การตั้ง `unresolved: block` จะเปลี่ยนผลที่ต้องรีวิวเป็นการบล็อก |
| `FC012M` | ใน Pragmatic ให้ตรวจว่าการเปลี่ยนสถานะของ entity มีผลกับผู้ใช้รายอื่นหรือทำให้กฎของ entity ผิดหรือไม่ |
| `FC012G` | ตรวจชื่อและจำนวนปัญหาของ [source generator](product.md#generated-code) ก่อนยอมรับ generator นั้น |
| `CLI002` หรือ `SPEC000` | ตรวจโฟลเดอร์ปัจจุบัน ตำแหน่ง YAML และ path ของโปรเจกต์ ถ้ามีหลายโปรเจกต์ ให้ระบุ `--project` ตอน init |
| `AR002` | ไล่ตามวงจรที่รายงานแล้วตัด reference ที่ทำให้ย้อนกลับมายังโปรเจกต์ต้นทาง |
| `AR004` | ดูชื่อโปรเจกต์ปลายทางในข้อความ ตรวจ `ProjectReference` และไฟล์ import แล้วลบ reference ที่ผิดทิศทาง หรือทบทวนสิทธิ์ใน `allowProjects` กับทีม |
| `AR006` | สำหรับ solution ให้ตรวจว่าอ่าน MSBuild ของทุกโปรเจกต์ได้และใช้ target เดียว สำหรับ Core ให้รัน Release build ของโปรเจกต์ที่เลือก ตรวจเวอร์ชันแพ็กเกจกับ `ch-arch --version` และตรวจว่าไม่มีการปิด analyzer หรือซ่อนผลด้วย pragma |
| restore หาแพ็กเกจไม่เจอ | รัน `dotnet nuget list source` ใน root แอป ตรวจว่าไฟล์ยังอยู่และ `NuGet.Config` ที่มี `<clear />` ไม่ได้ตัด source ออก หากถูกตัด ให้เพิ่ม source ใน config ที่แอปใช้งาน |

### เก็บปัญหาเดิมไว้ใน baseline

ถ้าเริ่มใช้กับระบบที่มีปัญหาค้างอยู่ ให้ตรวจรายงานเต็มก่อน แล้วเก็บรายการที่ทีมรับทราบลงใน `architecture.baseline.json` และ commit ไฟล์นี้พร้อม policy

```bash
ch-arch check
ch-arch baseline create
ch-arch baseline diff
```

เช่น ถ้าเดิมมีการอ่านนาฬิกา 1 ครั้ง การเลื่อนโค้ดลง 10 บรรทัดยังนับเป็นรายการเดิม ถ้าเพิ่มการอ่านแบบเดียวกันอีกครั้งในเมธอดนั้น จะได้ `1 existing` และ `1 added` การย้ายไฟล์หรือเปลี่ยนชื่อเมธอดอาจทำให้รายการเดิมกลายเป็นรายการใหม่

| คำสั่ง | ผล |
|---|---|
| `baseline create` | สร้างไฟล์ครั้งแรกและปฏิเสธการเขียนทับ |
| `baseline diff` | แสดงจำนวนรายการเดิม รายการเพิ่ม และรายการที่หายไป ถ้ามีรายการเพิ่มจะคืน exit 1 โดยไม่แก้ไฟล์ |
| `baseline update` | ตัดรายการที่แก้แล้ว ถ้ามีรายการเพิ่มจะคืน exit 1 และคงไฟล์เดิมทั้งฉบับ |
| `baseline update --accept-new` | บันทึกผลปัจจุบันทั้งหมด ใช้หลังทีมตรวจรายการเพิ่มแล้วเท่านั้น |

ทุกคำสั่งสแกนใหม่ ถ้าตรวจไม่ครบหรือไฟล์เสียจะคืน exit 2 เมื่อบันทึกสำเร็จจะคืน exit 0 แม้ผลสแกนเป็น `block` หรือ `review` ก็ตาม ให้ใช้ `ch-arch check` ดูรายละเอียดและผลตัดสินตาม policy ตามเดิม

เก็บ baseline ของ solution แยกจาก Core และใช้พารามิเตอร์ชุดเดิมทุกครั้ง เช่น

```bash
ch-arch baseline create --policy solution.yaml --baseline solution.baseline.json
ch-arch baseline diff --policy solution.yaml --baseline solution.baseline.json --format json
```

baseline นับ `AR002` เป็นรายเส้น คือทุก reference ที่อยู่ในวงจร จึงเห็นวงจรใหม่แม้มีวงจรเดิมค้างอยู่ ส่วน `check` แสดงตัวอย่างหนึ่งเส้นทางต่อกลุ่มโปรเจกต์ที่วนถึงกัน

ถ้าเปลี่ยนขอบเขตของ policy เดิม เช่น เพิ่ม `allowProjects` ให้ตรวจรายงานเต็ม ลบไฟล์ baseline เดิม แล้วรัน `baseline create` ใหม่

ตรวจการแก้ policy ควบคู่กับ diff เสมอ เพราะการเปลี่ยนกฎอาจทำให้รายการหายไปได้ ดู [รายละเอียดการจับคู่และข้อจำกัด](product.md#finding-baselines)

### ตรวจเฉพาะปัญหาที่ PR เพิ่มเข้ามา

รันจาก root ของ Git repo หลัง commit งานแล้ว ให้ส่ง commit ล่าสุดของ `origin/main` แล้ว `gate` จะหาจุดที่ branch แยกออกมาเอง งานที่เพิ่มใน main ภายหลังจึงไม่ถูกนับเป็นของ PR ควรอัปเดต `origin/main` ให้ตรงกับ remote ก่อน

```bash
BASE_SHA=$(git rev-parse origin/main)
ch-arch gate --base "$BASE_SHA"
ch-arch gate --base "$BASE_SHA" --policy solution.yaml --format json
```

`gate` อ่านไฟล์จากสอง commit แล้วสแกนใหม่ทั้งคู่ จึงใช้ได้โดยไม่ต้องสร้าง baseline การแก้ไฟล์ baseline ใน PR ไม่เปลี่ยนจำนวนปัญหาที่ยอมรับ ส่วนไฟล์ที่ยังไม่ได้ commit จะไม่มีผลต่อคำสั่งนี้

เช่น ถ้าใน Core มีปัญหาเดิม 5 รายการและแก้ไป 2 รายการ จะได้ `3 existing`, `0 added`, `2 resolved` และ exit 0 ถ้าเพิ่มการอ่านนาฬิกาอีกครั้งจะได้ exit 1 แม้จำนวนปัญหารวมจะลดลงก็ตาม ถ้ามีเฉพาะคำเตือนใหม่ที่ต้องรีวิวจะได้ exit 3

ใน CI ให้ส่ง SHA เต็มทั้งสองค่าจาก event ที่เชื่อถือได้ เช่น `ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA" --format sarif` ถ้าไม่ระบุ `--head` จะใช้ commit ปัจจุบัน ต้องดึงประวัติ Git มาครบก่อน เช่น ตั้ง `fetch-depth: 0` ใน `actions/checkout` และใช้ runner แยกที่ไม่มีข้อมูลลับเพราะ MSBuild รันโค้ดของโปรเจกต์ได้

การเปลี่ยนชื่อไฟล์ หรือเปลี่ยนชื่อหรือพารามิเตอร์ของเมธอดที่มีปัญหาเดิมอยู่ จะนับเป็น `moved` และไม่ทำให้ PR ติด แต่ถ้าเปลี่ยนทั้งไฟล์และเมธอดพร้อมกันจะนับเป็นรายการใหม่

ถ้า PR แก้ policy ด้วย แม้แต่คอมเมนต์ `gate` จะสแกนแต่ละ commit ด้วย policy ของตัวเองและคืนอย่างน้อย exit 3 พร้อม `GATE003` เพื่อให้คนรีวิวการแก้นั้น ถ้ามี error ใหม่จะยังได้ exit 1 จึงเพิ่มโปรเจกต์พร้อม policy ใน commit เดียวกันได้

ถ้าไม่มีไฟล์ policy ใน commit ใด commit หนึ่ง ตรวจข้อมูลไม่ครบ restore ไม่ผ่าน หรือ build ล้มเหลว จะได้ exit 2 PR ที่เพิ่ม policy ครั้งแรกให้ใช้ `ch-arch check` แทน ดู [ข้อจำกัดของ Git และผลลัพธ์ใน CI](product.md#pull-request-gate)

<a id="ci"></a>
## 5. เก็บรายงานใน CI

### ใช้เทมเพลตสำเร็จรูป

เลือก [GitHub Actions](product.md#github-actions) หรือ [Azure DevOps Services](product.md#azure-devops-services) แล้วคัดลอกเทมเพลตและตัวอย่างไฟล์เรียกใช้จากคู่มือ

1. เลือก build ของ Product ที่ผ่านบน `main` แล้วเก็บเลข run เป็น `CH_PRODUCT_RUN` และค่า **Consumer manifest SHA-256** ในหน้า Summary เป็น `CH_MANIFEST_SHA256`
2. ถ้าดาวน์โหลดข้าม repo ให้ตั้ง `CH_PRODUCT_TOKEN` เป็น secret ที่อ่าน Actions ของ repo ต้นทางได้เท่านั้น ถ้า runner รับ secret ไม่ได้ ให้ใช้ [artifact จาก job ก่อนหน้า](product.md#reusable-consumer-templates) และกำหนด `current`
3. ตรวจว่า Core อ้างถึง analyzer เวอร์ชันเดียวกับใน `manifest.json` ถ้าเป็น PR แรกที่เพิ่ม policy ให้ใช้ `mode: check` ก่อน หลัง merge ค่อยเปลี่ยนเป็น `auto`
4. ตั้งให้ job นี้ต้องผ่านก่อน merge สำหรับ Azure Repos ให้ผูก pipeline กับ **Build validation** ใน branch policy ด้วย

โหมด `auto` ใช้ `gate` กับ PR และ merge queue ของ GitHub ส่วนการ build ปกติใช้ `check` ถ้า PR ให้ข้อมูล commit ไม่ครบ หรือใช้ event ที่เทมเพลตไม่รองรับ เช่น `pull_request_target` งานจะล้มเหลวเพื่อให้ตรวจสาเหตุ

log ของงานแสดงปัญหาไม่เกิน 20 รายการแรก โดยขึ้น error ก่อน บน GitHub ดูได้จากหน้า Summary ด้วย รายงานเต็มและ `exit-code.txt` อยู่ใน artifact `architecture-report` เลือก `format: sarif` ได้

| ถ้าทีมพบว่า… | ตั้งค่า |
|---|---|
| build ของ `main` ไม่ผ่านเพราะปัญหาเดิม | [commit baseline](product.md#finding-baselines) แล้วกำหนด `baseline: architecture.baseline.json` งานจะไม่ผ่านเฉพาะเมื่อมีปัญหาเพิ่ม |
| PR ที่แก้ policy ติดที่ผล `review` (exit 3) แม้มีคนตรวจแล้ว | กำหนด `allow-review: true` บน GitHub หรือ `allowReview: true` บน Azure เพื่อให้ผ่านพร้อมคำเตือน และ[บังคับให้มีคนอนุมัติไฟล์ policy ก่อน](product.md#results-that-need-a-review) |
| restore ไม่ผ่านเพราะใช้ NuGet feed ส่วนตัว | ส่ง secret `nuget-credentials` บน GitHub หรือ `setupSteps` บน Azure ตาม[ตัวอย่าง](product.md#private-nuget-feeds) |

### เรียก CLI เอง

Commit policy และการเปลี่ยนแปลงของโปรเจกต์ ให้ runner เข้าถึงแพ็กเกจทั้งคู่ในเวอร์ชันเดียวกับที่ทีมใช้ และติดตั้ง CLI เวอร์ชันนั้นก่อนรัน ไม่ต้อง `init` ซ้ำใน CI

```bash
status=0
ch-arch check --format json > architecture.json || status=$?
cat architecture.json
exit "$status"
```

ชุดคำสั่งนี้ใช้ใน CI step เพราะ `exit` จะจบ shell อ่านผลรวมจาก `status` ตรวจขอบเขตจาก `project` และ `covered` แล้วใช้ `diagnostics` เพื่อดูไฟล์ บรรทัด คอลัมน์ และข้อความของแต่ละรายการ การนับจำนวนรายการอย่างเดียวอาจทำให้ตีความการตรวจที่ไม่สำเร็จผิดไป

ถ้าต้องการแสดงตำแหน่งในเครื่องมือรีวิว ใช้ `ch-arch check --format sarif > architecture.sarif` ดู [ตัวอย่าง GitHub Actions](product.md#github-actions) สำหรับเก็บรายงานในรูปแบบที่เลือกแม้ขั้นตอนตรวจจะไม่ผ่าน

[ดูตัวอย่างโค้ดที่ผ่านและต้องรีวิว](../src/README.md#what-passes-and-what-needs-review) · [กลับไปเลือกการทดลองอื่น](../README.md#experiments)

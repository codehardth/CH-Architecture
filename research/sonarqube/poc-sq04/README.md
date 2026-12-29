# POC-SQ04 · SonarQube and ch-arch together

**คำถาม** ใช้ SonarQube ร่วมกับ `ch-arch` แล้วตรวจเจอเพิ่มแค่ไหน

**ข้อค้นพบ** ในโค้ดตัวอย่างที่ผิดกฎ Core 51 จุด SonarQube ค่าเริ่มต้นไม่เจอเลย เปิดครบทุกกฎเจอ 10 จุด ส่วน `ch-arch` เจอครบ 51 จุด แต่ชุดนี้เคยใช้พัฒนากฎของเรา จึงวัดความครอบคลุมของ SonarQube ได้ แต่ไม่ใช่ความแม่นของ `ch-arch` และ `ch-arch` ยังบล็อกโค้ดที่ถูกต้อง 11 จาก 37 จุด ควรใช้ `ch-arch` ตัดสินใน PR แยกต่างหาก แล้วนำผลเข้า SonarQube ด้วยไฟล์ SARIF เพียงทางเดียว

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Native comparison](../poc-sq01/README.md) · [Import fidelity](../poc-sq02/README.md) · [Quality Gate](../poc-sq03/README.md)

## Method

The code is the 109 labeled C# cases of [POC-01](../../fcis/poc-01/README.md) and [POC-06](../../fcis/poc-06/README.md), one file each in one Core project. The lab scans it seven times on a local server: three quality profiles without ch-arch, and four ways of adding ch-arch.

A SonarQube finding counts for a violation only when its rule names the same cause on the same line. [match.py](match.py) lists each rule that was judged, with the text it must match. A new rule stops the comparison until someone reviews it. Messages from the .NET build that the scanner imports, such as CA2211, are counted separately because no SonarQube profile controls them. As in SQ01, a rule about a visible static field (S2223) is not counted as finding a read of that field. SQ01 also matched S2223 to a visible static field that Core only declares. That case is a policy choice here, so it is not scored. Both sources stay in the evidence.

## What the results say

- **The default profile found none of the violations.** SonarQube looks for bugs and code smells. Most Core rules are architecture choices that it does not have. With all 459 rules it found 10 violations. Eight of its 12 matched findings came from S6354, the clock rule. That rule is off in all three built-in profiles.
- **This set cannot show a gap in ch-arch.** ch-arch already finds all 51 violations, so SonarQube cannot add one. SonarQube did report other problems, such as unnecessary imports and missing file headers. These are outside the ch-arch rules and are not scored.
- **A shared line is weak evidence.** With all rules, 70 of 102 ch-arch findings share a line with a SonarQube finding, but only 12 share the cause.
- **Importing kept SonarQube's own findings unchanged.** The SARIF report stored all 102. The finding in generated code lost its file and line and moved to the project.
- **Use one route.** The analyzer package and the SARIF report together stored 101 findings twice.
- **A blocking finding stops the SonarQube analysis** when the package is installed normally. The build fails and the scanner has no project to analyze. `-p:ChArchAdvisory=true` lowers the findings to information, so do this only when a separate `ch-arch` check still decides the pull request.
- **The default Quality Gate returned OK every time**, even with blocking ch-arch findings. Each was the first analysis of a new project. [SQ03](../poc-sq03/README.md) covers later analyses and custom gates.

## Limits

- The cases are synthetic, and ch-arch rules were developed against them. Its 51 of 51 is therefore not an accuracy estimate. [DDD16](../../ddd/poc-ddd16/README.md) covers real code.
- ch-arch blocked 11 of 37 clean controls and sent 2 to review. Most of the 11 change data that was created in the same method, which the strict policy also restricts.
- SonarQube did not analyze the case in generated code, so 50 of the 51 violations were visible to it. It also reported `Random` on one clean control. Security hotspots were not collected.
- Most cases sit on one line. Matching by line would behave differently on normal code.
- The cause lists were written by one author and have not been reviewed by a second person.
- The lab used ch-arch built from this repository with .NET SDK 10, not the released package. One C# 15 type was replaced to compile it. SonarQube results may change with another version.
- SonarQube ran with C# rules on one Core project. Taint analysis in commercial editions was not tested.

## Run

The check uses only the saved evidence. It needs no server.

```sh
python3 -m pip install PyYAML==6.0.3
python3 match.py
python3 -m unittest -v
```

To scan again, set `SONAR_HOST_URL` to a disposable loopback server and `SONAR_TOKEN` to an administrator token for it. The lab creates projects and profiles with the given prefix, which must be new.

```sh
python3 lab.py <new-prefix> <package feed> <ch-arch> <dotnet-sonarscanner>
python3 match.py --write
```

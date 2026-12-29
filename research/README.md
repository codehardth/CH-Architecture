# CH-Architecture Research

เลือกหัวข้อแล้วเปิด README ของแต่ละ POC เพื่อดูสมมติฐาน วิธีรัน และข้อจำกัด ลิงก์ในคอลัมน์ Evidence เปิดผลการทดลองที่เก็บไว้ใน repo

| กลุ่ม | ขอบเขต |
|---|---|
| [FCIS](#fcis) | ความบริสุทธิ์ของ Core, dependency, สัญญา API และการตรวจหลายกฎร่วมกัน |
| [Domain-driven design](#domain-driven-design) | ค้นหา Bounded Context, Entity และ Aggregate Root พร้อมหลักฐานให้ตรวจสอบ |
| [Architecture graph](#architecture-graph) | รวมหลักฐานจากโค้ดและโมเดลโดเมน ค้นเส้นทาง และเก็บ snapshot ที่ตรวจสอบย้อนหลังได้ |
| [Core](#core) | การพัฒนา framework, policy engine, plugin, CLI และการใช้เครื่องมือตรวจตัวเอง |
| [AI](#ai) | การแก้กฎสถาปัตยกรรมและความสอดคล้องของข้อมูลข้ามชั้น |
| [Database](#database) | ขอบเขตการเข้าถึงฐานข้อมูล |
| [Messaging](#messaging) | สัญญาข้อความ การส่งซ้ำ การกู้คืน และสิทธิ์เผยแพร่ event |
| [Discovery](#discovery) | โมเดลกลางของสิ่งที่ตรวจพบ แหล่งที่มา และข้อมูลที่ยังยืนยันไม่ได้ |
| [IAM](#iam) | ตรวจ Authentication และ Authorization จากการตั้งค่าของแอปและผลการทดสอบ |
| [SonarQube](#sonarqube) | การเทียบผล นำเข้า finding และบังคับใช้ Quality Gate |

ดู [ลำดับงานวิจัย](../ROADMAP.md#research-sequence) สำหรับหัวข้อที่วางแผนไว้ รวมถึง [IAM](../ROADMAP.md#identity-and-access-management-track) และ [Discovery](../ROADMAP.md#architecture-discovery-track) หากต้องการนำ CLI ไปใช้กับโปรเจกต์ของทีม ให้เริ่มที่ [คู่มือใช้งาน](../docs/getting-started.th.md)

สำหรับ [Preview 2](../docs/capability-matrix.md) ใช้ [discover](../docs/discovery.th.md) ตรวจ Entity และ [adopt](../docs/adoption.th.md) เทียบผลจากการเลือก Entity ในโปรเจกต์เดียว การหา Bounded Context ข้ามโปรเจกต์ การทดลอง `[Pure]` และการตรวจสิทธิ์ขณะรันมีวิธีทดสอบแยกด้านล่าง

## เลือกงานวิจัยจากปัญหา

| ถ้าทีมพบว่า… | เริ่มจาก | สิ่งที่ตรวจเทียบ |
|---|---|---|
| build ผ่านแต่โค้ดใช้ type ผิดชั้น | [POC-04](fcis/poc-04/README.md) | reference ที่อนุญาตกับการใช้งานที่ compiler เห็น |
| client เดิมพังหลังแก้ API | [REST](fcis/poc-09/README.md) · [gRPC](fcis/poc-10/README.md) · [Streaming](fcis/poc-11/README.md) | สัญญาเดิม โค้ดผู้ใช้ และตัวอย่างข้อความ |
| ผู้บริโภคประมวลผลซ้ำหรือผิดลำดับ | [MQ03–MQ08](#messaging) | สิ่งที่ broker ส่งกับผลที่ฐานข้อมูลบันทึกจริง |
| ผู้รับข้อความยังเหมือนเดิม แต่สิทธิ์บน broker เปลี่ยนไป | [MQ09](messaging/poc-mq09/README.md) | ผู้ส่งและผู้รับจริง เทียบกับสิทธิ์ส่งและอ่านที่ RabbitMQ อนุญาต |
| หลัง restart ไม่รู้ว่างานไหนหายหรือทำซ้ำ | [MQ10](messaging/poc-mq10/README.md) | งานค้างใน RabbitMQ, inbox และ outbox เทียบกับยอดจองก่อนและหลัง replay |
| ข้อความที่ถูก reject ไปผิดคิวทั้งที่ binding เหมือนเดิม | [DISC04](discovery/poc-disc04/README.md) | ค่า dead-letter จาก queue และ policy เทียบกับปลายทางที่รับข้อความจริง |
| คิวเป็น durable แล้วรู้ได้ไหมว่าแอปบันทึก inbox ด้วย | [DISC05](discovery/poc-disc05/README.md) | เทียบ handler และโหมดประมวลผลกับ RabbitMQ และแถวใน PostgreSQL |
| กฎทับกันหรือข้อยกเว้นติดไปกับ handler ตัวใหม่ | [DISC06](discovery/poc-disc06/README.md) | ดูขอบเขตกฎที่ตรงกัน ผลก่อนยกเว้น และวันหมดอายุของแต่ละรายการ |
| แก้ policy แล้วผลตรวจที่เคยพบหายไป | [AI01](ai/poc-ai01/README.md) | ข้อกำหนดเดิมกับการเปลี่ยนแปลงที่ต้องรีวิว |
| ระบบยอมให้เข้าถึงข้อมูลของผู้อื่น | [IAM05](iam/poc-iam05/README.md) · [IAM06](iam/poc-iam06/README.md) | เจ้าของทรัพยากรและการแยกข้อมูลผู้เช่า |
| Agent แก้จนผ่านแต่พฤติกรรมเปลี่ยน | [AI03](ai/poc-ai03/README.md) · [AI05](ai/poc-ai05/README.md) | ผลตรวจสถาปัตยกรรมเทียบกับเทสต์แยกและการเปลี่ยนไฟล์ควบคุม |
| ทีมไม่แน่ใจว่าขอบเขตโดเมนเปลี่ยนไปอย่างไร | [GRAPH05](graph/poc-graph05/README.md) · [DDD03A](ddd/poc-ddd03a/README.md) | สิ่งที่ต่างกันระหว่าง snapshot และข้อเสนอการแบ่ง Context |

ผลที่บันทึกไว้ครอบคลุมชุดทดลองของแต่ละ POC เท่านั้น ดู [สิ่งที่ติดตั้งใช้ได้ใน Product](../README.md#capabilities) และ [งานถัดไป](../ROADMAP.md#research-sequence) แยกกัน

### อ่านผล DDD และกราฟใน Phase 7

```mermaid
flowchart TD
    Graph["กราฟจากโค้ด"] --> Cache["GRAPH04 · วิเคราะห์ส่วนที่เปลี่ยน"]
    Graph --> Diff["GRAPH05 · เปรียบเทียบ snapshot"]
    Graph --> Cost["GRAPH06 · วัดเวลาและหน่วยความจำ"]
    Graph --> Context["DDD03A · เสนอการแบ่ง Context"]
    Context --> Evaluation["DDD16A · เทียบกับข้อมูลอ้างอิง"]
    Labels["คำตอบจากผู้ตรวจอิสระ"] --> Evaluation
```

ดู [ผลเปรียบเทียบและข้อจำกัด](ddd/poc-ddd03a/results/observations.md) ก่อนนำ Context Map ไปใช้ ข้อมูลจากโครงสร้างโฟลเดอร์ใช้เปรียบเทียบเชิงโครงสร้างได้ ส่วนความถูกต้องทางธุรกิจต้องมีผู้ตรวจยืนยัน

## วิธีรัน

ใช้ checkout เต็มของ repo เพราะบางชุดใช้ analyzer หรือ fixture ร่วมกัน ตรวจเวอร์ชัน SDK และ directory ที่เริ่มรันจาก README ของชุดนั้น ตัวอย่างเช่น [ลองรัน gate ของ POC-04](../docs/use-cases.md#try-the-gate) เริ่มจาก root ของ repo

เมื่อเพิ่มการทดลอง ให้เก็บโค้ด README และผลทดสอบไว้ด้วยกันใน `research/<group>/poc-<id>/` เพิ่มลิงก์ในหน้านี้ แล้วตรวจ path ที่ใช้ใน workflow และการทดสอบที่อ้างถึง POC อื่น

## FCIS

POC-01 preserves the original analyzer snapshot. All three candidates fell short of its strict benchmark thresholds. [POC-14A](https://github.com/codehardth/CH-Architecture/pull/30) is documented in the original pull request.

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-01 · Purity](fcis/poc-01/README.md) | Which operations do three Roslyn analyzers flag? | 10.0.100 | [72-case comparison](fcis/poc-01/results/matrix.csv) |
| [POC-02 · Dependencies](fcis/poc-02/README.md) | What changes when the model and implementation disagree? | 10.0.100 | [17 fixtures across four tools](fcis/poc-02/results/outcomes.md) |
| [POC-03 · C# 15 unions](fcis/poc-03/README.md) | Can the compiler and analyzers prevent missing cases and executable payloads? | 11.0.101 | [47 cases](fcis/poc-03/results/outcomes.md) |
| [POC-04 · Unified policy](fcis/poc-04/README.md) | Can a single specification catch violations and missing checks? | 11.0.101 | [32 scenarios](fcis/poc-04/results/outcomes.md) |
| [POC-05 · Interprocedural purity](fcis/poc-05/README.md) | Which Core entry points reach a prohibited operation across assemblies? | 11.0.101 | [33 entry points and 72 replay cases](fcis/poc-05/results/outcomes.md) |
| [POC-06 · Alias and escape analysis](fcis/poc-06/README.md) | Can the same helper mutate a fresh object and a borrowed one safely? | 11.0.101 | [48 probes](fcis/poc-06/results/outcomes.md) |
| [POC-07 · Frontend architecture](fcis/poc-07/README.md) | Which TypeScript dependencies do four tools detect under one policy? | Node 24 | [32 importers](fcis/poc-07/results/outcomes.md) |
| [POC-08 · Frontend purity](fcis/poc-08/README.md) | Can we trace hidden effects through helpers and distinguish database calls from data? | Node 24 | [65 probes](fcis/poc-08/results/outcomes.md) |
| [POC-09 · REST contracts](fcis/poc-09/README.md) | Which OpenAPI changes break existing clients and examples? | Node 24 | [30 scenarios](fcis/poc-09/results/outcomes.md) |
| [POC-10 · gRPC contracts](fcis/poc-10/README.md) | Which Protobuf changes break generated clients and streaming modes? | Node 24 | [29 scenarios](fcis/poc-10/results/outcomes.md) |
| [POC-11 · SSE and WebSocket](fcis/poc-11/README.md) | Do observed messages conform to channel, direction and schema? | Node 24 | [39 scenarios](fcis/poc-11/results/outcomes.md) |
| [POC-13 · Unified gate](fcis/poc-13/README.md) | Can seven checks share one gate and evidence format? | 11.0.101 + Node 24 | [26 scenarios](fcis/poc-13/results/evidence.json) |
| [POC-14B · Entity mutation and purity profiles](fcis/poc-14b/README.md) | Which entity mutations move to review under the pragmatic profile? | 11.0.101 + 10.0.1xx | [24 cases](fcis/poc-14b/results/evidence.json) |
| [POC-14C · Large reports](fcis/poc-14c/README.md) | Can a report retain its verdict and counts when it exceeds the size limit? | 11.0.101 + 10.0.1xx | [13 cases](fcis/poc-14c/results/evidence.json) |
| [POC-14D · Central package management](fcis/poc-14d/README.md) | Can a .NET 10 consumer install the analyzer with centrally managed versions? | .NET 10 consumer | [20 cases](fcis/poc-14d/results/evidence.json) |
| [POC-14E · Entity discovery](fcis/poc-14e/README.md) | Which classes have independent entity signals? | 10.0.1xx | [Labels](fcis/poc-14e/labels.json) and [replay](fcis/poc-14e/results/replay.json) |
| [POC-14F · Inherited mutation](fcis/poc-14f/README.md) | Which writes use verified storage on the approved receiver? | 10.0.1xx | [566 matched writes per profile](fcis/poc-14f/README.md#verify-locally-against-poc-14h) |
| [POC-14G · Time zones](fcis/poc-14g/README.md) | Can host time change a UTC interval decision? | 10.0.1xx + Python 3.12 | [Two hosts](fcis/poc-14g/results/evidence.json) |
| [POC-14H · Real-world benchmark](fcis/poc-14h/README.md) | Does a packaged scan retain known effects under both profiles? | 11.0.101 + 10.0.1xx | [40 controls](fcis/poc-14h/results/controls.json) |
| [POC-14I · Tuple and BCL](fcis/poc-14i/README.md) | Which reads and formatters can pass? | Same replay | [14 cases](fcis/poc-14i/Cases.cs) |
| [POC-14J · Collection ownership](fcis/poc-14j/README.md) | Which concrete list mutations stay local? | Same replay | [26 cases](fcis/poc-14j/Cases.cs) |
| [POC-14K · Cross-layer purity](fcis/poc-14k/README.md) | Can a decision hide an effect in a referenced project? | 10.0.1xx | [Path witnesses](fcis/poc-14k/results/evidence.json) |
| [POC-14L · Delegate effects](fcis/poc-14l/README.md) | Which targets can a shared delegate signature reach? | 10.0.1xx | [Callback controls](fcis/poc-14k/verify.py) |
| [POC-14M · Logic leakage](fcis/poc-14m/README.md) | Does a handler follow a changed decision? | 10.0.1xx | [Five handlers](fcis/poc-14m/Program.cs) |
| [POC-14N · Effect tracing](fcis/poc-14n/README.md) | Do retries duplicate effects or lose routes? | Python 3.12 + SQLite | [Offline replay](fcis/poc-14n/delivery.py) |
| [POC-14O · Solution coverage](fcis/poc-14o/README.md) | Which evaluated references have bound calls? | 10.0.1xx + Python 3.12 | [Phase 3 and 4](fcis/poc-14o/README.md#phase-4-comparison) |
| [POC-14P · Transaction boundaries](fcis/poc-14p/README.md) | Does retry hide a partial commit? | Python 3.12 + SQLite | [Fault snapshots](fcis/poc-14k/results/evidence.json) |
| [POC-14Q · Temporal consistency](fcis/poc-14q/README.md) | Can one command acquire two billing dates? | Same Billing run as 14G | [Month boundary replay](fcis/poc-14g/verify.py) |
| [POC-14R · Pure attribute discovery](fcis/poc-14r/README.md) | Which `[Pure]` markers establish a contract? | 10.0.1xx | [80 labeled attributes](fcis/poc-14r/results/evidence.json) |
| [POC-14S · Pure contract verification](fcis/poc-14s/README.md) | Does a marked method keep its promise? | 10.0.1xx, 11.0.101 to pack | [135 contracts](fcis/poc-14s/results/evidence.json) |

## Domain-driven design

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-DDD01 · Bounded contexts](ddd/poc-ddd01/README.md) | Can a context span projects or share an assembly? | 10.0.1xx + Python 3.12 | [13 synthetic assignments](ddd/poc-ddd01/results/evidence.json) |
| [POC-DDD02 · Dependency](ddd/poc-ddd02/README.md) | Which imports, helpers and storage routes bypass a reviewed contract? | 10.0.1xx + Python 3.12 | [Nine controls](ddd/poc-ddd03/results/evidence.json) |
| [POC-DDD03 · Context mapping](ddd/poc-ddd03/README.md) | How does moving a contract or consumer change the candidate map? | Same Phase 6 run | [Six controls and a source survey](ddd/poc-ddd03/results/observations.md) |
| [POC-DDD03A · Enhanced context discovery](ddd/poc-ddd03a/README.md) | What changes when ownership evidence supplements namespace seeds? | 10.0.1xx + Python 3.12 | [Phase 6 vs Phase 7](ddd/poc-ddd03a/results/observations.md) |
| [POC-DDD04 · Ubiquitous language](ddd/poc-ddd04/README.md) | Which meanings disagree with a scoped glossary? | Same Phase 6 run | [Eight identifiers](ddd/poc-ddd04/Names.cs) |
| [POC-DDD05 · Anti-corruption layer](ddd/poc-ddd05/README.md) | Where do raw vendor values enter the model? | Same Phase 6 run | [Six controls](ddd/poc-ddd03/results/evidence.json) |
| [POC-DDD06 · Aggregate roots](ddd/poc-ddd06/README.md) | What distinguishes a root from an identified child? | Same discovery run | [4 lifecycle cases](ddd/poc-ddd06/results/evidence.json) |
| [POC-DDD06A · Root conventions](ddd/poc-ddd06a/README.md) | Can a marker find roots without Id? | 10.0.1xx | [Zero-configuration cases](ddd/poc-ddd01/phase1.py) |
| [POC-DDD06B · Custom markers](ddd/poc-ddd06b/README.md) | When is a root explicitly declared? | Same discovery run | [YAML example](ddd/poc-ddd06b/fixtures/architecture.yaml) |
| [POC-DDD06C · Generic inheritance](ddd/poc-ddd06c/README.md) | Does marker identity survive project boundaries? | Same discovery run | [Three projects](ddd/poc-ddd06c/fixtures/) |
| [POC-DDD08 · Entity lifecycle](ddd/poc-ddd08/README.md) | Does identity survive reload and rollback? | Same Billing run as 14G | [13 steps](fcis/poc-14g/results/evidence.json) |
| [POC-DDD09 · Value objects](ddd/poc-ddd09/README.md) | Where can construction and immutability fail? | Same run + Vogen 8.0.5 | [ID and collection controls](ddd/poc-ddd09/Values.cs) |
| [POC-DDD10 · Repository boundaries](ddd/poc-ddd10/README.md) | Can an adapter persist a child independently of its root? | 10.0.1xx + Python 3.12 + SQLite | [Eight cases](ddd/poc-ddd10/results/evidence.json) |
| [POC-DDD11 · Domain services](ddd/poc-ddd11/README.md) | Which callbacks hide I/O inside a calculation? | Same Phase 5 run | [Eight service probes](ddd/poc-ddd11/Services.cs) |
| [POC-DDD12 · Event lifecycle](ddd/poc-ddd12/README.md) | Which events survive rollback and redelivery? | Same Phase 5 run | [Fourteen event cases](ddd/poc-ddd12/events.py) |
| [POC-DDD13 · Domain invariants](ddd/poc-ddd13/README.md) | Can another writer bypass an amount guard? | Same Billing run as 14G | [Three routes](fcis/poc-14g/results/evidence.json) |
| [POC-DDD14 · Anemic model detection](ddd/poc-ddd14/README.md) | Does a handler honor a changed domain decision? | Same Phase 5 run | [Eight handlers](ddd/poc-ddd14/Handlers.cs) |
| [POC-DDD15 · Cross-aggregate transactions](ddd/poc-ddd15/README.md) | Which roots actually committed together? | Same Phase 5 run | [Ten schedules](ddd/poc-ddd15/transactions.py) |
| [POC-DDD16 · Real-world DDD benchmark](ddd/poc-ddd16/README.md) | How do the DDD readers score against roles written in team documents? | 10.0.1xx + Python 3.12 | [Per-rule counts](ddd/poc-ddd16/results/evidence.json) |
| [POC-DDD16A · Strategic DDD validation](ddd/poc-ddd16a/README.md) | How do proposals compare with module membership or reviewed labels? | Same Phase 7 run | [Scoring](ddd/poc-ddd16a/evaluate.py) |

## Architecture graph

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-GRAPH01 · Unified model](graph/poc-graph01/README.md) | Can 14O and DDD06D observations coexist without losing scope or provenance? | 10.0.1xx + Python 3.12 | [Producer replay](graph/poc-graph01/results/evidence.json) |
| [POC-GRAPH02 · Graph traversal](graph/poc-graph02/README.md) | Which paths match a directed pattern, and which still need review? | Same graph run | [Nine patterns](graph/poc-graph01/fixtures/queries.json) |
| [POC-GRAPH03 · Snapshots](graph/poc-graph03/README.md) | Does the graph survive reordering, serialization and reload? | Same graph run | [Round-trip and rejection checks](graph/poc-graph01/verify.py) |
| [POC-GRAPH04 · Incremental analysis](graph/poc-graph04/README.md) | Do cached project fragments match a clean rebuild? | 10.0.1xx + Python 3.12 | [Edit sequence](graph/poc-graph04/verify.py) |
| [POC-GRAPH05 · Graph diff](graph/poc-graph05/README.md) | Did a dependency change, move or lose evidence? | Same graph run | [Diff controls](graph/poc-graph05/verify.py) |
| [POC-GRAPH06 · Performance](graph/poc-graph06/README.md) | How much time and memory do cold and warm operations need? | Linux x64 | [Measurements](graph/poc-graph06/results.json) |

## Core

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-CORE01 · Python and C#](core/poc-core01/README.md) | Do both implementations reach the same gate decisions? | 11.0.101 + Python 3.12 | [16,492 cases](core/poc-core01/results/correctness.json) |
| [POC-CORE02 · Typed specification](core/poc-core02/README.md) | Can a typed reader preserve YAML diagnostics and source locations? | 11.0.101 + Python 3.12 | [96 checks](core/poc-core02/results/evidence.json) |
| [POC-CORE03 · Policy engine](core/poc-core03/README.md) | Can a functional policy engine replay both gate and dependency decisions? | 11.0.101 + Python 3.12 | [Gate and graph results](core/poc-core03/results/evidence.json) |
| [POC-CORE04 · Plugin protocol](core/poc-core04/README.md) | Can a .NET host detect missing or invalid evidence from Python and Node adapters? | 11.0.101 + Node 24 + Python 3.12 | [Protocol and live scans](core/poc-core04/results/evidence.json) |
| [POC-CORE05 · CLI distribution](core/poc-core05/README.md) | Can another repository install the CLI and analyzer from packages? | .NET 10 and 11 | [Installation results](core/poc-core05/results/evidence.json) |
| [POC-CORE06 · Self-hosting](core/poc-core06/README.md) | Can the framework detect violations in its own project graph and builds? | 11.0.101 + 10.0.1xx | [12 projects and 23 violations](core/poc-core06/results/evidence.json) |

## AI

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-AI01 · Specification integrity](ai/poc-ai01/README.md) | Can a trusted baseline detect weakened policy and removed checks? | Python 3.12 + Node 24 | [Integrity results](ai/poc-ai01/results/evidence.json) |
| [POC-AI02 · Cross-layer consistency](ai/poc-ai02/README.md) | Do data units, precision and nullability survive across layers? | Python 3.12 + 11.0.101 + Node 24 | [Consistency results](ai/poc-ai02/results/evidence.json) |
| [POC-AI03 · AI-generated code that passes its tests](ai/poc-ai03/README.md) | Which plausible generated changes pass unit tests yet violate architecture? | .NET 10 + Python 3.12 | [17 pairs](ai/poc-ai03/results/outcomes.md) · [Evidence](ai/poc-ai03/results/evidence.json) |
| [POC-AI04 · Architecture drift detection](ai/poc-ai04/README.md) | Which accepted risks expire, disappear or return across revisions? | .NET 10.0.405 + Git + Python 3.12 | [13 Git revisions](ai/poc-ai04/results/outcomes.md) · [Evidence](ai/poc-ai04/results/evidence.json) |
| [POC-AI05 · Agent feedback and automated repair](ai/poc-ai05/README.md) | Can agents repair findings without weakening the policy? | .NET 10 + Python 3.12 + Claude Code for new trials | [10 repairs and nine judge controls](ai/poc-ai05/results/outcomes.md) · [Prompt](ai/poc-ai05/prompt.md) |

## Database

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-DB01 · Database access](database/poc-db01/README.md) | Can Core and Shell avoid direct database dependencies? | 11.0.101 + Node 24 | [48 probes](database/poc-db01/results/outcomes.md) |
| [POC-DB03 · MongoDB document versions](database/poc-db03/README.md) | Do validators, stored documents and application versions agree? | .NET 10.0.405 + MongoDB 8.0.40 | [40 deployments](database/poc-db03/results/outcomes.md) |
| [POC-DB04 · Redis key ownership](database/poc-db04/README.md) | Do key prefixes, ACLs, formats and expiry match the owning service? | .NET 10.0.405 + Redis 8.12.2 | [35 deployments](database/poc-db04/results/outcomes.md) |
| [POC-DB05 · Cross-context ownership](database/poc-db05/README.md) | Can a permitted statement violate table ownership? | Phase 6 + SQLite | [Ten executions](database/poc-db05/ownership.py) |

## Messaging

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-MQ01 · Messaging boundaries](messaging/poc-mq01/README.md) | Can the gate separate broker SDK access from event data and adapter calls? | 11.0.101 + Node 24 | [147 probes](messaging/poc-mq01/results/outcomes.md) |
| [POC-MQ02 · Message contracts](messaging/poc-mq02/README.md) | Which message changes fail during a rolling deployment even when both same-version pairs pass? | Node 24 | [53 scenarios](messaging/poc-mq02/results/outcomes.md) |
| [POC-MQ03 · Outbox and inbox](messaging/poc-mq03/README.md) | Which transaction boundaries protect orders and inventory when a worker dies? | Python 3.12 + PostgreSQL 17 + RabbitMQ 4 | [23 scenarios](messaging/poc-mq03/results/outcomes.md) |
| [POC-MQ04 · Consumer idempotency](messaging/poc-mq04/README.md) | When can a Wolverine consumer repeat a reservation despite deduplication? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 | [20 scenarios](messaging/poc-mq04/results/outcomes.md) |
| [POC-MQ05 · Retries and dead letters](messaging/poc-mq05/README.md) | Does a broker ACK mean the reservation was committed, and where does a failed message go? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 Management | [20 scenarios](messaging/poc-mq05/results/outcomes.md) |
| [POC-MQ06 · Event ownership](messaging/poc-mq06/README.md) | Which publishers, bindings and actual receivers violate the event contract? | .NET 10.0.405 + RabbitMQ 4 Management | [23 scenarios](messaging/poc-mq06/results/outcomes.md) |
| [POC-MQ07 · Ordering and concurrency](messaging/poc-mq07/README.md) | Which per-order effects survive worker overlap, retries and redelivery? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 | [24 scenarios](messaging/poc-mq07/results/outcomes.md) |
| [POC-MQ08 · Sagas and distributed transactions](messaging/poc-mq08/README.md) | Do checkout decisions agree with committed stock and payment effects after deadlines, late replies and retries? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 | [37 scenarios](messaging/poc-mq08/results/outcomes.md) |
| [POC-MQ09 · Architecture drift](messaging/poc-mq09/README.md) | Which undeclared flows become possible when routing or broker permissions change? | .NET 10.0.405 + RabbitMQ 4 Management | [34 comparisons and 72 permission probes](messaging/poc-mq09/results/outcomes.md) |
| [POC-MQ10 · Failure injection and recovery](messaging/poc-mq10/README.md) | Which reservations survive a worker crash, a broker outage and replay without a missing or duplicate effect? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 Management | [21 cases and 35 policy controls](messaging/poc-mq10/results/outcomes.md) |

## Discovery

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-DISC01 · Unified discovery model](discovery/poc-disc01/README.md) | Can a shared graph retain source locations and uncertainty while reproducing existing policy results? | .NET 10.0.405 + Python 3.12 | [Example graph](discovery/poc-disc01/results/graph.json) · [23 MQ06 replays and 46 checks](discovery/poc-disc01/results/outcomes.md) |
| [POC-DISC02 · ASP.NET Core endpoints](discovery/poc-disc02/README.md) | How do route declarations, inherited policies and anonymous overrides compare with observed requests when fallback changes? | .NET 10.0.405 | [DISC01 graph](discovery/poc-disc02/results/graph.json) · [442 requests and 23 controls](discovery/poc-disc02/results/outcomes.md) |
| [POC-DISC03 · Keycloak configuration](discovery/poc-disc03/README.md) | Can a realm export preserve role namespaces, scope mappings and mapper settings while keeping sensitive fields out of reports? | .NET 10.0.405 + Keycloak 26.8.4 + Java 21 + Python 3.12 | [Round trip](discovery/poc-disc03/results/keycloak.json) · [53 controls](discovery/poc-disc03/results/outcomes.md) · [DISC01 graph](discovery/poc-disc03/results/graph.json) |
| [POC-DISC04 · RabbitMQ topology](discovery/poc-disc04/README.md) | Can exported definitions predict the queues reached before and after rejection? | .NET 10.0.405 + RabbitMQ 4 Management + Python 3.12 | [18 deployments and 53 controls](discovery/poc-disc04/results/outcomes.md) · [Inventory](discovery/poc-disc04/results/inventory.json) · [DISC01 graph](discovery/poc-disc04/results/graph.json) |
| [POC-DISC05 · Wolverine and MassTransit](discovery/poc-disc05/README.md) | Can both adapters recover runtime routes and handlers, and distinguish durable queues from persistent inboxes? | .NET 10.0.405 + Wolverine 7.4.3 + MassTransit 8.5.7 + RabbitMQ 4 + PostgreSQL 17 | [17 deployments](discovery/poc-disc05/results/outcomes.md) · [Observations](discovery/poc-disc05/results/evidence.json) · [Wolverine graph](discovery/poc-disc05/results/graph.json) |
| [POC-DISC06 · Conventions and exceptions](discovery/poc-disc06/README.md) | Can defaults and scoped approvals resolve HTTP and messaging requirements without relying on file order? | .NET 10.0.405 + YamlDotNet 18.1.2 + Python 3.12 | [20 snapshots](discovery/poc-disc06/results/outcomes.md) · [Decision traces](discovery/poc-disc06/results/evidence.json) |
| [POC-DISC07 · Cross-source architecture matching](discovery/poc-disc07/README.md) | Can matching preserve missing facts and distinguish same-name roles or unreachable queues? | .NET 10.0.405 + Python 3.12 + YamlDotNet 18.1.2 | [24 comparisons](discovery/poc-disc07/results/outcomes.md) · [Evidence](discovery/poc-disc07/results/evidence.json) |
| [POC-DISC08 · Architecture snapshot and drift detection](discovery/poc-disc08/README.md) | Can an incomplete inventory avoid reporting a false removal? | .NET 10.0.405 + Python 3.12 | [19 comparisons](discovery/poc-disc08/results/outcomes.md) · [Evidence](discovery/poc-disc08/results/evidence.json) |
| [POC-DISC09 · OPA comparison](discovery/poc-disc09/README.md) | Do OPA and the CH resolver agree, and which mistakes does each one catch? | .NET 10.0.405 + OPA 1.23.3 + Python 3.12 | [4,080 cases](discovery/poc-disc09/results/agreement.md) · [Same mistakes](discovery/poc-disc09/results/faults.md) |

## IAM

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-IAM01 · Authentication boundary](iam/poc-iam01/README.md) | Can we discover JWT validation settings and the selected scheme for each endpoint without a policy file? | .NET 10.0.405 + Python 3.12 + Java 21 + Keycloak 26.8.4 | [132 requests and 47 controls](iam/poc-iam01/results/outcomes.md) · [Keycloak test](iam/poc-iam01/verify_keycloak.py) |
| [POC-IAM02 · Endpoint authorization](iam/poc-iam02/README.md) | Which endpoints restrict access beyond sign-in, and do they require the intended permission? | .NET 10.0.405 + Python 3.12 + Java 21 + Keycloak 26.8.4 | [297 requests and 42 controls](iam/poc-iam02/results/outcomes.md) · [Optional conventions](iam/poc-iam02/conventions.example.yaml) · [Keycloak test](iam/poc-iam02/keycloak_access.py) |
| [POC-IAM03 · Keycloak configuration and role mapping](iam/poc-iam03/README.md) | Which direct, composite and scoped roles become usable permissions in real tokens? | .NET 10.0.405 + Python 3.12 + Java 21 + Keycloak 26.8.4 | [14 service accounts](iam/poc-iam03/results/outcomes.md) · [Evidence](iam/poc-iam03/results/evidence.json) |
| [POC-IAM04 · Cross-layer permission consistency](iam/poc-iam04/README.md) | Can HTTP and Wolverine agree and still admit unintended use-case calls? | .NET 10.0.405 + Python 3.12 + Java 21 + Keycloak 26.8.4 + Wolverine 7.4.3 | [150 paired calls](iam/poc-iam04/results/outcomes.md) · [Evidence](iam/poc-iam04/results/evidence.jsonl) |
| [POC-IAM05 · Resource ownership and authorization](iam/poc-iam05/README.md) | Can two users with the same action grant access each other's orders? | [.NET 10 + Keycloak + RabbitMQ + PostgreSQL](iam/authorization/README.md) | [12 pairs](iam/poc-iam05/results/outcomes.md) · [Evidence](iam/poc-iam05/results/evidence.jsonl) |
| [POC-IAM06 · Multi-tenant isolation](iam/poc-iam06/README.md) | Do conflicting tenant assertions reach another tenant's rows? | [.NET 10 + Keycloak + RabbitMQ + PostgreSQL](iam/authorization/README.md) | [18 pairs](iam/poc-iam06/results/outcomes.md) · [Evidence](iam/poc-iam06/results/evidence.jsonl) |
| [POC-IAM07 · Service-to-service authorization](iam/poc-iam07/README.md) | Does a service stay within its audience, scope and allowed operations over RabbitMQ? | [.NET 10 + Keycloak + RabbitMQ + PostgreSQL](iam/authorization/README.md) | [11 pairs](iam/poc-iam07/results/outcomes.md) · [Evidence](iam/poc-iam07/results/evidence.jsonl) |
| [POC-IAM08 · OAuth 2.0 and OIDC client configuration](iam/poc-iam08/README.md) | Which client settings match the chosen flow and callback contract? | [.NET 10 + Keycloak + OpenIddict](iam/policy-lab/README.md) | [26 registration checks](iam/poc-iam08/results/outcomes.md) · [Evidence](iam/poc-iam08/results/evidence.json) |
| [POC-IAM09 · Privilege escalation and permission drift detection](iam/poc-iam09/README.md) | Can changing a group, scope or mapper expand a reporter's permissions? | .NET 10.0.405 + Keycloak 26.8.4 + Python 3.12 + Java 21 | [21 transitions](iam/poc-iam09/results/outcomes.md) · [Evidence](iam/poc-iam09/results/evidence.json) |
| [POC-IAM10 · Runtime policy validation with Keycloak](iam/poc-iam10/README.md) | Do signed tokens yield the intended decision and handler count? | [.NET 10 + Keycloak + OpenIddict](iam/policy-lab/README.md) | [24 HTTP requests](iam/poc-iam10/results/outcomes.md) · [Evidence](iam/poc-iam10/results/evidence.json) |
| [POC-IAM11 · Fine-grained authorization and ABAC](iam/poc-iam11/README.md) | Can an approval depend on the caller, invoice and the operating window? | [.NET 10 + Keycloak + OpenIddict](iam/policy-lab/README.md) | [21 approval cases](iam/poc-iam11/results/outcomes.md) · [Evidence](iam/poc-iam11/results/evidence.json) |
| [POC-IAM12 · Identity provider abstraction](iam/poc-iam12/README.md) | Do permission claims and scopes lead to the same observable decisions? | [.NET 10 + Keycloak + OpenIddict](iam/policy-lab/README.md) | [43 paired decisions](iam/poc-iam12/results/outcomes.md) · [Evidence](iam/poc-iam12/results/evidence.json) |

## SonarQube

| Experiment | Question | Environment | Evidence |
|---|---|---|---|
| [POC-SQ01 · Native comparison](sonarqube/poc-sq01/README.md) | Which findings overlap with SonarQube Community Build? | 11.0.101 + Node 24 | [Comparison](sonarqube/poc-sq01/results/outcomes.md) |
| [POC-SQ02 · External issues](sonarqube/poc-sq02/README.md) | Do imported findings retain their locations and call paths? | 11.0.101 + Python 3.12 | [Three layouts](sonarqube/poc-sq02/results/outcomes.md) |
| [POC-SQ03 · Quality Gate and CI](sonarqube/poc-sq03/README.md) | Can the server gate enforce CH review and failure outcomes? | 11.0.101 | [Six analyses](sonarqube/poc-sq03/results/main.json) |
| [POC-SQ04 · Combined analysis](sonarqube/poc-sq04/README.md) | How much more is found when SonarQube and ch-arch run together? | SonarQube 26.12 + Python 3.12 | [Seven scans](sonarqube/poc-sq04/results/outcomes.md) · [Evidence](sonarqube/poc-sq04/results/evidence.json) |

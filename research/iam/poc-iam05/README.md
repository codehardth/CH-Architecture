# POC-IAM05 · Resource ownership

[Observed pairs](results/outcomes.md) · [Scenarios](Cases.cs) · [Rule](Policy.cs) · [Run all three studies](../authorization/README.md)

**สิทธิ์เขียนออเดอร์ไม่ได้บอกว่าเขียนออเดอร์ของใครได้** เมื่อปิดการตรวจเจ้าของ Bob อ่านออเดอร์ของ Alice ได้ และ Alice แก้ออเดอร์ของ Bob ได้ทั้งทาง HTTP และ RabbitMQ

We seed synthetic owners from the subjects of five independently validated user tokens in one Keycloak issuer. Both transports look up the current owner inside a PostgreSQL transaction. The subject comes from the verified identity. A self-asserted owner in a header or command does not confer access.

Ten guarded pairs include an owner with read permission only, a second owner, a missing order, anonymous access and a service-owned resource. Two controls switch off only the owner comparison. The read exposed the foreign row marker and each write incremented the foreign row once. Neither effect occurred under the complete policy.

The optional [read exception](../authorization/read-exception.example.yaml) permits one reader for one owner's order through an inclusive date. Six additional live pairs test the last day, expiry, subject, order, tenant and write restrictions. The baseline requires no file. Dates are controlled test inputs. A request that starts during an uncommitted transfer waits for it and then uses the new owner. An exception names the owner as well, so it ends when the order changes hands. The experiment does not address multiple issuers or hiding the existence of an order.

# POC-08 · Frontend purity and hidden effects

[Results](results/outcomes.md) · [Decisions](results/decisions.csv) · [Traces](results/evidence.json) · [Database boundaries](database.md)

**สรุป** เปรียบเทียบกฎ ESLint สองชุดกับตัวตรวจ TypeScript ของ CH บนโค้ดเดียวกัน ตัวทดลองตามการเรียกข้ามไฟล์ไปถึงการอ่านเวลาและ localStorage ได้ และแยกการแก้รายการของผู้เรียกออกจากรายการที่สร้างในฟังก์ชันได้ในตัวอย่างนี้ ผลตรวจไดรเวอร์ฐานข้อมูลฝั่ง Node แยกจากคะแนน Frontend ทุกกรณีเป็นการอ่านซอร์ส ไม่มีการเปิดฐานข้อมูลจริง

## What changed when the code moved into a helper?

In `hidden-storage`, the exported price function multiplies a number by a rate. The [fixture](cases.yaml) puts the rate provider in another file. The CH trace is `price → rate → read → Storage.getItem`. Reading mutable browser state makes the result depend on more than the function's arguments. A repair is to read storage in Shell and pass the applicable rate into Core. Passing a callback that hides the read still requires review.

In `helper-local` and `helper-input`, an identical helper calls `a.push(1)`. CH binds the argument at each call site. A local array used only to compute a length passes. Appending to the caller's array blocks. Functional's mutation rule reports the helper in both cases.

## Reproduce

Use a trusted Linux checkout with Node 24 (tested on 24.24.0) and npm 11.21.3. This experiment runs independently of POC-06 and POC-07.

```bash
cd research/fcis/poc-08
npm ci --ignore-scripts
npm test
```

`npm run report` regenerates the results. `npm test` compares all three files byte for byte. No TS fixture is executed, no database is contacted and no credentials are needed. An optional [C# check](database.md) uses POC-05.

The lockfile pins a scoped override for `deepmerge-ts` 8.0.0 because npm audit flagged the plugin's default 7.1.6 dependency. The override is outside the plugin's declared range. An isolated comparison with the original dependency reproduced the same evidence. The clean pinned installation reported zero known vulnerabilities at test time.

## Protocol

- [bench.mjs](bench.mjs) materializes the cases in a fresh directory. TypeScript 5.9.3 checks every fixture with strict types and no emit. Library declarations are loaded for symbol resolution with skipLibCheck enabled. A small JSX declaration supplies span and button types. No React runtime or browser is used.
- All three checkers see the same source files. The suite records a SHA-256 fingerprint and verifies that linting, analysis and policy controls do not modify the files. A compile failure, failed canary, unexpected lint error, invalid entry, incorrect test outcome or snapshot drift fails verification.
- **ESLint Functional 10.0.1** uses [immutable-data and no-expression-statements](https://github.com/eslint-functional/eslint-plugin-functional). These are style and mutation rules. **React Hooks 7.1.1** uses [react-hooks/purity](https://react.dev/reference/eslint-plugin-react-hooks/lints/purity) alone. Its intended scope is known impure calls during rendering. Use the React slice for that question. The full comparison measures coverage of our FCIS policy.
- A reported ESLint error in the entry file counts as block. Both plugins also scan the helpers, with helper diagnostics shown separately in the CSV and JSON. Neither helper-only findings nor arbitrary style diagnostics are proof of reachable effects. Including helper hits does not change these aggregate entry counts.
- The [CH prototype](checker.mjs) starts at the single exported function, uses TypeScript declarations and the [YAML policy](architecture.yaml), follows direct source calls, and tracks simple receiver origins. Every trace includes source locations and visited functions. A known violation (FC012) blocks. Unresolved operations (FC012U) require review. A block takes priority. Pass means no finding in scope.
- The normal score covers 35 Core functions and 14 React render or hook examples. Five unknowns and eleven Node data probes are outside the denominators. The emitter keeps the labels separate from the analyzers. Controls include shadowing, aliasing, unused helpers, traversal limits and removing the PostgreSQL rule while retaining MongoDB.

## Findings and limitations

Of 30 frontend effects, CH blocked 28 and requested review on two. Of 19 pure controls, 18 passed and one required review. The two functional rules blocked 11 effects and 4 pure controls. React purity flagged 2 of 8 effects on the React slice. These are small, hand-authored development fixtures. The CH rules were written alongside them. They cannot establish general accuracy or prove purity.

- `map-time` and `map-double` both need review because the scanner does not interpret the callback. `shallow-copy` also needs review because copying the array can retain shared elements. Functional flags the write in that case. Keep the original lint findings alongside CH traces.
- A callback created during rendering may execute later in Shell. The fixture oracle for `event-later` concerns render time only.
- The prototype has limited control-flow, escape and alias reasoning. It may miss module initialization, indirect access, getters, closure effects, complex destructuring and mutation hidden inside opaque code. It can overreport unreachable calls. This experiment runs outside the POC-04 gate.

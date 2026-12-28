import { readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { deepStrictEqual, strictEqual } from "node:assert";
import { parse } from "yaml";
import { compile, check } from "./contract.mjs";

const doc = parse(readFileSync("asyncapi.yaml", "utf8"));
const model = await compile(doc);
const rows = [];
const order = { id: "ก01", total: 0, placedAt: "2026-01-05T12:00:00Z" };
const subscription = { id: order.id };
const created = "order.created",
  changed = "order.changed",
  subscribe = "order.subscribe";
const sse = (data = order, event = created) =>
  "event: " + event + "\ndata: " + JSON.stringify(data) + "\n\n";
const ws = (event = changed, data = order) => JSON.stringify({ event, data });
function record(id, input, status, reason) {
  const result = check(model, input);
  deepStrictEqual([result.status, result.reason], [status, reason], id);
  const { chunks, ...capture } = input;
  rows.push({
    id,
    ...capture,
    bytes: Buffer.concat(chunks).toString("hex"),
    ...result,
  });
}
function feed(id, raw, status, reason, action = "send") {
  const chunks = Array.from(Buffer.from(raw), (byte) => Buffer.from([byte]));
  record(
    id,
    { transport: "sse", address: "/events", action, chunks },
    status,
    reason,
  );
}
function socket(id, raw, status, reason, action = "send", overrides = {}) {
  record(
    id,
    {
      transport: "ws",
      address: "/socket",
      action,
      chunks: [Buffer.from(raw)],
      ...overrides,
    },
    status,
    reason,
  );
}

feed("sse-utf8", sse(), "pass", "matched");
feed(
  "sse-crlf",
  (": heartbeat\n\nid: 7\n" + sse()).replaceAll("\n", "\r\n"),
  "pass",
  "matched",
);
feed("sse-multiline", sse().replace(",", ",\ndata: "), "pass", "matched");
feed("sse-batch", sse() + sse(), "pass", "matched");
feed("sse-bad-second", sse() + sse({}), "block", "payload");
feed("sse-other-channel", sse(order, changed), "block", "event");
feed("sse-default", sse().split("\n").slice(1).join("\n"), "block", "event");
feed("sse-reverse", sse(), "block", "direction", "receive");
feed("sse-type", sse({ ...order, total: "0" }), "block", "payload");
feed("sse-missing", sse(subscription), "block", "payload");
feed(
  "sse-invalid-date",
  sse({ ...order, placedAt: "yesterday" }),
  "block",
  "payload",
);
feed("sse-json", "event: order.created\ndata: {\n\n", "block", "json");
feed("sse-utf8-error", [255], "block", "utf8");
feed("sse-heartbeat", ": ping\n\n", "review", "no-event");
feed("sse-truncated", sse().slice(0, -1), "review", "incomplete");
feed("sse-pending-tail", sse() + "data: {", "review", "incomplete");
feed(
  "sse-event-without-data",
  sse() + "event: order.deleted\n\n",
  "review",
  "undispatched",
);
feed(
  "sse-misspelled-data",
  sse() + sse().replace("data:", "dta:"),
  "review",
  "undispatched",
);
feed(
  "sse-bad-after-undispatched",
  "event: order.created\n\n" + sse({}),
  "block",
  "payload",
);
feed(
  "sse-id-and-retry-only",
  "retry: 3000\n\n" + sse() + "id: 9\n\n",
  "pass",
  "matched",
);
socket("ws-send", ws(), "pass", "matched");
socket("ws-receive", ws(subscribe, subscription), "pass", "matched", "receive");
socket("ws-reverse-send", ws(), "block", "direction", "receive");
socket("ws-reverse-receive", ws(subscribe, subscription), "block", "direction");
socket("ws-unknown-event", ws("order.old"), "block", "event");
socket("ws-other-channel", ws(created), "block", "event");
socket("ws-empty-id", ws(subscribe, { id: "" }), "block", "payload", "receive");
socket("ws-wrong-schema", ws(subscribe, order), "block", "payload", "receive");
socket("ws-extra", ws(changed, { ...order, discount: 1 }), "block", "payload");
socket("ws-negative", ws(changed, { ...order, total: -1 }), "block", "payload");
socket("ws-array", "[]", "block", "envelope");
socket(
  "ws-extra-key",
  JSON.stringify({ ...JSON.parse(ws()), v: 1 }),
  "block",
  "envelope",
);
socket("ws-syntax", "{", "block", "json");
socket("ws-binary", ws(), "block", "binary", "send", { binary: true });
socket("ws-wrong-path", ws(), "block", "channel", "send", {
  address: "/events",
});
socket("ws-missing-direction", ws(), "check-failed", "capture", null);

for (const [id, mutate, reason] of [
  [
    "broken-ref",
    (d) =>
      (d.operations.subscribe.messages[0].$ref =
        "#/channels/socket/messages/gone"),
    "invalid-asyncapi",
  ],
  [
    "sse-contract",
    (d) => (d.operations.publishCreated.action = "receive"),
    "sse-direction",
  ],
  [
    "name-collision",
    (d) => (d.channels.socket.messages.subscribe.name = changed),
    "unsupported-message",
  ],
]) {
  const altered = structuredClone(doc);
  mutate(altered);
  let actual;
  try {
    await compile(altered);
  } catch (error) {
    actual = error.message;
  }
  strictEqual(actual, reason, id);
  rows.push({ id, status: "check-failed", reason: actual, payloadOnly: null });
}
const counts = Object.fromEntries(
  ["pass", "block", "review", "check-failed"].map((status) => [
    status,
    rows.filter((r) => r.status === status).length,
  ]),
);
const misses = rows.filter((r) => r.status === "block" && r.payloadOnly).length;
const summary =
  JSON.stringify(counts) +
  " · " +
  misses +
  " blocked captures accepted by the payload-only comparator";
const md = [
  "# Stream contract observations",
  "",
  summary,
  "",
  "| Probe | Verdict | Reason | Any schema accepts |",
  "|---|---|---|---|",
  ...rows.map(
    (r) =>
      "| " +
      [r.id, r.status, r.reason, r.payloadOnly ?? "n/a"].join(" | ") +
      " |",
  ),
  "",
].join("\n");
const mode = process.argv[2];
if (mode === "--write") mkdirSync("results", { recursive: true });
else strictEqual(mode, "--check");
for (const [name, body] of Object.entries({
  "evidence.json": JSON.stringify({ counts, misses, rows }, null, 2) + "\n",
  "outcomes.md": md,
})) {
  const path = "results/" + name;
  if (mode === "--write") writeFileSync(path, body);
  else strictEqual(readFileSync(path, "utf8") === body, true, "Stale " + path);
}
console.log(summary);

import { readFileSync } from "node:fs";
import { parse } from "yaml";

const doc = (name) =>
  parse(
    readFileSync(
      new URL("./contracts/" + name + ".yaml", import.meta.url),
      "utf8",
    ),
  );
export const example = {
  producerV1: doc("producer-v1"),
  consumerV1: doc("consumer-v1"),
  producerV2: doc("producer-v2"),
  consumerV2: doc("consumer-v2"),
};
const channel = (d) => d.channels.orders;
const message = (d) => channel(d).messages.created;
const payload = (d) => message(d).payload;
const fields = (d) => payload(d).properties;
const operation = (d) => Object.values(d.operations)[0];
function extra(d) {
  const copy = structuredClone(message(d));
  copy.name = "order.cancelled";
  channel(d).messages.cancelled = copy;
  operation(d).messages.push({ $ref: "#/channels/orders/messages/cancelled" });
}
const labels = [];
// Each mutation describes only contract inputs. Expectations never enter the engine.
function scenario(id, expect, change = () => {}, reason = null) {
  const docs = structuredClone(example);
  for (const d of [docs.producerV2, docs.consumerV2]) delete fields(d).currency;
  const {
    producerV1: p1,
    consumerV1: c1,
    producerV2: p2,
    consumerV2: c2,
  } = docs;
  change(p2, c2, p1, c1);
  labels.push({ id, expect, docs, reason });
}
function both(id, expect, change) {
  scenario(id, expect, (p, c) => {
    change(p);
    change(c);
  });
}
const pass = "pass pass pass pass";
const producer = "pass block pass pass";
const consumer = "pass pass block pass";
const mixed = "pass block block pass";
const target = "pass pass block block";
const check = "check-failed";
scenario("unchanged", pass);
labels.push({ id: "optional-closed", expect: producer, docs: example });
scenario("optional-tolerant", pass, (p, c, _, old) => {
  fields(p).currency = fields(c).currency = { type: "string" };
  payload(old).additionalProperties = true;
});
scenario("open-writer-new-constraint", consumer, (p, c, old, oldReader) => {
  for (const d of [old, oldReader, c]) payload(d).additionalProperties = true;
  fields(c).currency = { type: "string" };
});
both("new-required", mixed, (d) => {
  fields(d).currency = { type: "string" };
  payload(d).required.push("currency");
  if (message(d).examples) message(d).examples[0].payload.currency = "THB";
});
both("removed-required", mixed, (d) => {
  delete fields(d).total;
  payload(d).required = ["id"];
  if (message(d).examples) delete message(d).examples[0].payload.total;
});
both("required-to-optional", producer, (d) => (payload(d).required = ["id"]));
both("integer-to-number", producer, (d) => (fields(d).total.type = "number"));
both("integer-to-string", mixed, (d) => {
  fields(d).total = { type: "string" };
  if (message(d).examples) message(d).examples[0].payload.total = "0";
});
both("lower-minimum", producer, (d) => (fields(d).total.minimum = -1));
both("new-maximum", consumer, (d) => (fields(d).total.maximum = 100));
both("shorter-id", producer, (d) => (fields(d).id.minLength = 0));
both("longer-id-required", consumer, (d) => (fields(d).id.minLength = 3));
both("id-max-length", consumer, (d) => (fields(d).id.maxLength = 10));
scenario("writer-narrows", pass, (p) => (fields(p).total.maximum = 100));
scenario("reader-widens", pass, (_, c) => (fields(c).total.type = "number"));
scenario("enum-widens", producer, (p, c, p1, c1) => {
  for (const d of [p1, c1]) fields(d).total.enum = [0, 1];
  for (const d of [p, c]) fields(d).total.enum = [0, 1, 2];
});
scenario("enum-narrows", consumer, (p, c, p1, c1) => {
  for (const d of [p1, c1]) fields(d).total.enum = [0, 1, 2];
  for (const d of [p, c]) fields(d).total.enum = [0, 1];
});
scenario("nested-required", consumer, (p, c, p1, c1) => {
  for (const d of [p, c, p1, c1])
    fields(d).shipping = {
      type: "object",
      properties: { zone: { type: "integer" } },
      additionalProperties: false,
    };
  for (const d of [p, c]) fields(d).shipping.required = ["zone"];
});
scenario("array-items", producer, (p, c, p1, c1) => {
  for (const d of [p, c, p1, c1]) {
    fields(d).items = {
      type: "array",
      items: { type: "string", minLength: 1 },
    };
    if (message(d).examples) message(d).examples[0].payload.items = ["item"];
  }
  for (const d of [p, c]) fields(d).items.items.minLength = 0;
});
scenario("array-length", consumer, (p, c, p1, c1) => {
  for (const d of [p, c, p1, c1])
    fields(d).items = { type: "array", items: { type: "integer" } };
  for (const d of [p, c]) fields(d).items.maxItems = 2;
});
both(
  "header-added",
  producer,
  (d) => (message(d).headers.properties.correlationId = { type: "string" }),
);
both("header-optional", producer, (d) => (message(d).headers.required = []));
scenario("reader-requires-header", target, (_, c) => {
  message(c).headers.properties.requestId = { type: "string" };
  message(c).headers.required.push("requestId");
});
scenario("missing-header-contract", producer, (p, c) => {
  delete message(p).headers;
  delete message(p).examples[0].headers;
  delete message(c).headers;
});
scenario("reader-undocumented-headers", pass, (_, c, _old, c1) => {
  for (const d of [c, c1]) delete message(d).headers;
});
scenario("producer-omits-headers", pass, (p, c, _, c1) => {
  delete message(p).headers;
  delete message(p).examples[0].headers;
  for (const d of [c, c1]) message(d).headers.required = [];
});
both("changed-address", mixed, (d) => (channel(d).address = "shop.orders.v2"));
both("changed-event", mixed, (d) => (message(d).name = "orders.created"));
both("changed-transport", mixed, (d) => (channel(d)["x-transport"] = "kafka"));
scenario(
  "missing-publication",
  "pass block pass block",
  (p) => (message(p).name = "other"),
);
scenario("unsubscribed-publication", pass, (p) => extra(p));
scenario("new-subscription", "pass pass review pass", (p, c) => {
  extra(p);
  extra(c);
});
scenario("late-publication", "block pass block pass", (p, c, _, c1) => {
  for (const d of [p, c, c1]) extra(d);
});
scenario("unpublished-subscription", target, (_, c) => extra(c));
scenario("removed-subscription", "review", (p, _, p1, c1) => {
  extra(p);
  extra(p1);
  extra(c1);
});
scenario("second-event-incompatible", target, (p, c, p1, c1) => {
  for (const d of [p, c, p1, c1]) extra(d);
  channel(c).messages.cancelled.payload.properties.total.maximum = 5;
});
scenario(
  "baseline-broken",
  "block block pass pass",
  (_, c, p1, c1) => (fields(c1).total.maximum = 0),
);
scenario("sample-breaks", producer, (p, c) => {
  fields(c).total.minimum = fields(p).total.minimum = -1;
  message(p).examples.push({
    headers: { traceId: "t" },
    payload: { id: "2", total: -1 },
  });
});
scenario(
  "pattern-unproven",
  "pass pass review review",
  (_, c) => (fields(c).id.pattern = "^.+$"),
);
scenario(
  "large-bound-unproven",
  "pass pass review review",
  (_, c) => (fields(c).id.maxLength = 2000),
);
scenario("typed-extra-fields", "pass pass review review", (p, c, p1, c1) => {
  for (const d of [p, p1, c1])
    payload(d).additionalProperties = { type: "string" };
  payload(c).additionalProperties = { type: "integer" };
});
scenario("block-over-review", target, (_, c) => {
  fields(c).id.pattern = "^.+$";
  fields(c).total.maximum = 5;
});
scenario(
  "bad-producer-example",
  check,
  (p) => delete message(p).examples[0].payload.id,
  "invalid-example",
);
scenario(
  "no-producer-example",
  check,
  (p) => delete message(p).examples,
  "missing-example",
);
scenario(
  "wrong-direction",
  check,
  (p) => (operation(p).action = "receive"),
  "wrong-direction",
);
scenario(
  "missing-binding",
  check,
  (p) => delete operation(p).messages,
  "missing-binding",
);
scenario(
  "ambiguous-route",
  check,
  (p) => {
    extra(p);
    channel(p).messages.cancelled.name = message(p).name;
  },
  "duplicate-route",
);
scenario(
  "external-ref",
  check,
  (p) => (operation(p).channel.$ref = "https://invalid.invalid/schema"),
  "unsupported-ref",
);
scenario(
  "schema-ref",
  check,
  (p) => (fields(p).id = { $ref: "#/components/schemas/ID" }),
  "unsupported-ref",
);
scenario(
  "broken-ref",
  check,
  (p) => (operation(p).messages[0].$ref = "#/channels/orders/messages/missing"),
  "invalid-asyncapi",
);
scenario(
  "unbound-message",
  check,
  (p) => (channel(p).messages.unused = { ...message(p), name: "unused" }),
  "unused-message",
);
scenario(
  "unknown-schema-keyword",
  check,
  (p) => (fields(p).total.minimun = 0),
  "invalid-schema",
);
export default labels;

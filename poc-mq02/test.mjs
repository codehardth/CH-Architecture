import assert from "node:assert/strict";
import { test } from "node:test";
import { spawnSync } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { validator, compile } from "./contracts.mjs";
import { covers } from "./inclusion.mjs";
import { example } from "./fixtures.mjs";
import { rollout } from "./rollout.mjs";

test("finite differential check for positive containment decisions", () => {
  const ajv = validator();
  const propertySchemas = [
    { type: "integer" },
    { type: "number", minimum: 0 },
    { type: "integer", enum: [0, 1] },
    { type: "string" },
    { type: "string", maxLength: 1 },
    { type: "string", const: "a" },
    { type: "boolean" },
    { type: "null" },
    { type: "array", items: { type: "integer" }, maxItems: 2 },
    { type: "array", items: { type: "number" } },
  ];
  const models = [];
  for (const prop of propertySchemas)
    for (const required of [[], ["v"]])
      for (const additionalProperties of [true, false]) {
        const schema = {
          type: "object",
          properties: { v: prop },
          required,
          additionalProperties,
        };
        models.push({ schema, validate: ajv.compile(schema) });
      }
  const values = [
    null,
    -1,
    0,
    1,
    2,
    0.5,
    true,
    false,
    "",
    "a",
    "b",
    "ab",
    "ก",
    [],
    [0],
    [0, 1, 2],
    [0.5],
    {},
  ];
  const corpus = [
    {},
    { other: 1 },
    ...values.flatMap((v) => [{ v }, { v, other: 1 }]),
  ];
  let claims = 0;
  for (const w of models)
    for (const r of models) {
      if (!covers(w.schema, r.schema)) continue;
      claims++;
      for (const x of corpus) {
        if (w.validate(x))
          assert.ok(r.validate(x), JSON.stringify([w.schema, r.schema, x]));
      }
    }
  assert.ok(claims > models.length);
});

test("contains only a supported implication, with unknowns sent for review", () => {
  assert.ok(
    covers({ type: "integer", minimum: 5 }, { type: "number", minimum: 0 }),
  );
  assert.ok(!covers({ type: "number" }, { type: "integer" }));
  assert.ok(!covers({ type: "string" }, { type: "string", pattern: "^x" }));
  assert.ok(
    !covers(
      { type: "string", const: "x" },
      { type: "string", const: "x", enum: ["y"] },
    ),
  );
  assert.ok(
    !covers(
      { type: "object" },
      { type: "object", properties: { v: { type: "string" } } },
    ),
  );
  assert.ok(
    !covers(
      { type: "array", items: { type: "string" } },
      { type: "array", items: false },
    ),
  );
  // Typed extra fields are neither open nor closed.
  const extras = (additionalProperties) => ({
    type: "object",
    additionalProperties,
  });
  assert.ok(!covers(extras({ type: "string" }), extras({ type: "integer" })));
  assert.ok(!covers(extras(true), extras({ type: "integer" })));
});

test("the release example catches an optional field even though all examples pass", async () => {
  const report = await rollout(example);
  assert.deepEqual(
    report.results.map((r) => r.status),
    ["pass", "block", "pass", "pass"],
  );
  const hit = report.results[1].events[0];
  assert.equal(hit.source, "generated");
  assert.equal(hit.witness.payload.currency, "THB");
  assert.equal(hit.params.additionalProperty, "currency");
  assert.equal(hit.witness.headers.traceId, "trace-01");
});

test("renaming a document-local channel key keeps the same route", async () => {
  const doc = structuredClone(example.consumerV1);
  doc.channels.local = doc.channels.orders;
  delete doc.channels.orders;
  doc.operations.receiveCreated.channel.$ref = "#/channels/local";
  doc.operations.receiveCreated.messages[0].$ref =
    "#/channels/local/messages/created";
  const routes = await compile(doc, "receive");
  assert.deepEqual([...routes.values()][0].route, {
    transport: "amqp",
    address: "shop.orders",
    event: "order.created",
  });
});

test("CLI uses 0, 1, 2 and 3 for distinct outcomes and rejects duplicate YAML keys", () => {
  const dir = mkdtempSync(join(tmpdir(), "mq02-"));
  try {
    const producer = "contracts/producer-v1.yaml",
      consumer = "contracts/consumer-v1.yaml";
    const check = (files, code, status) => {
      const r = spawnSync(process.execPath, ["check.mjs", ...files], {
        encoding: "utf8",
        timeout: 60000,
      });
      assert.equal(r.status, code, r.stderr + " " + r.stdout);
      assert.equal(JSON.parse(r.stdout).status, status);
    };
    check([producer, consumer, producer, consumer], 0, "pass");
    check(
      [
        producer,
        consumer,
        "contracts/producer-v2.yaml",
        "contracts/consumer-v2.yaml",
      ],
      1,
      "block",
    );
    const file = join(dir, "input.yaml");
    writeFileSync(file, "version: 1\nversion: 2\n");
    check([producer, file, producer, consumer], 2, "check-failed");
    const limited = structuredClone(example.consumerV1);
    limited.channels.orders.messages.created.payload.properties.id.maxLength = 2000;
    writeFileSync(file, JSON.stringify(limited));
    check([producer, consumer, producer, file], 3, "review");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("a receiver that declares no subscriptions cannot silently pass", async () => {
  const d = structuredClone(example.consumerV2);
  d.operations = {};
  await assert.rejects(
    compile(d, "receive"),
    /unused-message|invalid-asyncapi/,
  );
});

test("an invalid later contract cannot be masked by an earlier incompatibility", async () => {
  const docs = structuredClone(example);
  docs.consumerV2.channels.orders.messages.created.payload.properties.id = {
    $ref: "https://invalid.invalid/id",
  };
  assert.deepEqual(await rollout(docs), {
    status: "check-failed",
    document: "consumerV2",
    reason: "unsupported-ref",
  });
});

import { compile } from "./contracts.mjs";
import { compare } from "./inclusion.mjs";

export const exits = { pass: 0, block: 1, "check-failed": 2, review: 3 };
const phases = [
  ["baseline", "producerV1", "consumerV1"],
  ["producer-first", "producerV2", "consumerV1"],
  ["consumer-first", "producerV1", "consumerV2"],
  ["target", "producerV2", "consumerV2"],
];
function worst(rows) {
  return ["check-failed", "block", "review", "pass"].find((s) =>
    rows.some((r) => r.status === s),
  );
}

function pair(writer, reader) {
  const events = [];
  for (const [key, consumer] of reader) {
    const producer = writer.get(key);
    const result = producer
      ? compare(producer, consumer)
      : { status: "block", reason: "missing-route" };
    events.push({ route: consumer.route, ...result });
  }
  return { status: worst(events), events };
}

export async function rollout(docs, load = compile) {
  const models = {};
  for (const name of ["producerV1", "consumerV1", "producerV2", "consumerV2"]) {
    try {
      models[name] = await load(
        docs[name],
        name.startsWith("producer") ? "send" : "receive",
      );
    } catch (error) {
      return { status: "check-failed", document: name, reason: error.message };
    }
  }
  const results = phases.map(([phase, writer, reader]) => ({
    phase,
    ...pair(models[writer], models[reader]),
  }));
  // Surface subscription deletion even when the other routes still pass.
  const removed = [...models.consumerV1]
    .filter(([k]) => !models.consumerV2.has(k))
    .map(([, m]) => m.route);
  const status = worst(
    removed.length ? [...results, { status: "review" }] : results,
  );
  return { status, removed, results };
}

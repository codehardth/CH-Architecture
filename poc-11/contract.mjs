import { Parser } from "@asyncapi/parser";
import Ajv from "ajv";
import formats from "ajv-formats";
import { createParser } from "eventsource-parser";

function requireConfig(ok, reason) {
  if (!ok) throw new Error(reason);
}
const key = (...parts) => JSON.stringify(parts);
export async function compile(doc) {
  const json = JSON.stringify(doc, (k, v) => {
    if (k === "$ref")
      requireConfig(
        typeof v === "string" && v.startsWith("#/channels/"),
        "unsupported-ref",
      );
    return v;
  });
  const { document, diagnostics } = await new Parser().parse(json);
  requireConfig(
    document && !diagnostics.some((d) => d.severity === 0),
    "invalid-asyncapi",
  );
  requireConfig(
    doc.asyncapi === "3.0.0" && doc.defaultContentType === "application/json",
    "unsupported-profile",
  );
  const ajv = formats(new Ajv({ strict: true, validateFormats: true }));
  const routes = new Map(),
    messages = new Map(),
    allowed = new Set();
  for (const [id, ch] of Object.entries(doc.channels)) {
    const transport = ch["x-transport"];
    requireConfig(
      ["sse", "ws"].includes(transport) &&
        ch.address &&
        !routes.has(ch.address),
      "ambiguous-channel",
    );
    routes.set(ch.address, transport);
    const names = new Set();
    for (const [alias, m] of Object.entries(ch.messages)) {
      requireConfig(
        m.name &&
          !names.has(m.name) &&
          !m.headers &&
          !m.contentType &&
          m.payload?.type === "object",
        "unsupported-message",
      );
      names.add(m.name);
      messages.set("#/channels/" + id + "/messages/" + alias, {
        id,
        address: ch.address,
        name: m.name,
        validate: ajv.compile(m.payload),
      });
    }
  }
  for (const op of Object.values(doc.operations)) {
    requireConfig(
      op.messages?.length &&
        !op.reply &&
        ["send", "receive"].includes(op.action),
      "unsupported-operation",
    );
    for (const ref of op.messages) {
      const m = messages.get(ref.$ref);
      requireConfig(
        m && op.channel.$ref === "#/channels/" + m.id,
        "wrong-reference",
      );
      requireConfig(
        routes.get(m.address) !== "sse" || op.action === "send",
        "sse-direction",
      );
      allowed.add(key(m.address, m.name, op.action));
    }
  }
  requireConfig(
    messages.size &&
      [...messages.values()].every((m) =>
        ["send", "receive"].some((a) => allowed.has(key(m.address, m.name, a))),
      ),
    "unused-message",
  );
  return { routes, allowed, messages: [...messages.values()] };
}

function wsEvents(text) {
  let envelope;
  try {
    envelope = JSON.parse(text);
  } catch {
    return { error: "json" };
  }
  if (
    !envelope ||
    typeof envelope.event !== "string" ||
    !Object.hasOwn(envelope, "data") ||
    Object.keys(envelope).length !== 2
  )
    return { error: "envelope" };
  return { events: [{ name: envelope.event, data: envelope.data }] };
}
function sseEvents(chunks) {
  const events = [];
  const parser = createParser({ onEvent: (e) => events.push(e) });
  for (const part of chunks) parser.feed(part);
  // A capture can end mid-event. Never count an undispatched tail as a pass.
  const blocks = chunks.join("").replaceAll(/\r\n?/g, "\n").split("\n\n");
  const tail = blocks.pop();
  const pending = tail.split("\n").some((s) => s && !s.startsWith(":"));
  // Clients silently drop a block without data. Blocks that only set id or retry are normal.
  const dropped = blocks.some((block) => {
    const fields = block
      .split("\n")
      .filter((s) => s && !s.startsWith(":"))
      .map((s) => s.split(":", 1)[0]);
    return (
      !fields.includes("data") &&
      fields.some((f) => !["id", "retry"].includes(f))
    );
  });
  const parsed = [];
  for (const e of events) {
    try {
      parsed.push({ name: e.event || "message", data: JSON.parse(e.data) });
    } catch {
      return { error: "json" };
    }
  }
  const doubt = dropped ? "undispatched" : pending ? "incomplete" : null;
  return { events: parsed, doubt };
}
function result(status, reason, payloadOnly = null) {
  return { status, reason, payloadOnly };
}
export function check(
  model,
  { transport, address, action, chunks, binary = false },
) {
  if (
    !["send", "receive"].includes(action) ||
    !["ws", "sse"].includes(transport) ||
    !address ||
    !Array.isArray(chunks) ||
    !chunks.every((c) => c instanceof Uint8Array)
  )
    return result("check-failed", "capture");
  if (model.routes.get(address) !== transport)
    return result("block", "channel");
  if (binary) return result("block", "binary");
  let parts;
  try {
    const decoder = new TextDecoder("utf-8", { fatal: true });
    parts = chunks.map((b) => decoder.decode(b, { stream: true }));
    parts.push(decoder.decode());
  } catch {
    return result("block", "utf8");
  }
  const frame =
    transport === "sse" ? sseEvents(parts) : wsEvents(parts.join(""));
  if (frame.error) return result("block", frame.error);
  if (!frame.events.length)
    return result("review", frame.doubt ?? "no-event");
  // Deliberately weak comparator: would ANY declared schema accept each payload?
  const payloadOnly = frame.events.every((e) =>
    model.messages.some((m) => m.validate(e.data)),
  );
  for (const e of frame.events) {
    const message = model.messages.find(
      (m) => m.address === address && m.name === e.name,
    );
    if (!message) return result("block", "event", payloadOnly);
    if (!model.allowed.has(key(address, e.name, action)))
      return result("block", "direction", payloadOnly);
    if (!message.validate(e.data))
      return result("block", "payload", payloadOnly);
  }
  return frame.doubt
    ? result("review", frame.doubt, payloadOnly)
    : result("pass", "matched", payloadOnly);
}

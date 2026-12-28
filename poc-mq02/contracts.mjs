import { Parser } from "@asyncapi/parser";
import Ajv from "ajv";
import formats from "ajv-formats";

function requireConfig(ok, reason) {
  if (!ok) throw new Error(reason);
}
const record = (v) => v !== null && typeof v === "object" && !Array.isArray(v);
const token = (s) => typeof s === "string" && /^[a-zA-Z0-9_.:-]+$/.test(s);
function allowed(obj, keys) {
  requireConfig(
    record(obj) && Object.keys(obj).every((k) => keys.includes(k)),
    "unsupported-profile",
  );
}

// Only operation -> local channel/message references are permitted.
// Check BEFORE handing a document to a resolver.
function preflight(doc) {
  const refs = new Set();
  for (const op of Object.values(doc?.operations ?? {})) {
    refs.add(op?.channel);
    for (const msg of Array.isArray(op?.messages) ? op.messages : [])
      refs.add(msg);
  }
  return JSON.stringify(doc, function (k, v) {
    if (k === "$ref")
      requireConfig(
        refs.has(this) &&
          typeof v === "string" &&
          /^#\/channels\/[a-zA-Z0-9_.:-]+(\/messages\/[a-zA-Z0-9_.:-]+)?$/.test(
            v,
          ),
        "unsupported-ref",
      );
    if (
      k === "$id" ||
      k === "$schema" ||
      k === "__proto__" ||
      k === "externalValue"
    )
      throw new Error("unsupported-profile");
    if (typeof v === "number")
      requireConfig(
        Number.isFinite(v) && Math.abs(v) <= Number.MAX_SAFE_INTEGER,
        "unsafe-number",
      );
    return v;
  });
}

export function validator() {
  return formats(
    new Ajv({
      strict: true,
      ownProperties: true,
      validateFormats: true,
      addUsedSchema: false,
    }),
  );
}

const emptyHeaders = {
  type: "object",
  properties: {},
  additionalProperties: false,
};

// A reader that documents no headers has not promised to reject any.
const anyHeaders = { type: "object" };

const parser = new Parser();
export async function compile(doc, role) {
  const json = preflight(doc);
  const { document, diagnostics } = await parser.parse(json);
  requireConfig(
    document && !diagnostics.some((d) => d.severity === 0),
    "invalid-asyncapi",
  );
  allowed(doc, [
    "asyncapi",
    "info",
    "defaultContentType",
    "channels",
    "operations",
  ]);
  requireConfig(
    doc.asyncapi === "3.0.0" &&
      doc.defaultContentType === "application/json" &&
      record(doc.channels) &&
      record(doc.operations),
    "unsupported-profile",
  );
  const routes = new Map(),
    messages = new Map(),
    ajv = validator();
  for (const [channel, ch] of Object.entries(doc.channels)) {
    allowed(ch, ["address", "x-transport", "messages", "description"]);
    const transport = ch["x-transport"];
    requireConfig(
      token(channel) &&
        token(ch.address) &&
        token(transport) &&
        record(ch.messages) &&
        Object.keys(ch.messages).length,
      "invalid-channel",
    );
    for (const [alias, m] of Object.entries(ch.messages)) {
      allowed(m, [
        "name",
        "description",
        "headers",
        "payload",
        "examples",
        "contentType",
      ]);
      requireConfig(
        token(alias) &&
          token(m.name) &&
          m.payload?.type === "object" &&
          (m.headers === undefined || m.headers?.type === "object") &&
          (m.contentType ?? doc.defaultContentType) === "application/json",
        "unsupported-message",
      );
      const route = { transport, address: ch.address, event: m.name };
      const undocumented = role === "send" ? emptyHeaders : anyHeaders;
      const schema = { headers: m.headers ?? undocumented, payload: m.payload };
      let validate;
      try {
        validate = {
          headers: ajv.compile(schema.headers),
          payload: ajv.compile(schema.payload),
        };
      } catch {
        throw new Error("invalid-schema");
      }
      const examples = (m.examples ?? []).map((e) => ({
        headers: e.headers === undefined ? {} : e.headers,
        payload: e.payload,
      }));
      requireConfig(role !== "send" || examples.length > 0, "missing-example");
      for (const e of examples)
        requireConfig(
          validate.headers(e.headers) && validate.payload(e.payload),
          "invalid-example",
        );
      const ref = "#/channels/" + channel;
      messages.set(ref + "/messages/" + alias, {
        channel: ref,
        route,
        schema,
        validate,
        examples,
      });
    }
  }
  for (const op of Object.values(doc.operations)) {
    allowed(op, ["action", "channel", "messages", "description"]);
    requireConfig(op.action === role, "wrong-direction");
    requireConfig(
      Array.isArray(op.messages) && op.messages.length,
      "missing-binding",
    );
    allowed(op.channel, ["$ref"]);
    for (const ref of op.messages) {
      allowed(ref, ["$ref"]);
      const msg = messages.get(ref.$ref);
      requireConfig(msg && msg.channel === op.channel.$ref, "invalid-binding");
      const key = JSON.stringify(msg.route);
      requireConfig(!routes.has(key), "duplicate-route");
      routes.set(key, msg);
    }
  }
  requireConfig(
    routes.size > 0 && routes.size === messages.size,
    "unused-message",
  );
  return routes;
}

import { isDeepStrictEqual as same } from "node:util";

// Sufficient conditions for every writer value to satisfy the reader.
// Unknown implications must go to witness search, never to an optimistic pass.
const keys = {
  object: ["properties", "required", "additionalProperties"],
  array: ["items", "minItems", "maxItems"],
  integer: ["minimum", "maximum"],
  number: ["minimum", "maximum"],
  string: ["minLength", "maxLength"],
  boolean: [],
  null: [],
};
function supported(schema) {
  if (
    !schema ||
    typeof schema.type !== "string" ||
    !Object.hasOwn(keys, schema.type)
  )
    return false;
  if (schema.enum && Object.hasOwn(schema, "const")) return false;
  const allowed = [
    "type",
    "title",
    "description",
    "enum",
    "const",
    ...keys[schema.type],
  ];
  if (!Object.keys(schema).every((k) => allowed.includes(k))) return false;
  if (
    schema.type === "object" &&
    typeof (schema.additionalProperties ?? true) !== "boolean"
  )
    return false;
  if (
    schema.type === "array" &&
    (Array.isArray(schema.items) || typeof schema.items === "boolean")
  )
    return false;
  return true;
}
const finite = (s) => (Object.hasOwn(s, "const") ? [s.const] : s.enum);
const subset = (w, r, min, max) =>
  (w[min] ?? -Infinity) >= (r[min] ?? -Infinity) &&
  (w[max] ?? Infinity) <= (r[max] ?? Infinity);

export function covers(w, r) {
  if (same(w, r) || r === true || (r && Object.keys(r).length === 0))
    return true;
  if (!supported(w) || !supported(r)) return false;
  if (r.type !== w.type && !(w.type === "integer" && r.type === "number"))
    return false;
  if (finite(r) && !finite(w)?.every((x) => finite(r).some((y) => same(x, y))))
    return false;
  switch (r.type) {
    case "object": {
      const wp = w.properties ?? {},
        rp = r.properties ?? {};
      const open = w.additionalProperties !== false;
      if ((r.required ?? []).some((k) => !w.required?.includes(k)))
        return false;
      if (
        r.additionalProperties === false &&
        (open || Object.keys(wp).some((k) => !Object.hasOwn(rp, k)))
      )
        return false;
      // An open writer can already use a newly typed optional reader field
      // with a different type. Checking only shared properties is unsound.
      return Object.entries(rp).every(([k, v]) =>
        Object.hasOwn(wp, k) ? covers(wp[k], v) : !open || covers({}, v),
      );
    }
    case "array":
      return (
        subset(w, r, "minItems", "maxItems") &&
        covers(w.items ?? {}, r.items ?? {})
      );
    case "number":
    case "integer":
      return subset(w, r, "minimum", "maximum");
    case "string":
      return subset(w, r, "minLength", "maxLength");
    default:
      return true;
  }
}

function seed(s, depth = 0) {
  if (depth > 8) return null;
  if (finite(s)) return finite(s)[0];
  if (s.type === "object")
    return Object.fromEntries(
      (s.required ?? []).map((k) => [
        k,
        seed(s.properties?.[k] ?? {}, depth + 1),
      ]),
    );
  if (s.type === "string") return "x".repeat(Math.min(128, s.minLength ?? 1));
  if (s.type === "array") return [];
  if (s.type === "boolean") return false;
  if (s.type === "null") return null;
  return s.minimum ?? s.maximum ?? 0;
}

// Try one change at a time. The caller validates every candidate against
// BOTH compiled schemas. A failed search cannot establish compatibility.
function* variants(w, r, current, depth = 0) {
  if (depth > 8 || covers(w, r)) return;
  yield* finite(w) ?? [];
  yield* [null, false, true, 0, 1, -1, 0.5, "", "x", [], {}];
  if (w.type === "number" || w.type === "integer") {
    for (const n of [w.minimum, w.maximum, r.minimum, r.maximum]) {
      if (Number.isFinite(n)) yield* [n, n - 1, n + 1, n + 0.5, n - 0.5];
    }
  }
  if (w.type === "string" || w.type === "array") {
    const string = w.type === "string";
    const min = string ? "minLength" : "minItems",
      max = string ? "maxLength" : "maxItems";
    const item =
      Array.isArray(current) && current.length
        ? current[0]
        : seed(w.items ?? {});
    for (const n of [w[min], w[max], r[min], r[max], 1]) {
      for (const size of [n, n - 1, n + 1]) {
        if (!Number.isInteger(size) || size < 0 || size > 128) continue;
        yield string ? "x".repeat(size) : Array(size).fill(item);
      }
    }
    if (!string && w.items && r.items) {
      const arr = Array.isArray(current) && current.length ? current : [item];
      for (const v of variants(w.items, r.items, item, depth + 1))
        yield [v, ...arr.slice(1)];
    }
  }
  if (w.type !== "object") return;
  const obj =
    current && typeof current === "object" && !Array.isArray(current)
      ? current
      : seed(w);
  const wp = w.properties ?? {},
    rp = r.properties ?? {};
  const fields = new Set([...Object.keys(wp), ...Object.keys(rp)]);
  if (w.additionalProperties !== false) {
    let extra = "extra";
    while (fields.has(extra)) extra += "_";
    yield { ...obj, [extra]: 1 };
  }
  for (const k of fields) {
    const copy = { ...obj };
    delete copy[k];
    yield copy;
    if (!Object.hasOwn(wp, k) && w.additionalProperties === false) continue;
    const left = Object.hasOwn(wp, k) ? wp[k] : {};
    const right = Object.hasOwn(rp, k) ? rp[k] : {};
    const value = Object.hasOwn(obj, k) ? obj[k] : seed(left);
    yield { ...obj, [k]: value };
    for (const v of variants(left, right, value, depth + 1))
      yield { ...obj, [k]: v };
  }
}

function rejection(reader, section, value, example, source) {
  const validate = reader.validate[section];
  if (validate(value)) return null;
  const { instancePath, schemaPath, keyword, params } = validate.errors[0];
  return {
    status: "block",
    reason: "schema",
    section,
    instancePath,
    schemaPath,
    keyword,
    params,
    source,
    witness: { ...example, [section]: value },
  };
}

export function compare(writer, reader) {
  const sections = ["headers", "payload"];
  for (const e of writer.examples) {
    for (const section of sections) {
      const hit = rejection(reader, section, e[section], e, "example");
      if (hit) return hit;
    }
  }
  const unknown = sections.filter(
    (k) => !covers(writer.schema[k], reader.schema[k]),
  );
  if (!unknown.length) return { status: "pass", reason: "contained" };
  for (const section of unknown) {
    let attempts = 0;
    for (const e of writer.examples) {
      for (const v of variants(
        writer.schema[section],
        reader.schema[section],
        e[section],
      )) {
        if (++attempts > 512) break;
        if (!writer.validate[section](v)) continue;
        const hit = rejection(reader, section, v, e, "generated");
        if (hit) return hit;
      }
      if (attempts > 512) break;
    }
  }
  return { status: "review", reason: "unproven", sections: unknown };
}

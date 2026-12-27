import fs from "node:fs";
import { fixture } from "../poc-07/fixture.mjs";
import { createRequire } from "node:module";
const { parse } = createRequire(
  new URL("../poc-07/package.json", import.meta.url),
)("yaml");
const read = (name) =>
  fs.readFileSync(new URL("../poc-07/" + name, import.meta.url), "utf8");
fixture(
  parse(read("cases.yaml")),
  read("tsconfig.json"),
  Object.keys(parse(read("architecture.yaml")).layers),
);

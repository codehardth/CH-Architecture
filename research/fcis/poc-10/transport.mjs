import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { createClient } from "@connectrpc/connect";
import {
  createConnectTransport,
  createGrpcWebTransport,
} from "@connectrpc/connect-web";

// Stop at the network boundary. Never start a live request.
async function route(service, method, factory) {
  const original = globalThis.WebSocket;
  let used;
  function stop(channel, url) {
    used = { channel, url };
    throw Error("probe boundary");
  }
  globalThis.WebSocket = class {
    constructor(url) {
      stop("WebSocket", url);
    }
  };
  try {
    const transport = factory({
      baseUrl: "https://orders.invalid",
      fetch: async (url) => stop("fetch", url),
    });
    const client = createClient(service, transport);
    async function* input() {
      yield { id: "7" };
    }
    const streamingIn = ["client_streaming", "bidi_streaming"].includes(
      method.methodKind,
    );
    const streamingOut = ["server_streaming", "bidi_streaming"].includes(
      method.methodKind,
    );
    try {
      const result = client[method.localName](
        streamingIn ? input() : { id: "7" },
      );
      if (streamingOut) await result[Symbol.asyncIterator]().next();
      else await result;
    } catch (error) {
      if (!used) {
        assert.match(
          String(error),
          /does not support streaming request bodies/,
        );
        return "rejected";
      }
      assert.match(String(error), /probe boundary/);
    }
    assert.equal(
      new URL(used.url).pathname,
      "/" + service.typeName + "/" + method.name,
    );
    return used.channel;
  } finally {
    globalThis.WebSocket = original;
  }
}
export async function probe(work) {
  const rows = [];
  for (const [id, rpc] of [
    ["unchanged", "Get"],
    ["unchanged", "Watch"],
    ["add-client", "Upload"],
    ["add-bidi", "Chat"],
  ]) {
    const dir = path.join(work, id + "-client");
    const { Orders } = await import(path.join(dir, "es/orders_pb.js"));
    const method = Orders.methods.find((m) => m.name === rpc);
    const stub = fs.readFileSync(
      path.join(dir, "web/OrdersServiceClientPb.ts"),
      "utf8",
    );
    const generated = stub.includes("'/" + Orders.typeName + "/" + rpc + "'");
    rows.push([
      rpc,
      await route(Orders, method, createConnectTransport),
      await route(Orders, method, createGrpcWebTransport),
      generated ? "generated" : "absent",
    ]);
  }
  assert.deepEqual(rows, [
    ["Get", "fetch", "fetch", "generated"],
    ["Watch", "fetch", "fetch", "generated"],
    ["Upload", "WebSocket", "rejected", "absent"],
    ["Chat", "WebSocket", "rejected", "absent"],
  ]);
  return rows;
}

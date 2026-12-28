import { test } from "node:test";
import assert from "node:assert/strict";
import { once } from "node:events";
import { readFileSync } from "node:fs";
import { createServer } from "node:http";
import WebSocket, { WebSocketServer } from "ws";
import { parse } from "yaml";
import { check, compile } from "./contract.mjs";

const doc = parse(readFileSync("asyncapi.yaml", "utf8"));
const model = await compile(doc);
const order = { id: "ก", total: 12, placedAt: "2026-01-01T00:00:00Z" };
const sse = "event: order.created\ndata: " + JSON.stringify(order) + "\n\n";
test("HTTP feed from a loopback server", { timeout: 5000 }, async (t) => {
  const server = createServer((req, res) => {
    res.writeHead(200, { "content-type": "text/event-stream" });
    res.write(": hello\n\n");
    res.end(sse);
  });
  t.after(() => {
    server.close();
    server.closeAllConnections();
  });
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const response = await fetch(
    "http://127.0.0.1:" + server.address().port + "/events",
  );
  assert.equal(response.headers.get("content-type"), "text/event-stream");
  const chunks = await Array.fromAsync(response.body);
  assert.equal(
    check(model, {
      transport: "sse",
      address: new URL(response.url).pathname,
      action: "send",
      chunks,
    }).status,
    "pass",
  );
});

test(
  "WebSocket capture uses the receiver to determine direction",
  { timeout: 5000 },
  async (t) => {
    const server = new WebSocketServer({
      host: "127.0.0.1",
      port: 0,
      path: "/socket",
    });
    t.after(() => {
      for (const c of server.clients) c.terminate();
      server.close();
    });
    await once(server, "listening");
    const opened = once(server, "connection");
    const client = new WebSocket(
      "ws://127.0.0.1:" + server.address().port + "/socket",
    );
    t.after(() => client.terminate());
    const [[peer, req]] = await Promise.all([opened, once(client, "open")]);
    async function observe(sender, frame) {
      const receiver = sender === client ? peer : client;
      const pending = once(receiver, "message");
      sender.send(JSON.stringify(frame));
      const [message, binary] = await pending;
      return check(model, {
        transport: "ws",
        address: req.url,
        action: receiver === client ? "send" : "receive",
        binary,
        chunks: [message],
      });
    }
    const command = { event: "order.subscribe", data: { id: order.id } };
    assert.equal((await observe(client, command)).status, "pass");
    assert.equal(
      (await observe(peer, { event: "order.changed", data: order })).status,
      "pass",
    );
    assert.equal((await observe(peer, command)).reason, "direction");
  },
);

test("all single split boundaries preserve SSE with CRLF and multibyte text", () => {
  const raw = Buffer.from(sse.replaceAll("\n", "\r\n"));
  for (let i = 0; i <= raw.length; i++)
    assert.equal(
      check(model, {
        transport: "sse",
        address: "/events",
        action: "send",
        chunks: [raw.subarray(0, i), raw.subarray(i)],
      }).status,
      "pass",
    );
});

test("external references fail before resolution", async () => {
  const bad = structuredClone(doc);
  bad.operations.subscribe.channel.$ref = "file:///does-not-exist";
  await assert.rejects(compile(bad), /unsupported-ref/);
});
test("a schema change changes a verdict", async () => {
  const revised = structuredClone(doc);
  revised.channels.feed.messages.created.payload.properties.total.minimum = 13;
  const next = await compile(revised);
  const input = {
    transport: "sse",
    address: "/events",
    action: "send",
    chunks: [Buffer.from(sse)],
  };
  assert.equal(check(model, input).status, "pass");
  assert.equal(check(next, input).reason, "payload");
});

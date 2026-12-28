import { createClient, Transport } from "@connectrpc/connect";
import { Orders } from "./es/orders_pb.js";

export async function read(transport: Transport) {
  const client = createClient(Orders, transport);
  const q = { id: "7", limit: 2 };
  const item = await client.get({ id: q.id, limit: q.limit });
  const titles: string[] = [item.title];
  for await (const next of client.watch(q)) titles.push(next.title);
  return titles;
}

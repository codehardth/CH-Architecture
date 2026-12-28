import { Query } from "./web/orders_pb";
import { OrdersClient } from "./web/OrdersServiceClientPb";

export async function read(client: OrdersClient) {
  const q = new Query();
  q.setId("7");
  q.setLimit(2);
  const item = await client.get(q);
  const titles: string[] = [item.getTitle()];
  client.watch(q).on("data", (next) => titles.push(next.getTitle()));
  return titles;
}

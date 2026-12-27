// A fixed v1 client. Only the provider declarations are regenerated.
import type { paths, operations } from "./provider";

type Create = paths["/orders"]["post"];
type Read = paths["/orders/{id}"]["get"];
export const withoutNote: Create["requestBody"]["content"]["application/json"] =
  { sku: "TEA", amount: 2, currency: "THB" };
export const withNote: typeof withoutNote =
  { sku: "RICE", amount: 5, currency: "USD", note: "gift" };
export const byId: Read["parameters"] = { path: { id: "o-7" } };
export type Created = Create["responses"][201]["content"]["application/json"];
export type Lookup = operations["readOrder"]["responses"][200]["content"]["application/json"];

export function render(order: Created | Lookup): string {
  const status: "accepted" | "pending" = order.status;
  return order.id + " " + order.amount.toFixed(0) + " " + status;
}

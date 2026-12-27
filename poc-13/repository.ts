import type { Pool } from "pg";

export function lookup(db: Pool, id: string) {
  return db.query("select total from orders where id = $1", [id]);
}

-- One schema per service. No cross-service foreign keys or shared transactions.
CREATE TABLE orders (
    id text PRIMARY KEY,
    body jsonb NOT NULL
);
CREATE TABLE outbox (
    message_id text PRIMARY KEY,
    order_id text UNIQUE NOT NULL REFERENCES orders(id),
    headers jsonb NOT NULL,
    body jsonb NOT NULL,
    sent boolean NOT NULL DEFAULT false
);
CREATE TABLE reject_write (accepted boolean NOT NULL CHECK (accepted));

-- inventory
CREATE TABLE inbox (
    message_id text PRIMARY KEY,
    headers jsonb NOT NULL,
    body jsonb NOT NULL
);
CREATE TABLE reservations (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    message_id text NOT NULL,
    order_id text NOT NULL,
    units integer NOT NULL CHECK (units > 0)
);
CREATE TABLE reject_write (accepted boolean NOT NULL CHECK (accepted));

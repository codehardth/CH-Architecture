CREATE TABLE orders (
    id INTEGER PRIMARY KEY,
    amount_usd_cents INTEGER NOT NULL
        CHECK (amount_usd_cents BETWEEN 0 AND 9007199254740991)
) STRICT;

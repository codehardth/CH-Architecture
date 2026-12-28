"""One order through two independent PostgreSQL transactions and a real AMQP queue."""

import json
import os
from contextlib import contextmanager
from pathlib import Path

import pika
import psycopg
import yaml
from jsonschema import Draft7Validator
from psycopg.types.json import Jsonb

ROOT = Path(__file__).resolve().parent
CONTRACTS = ROOT.parent / "poc-mq02" / "contracts"
EVENT_ID = "order-event-001"


def contract(role):
    with (CONTRACTS / f"{role}-v2.yaml").open(encoding="utf-8") as source:
        doc = yaml.safe_load(source)
    channel = doc["channels"]["orders"]
    msg = channel["messages"]["created"]
    action = "send" if role == "producer" else "receive"
    operation = doc["operations"][action + "Created"]
    if (
        operation["action"] != action
        or operation["channel"]["$ref"] != "#/channels/orders"
        or operation["messages"] != [{"$ref": "#/channels/orders/messages/created"}]
        or channel["x-transport"] != "amqp"
    ):
        raise ValueError(f"Unexpected MQ02 binding for {role}")
    return channel["address"], msg


ROUTE, PRODUCER = contract("producer")
CONSUMER_ROUTE, CONSUMER = contract("consumer")
if (ROUTE, PRODUCER["name"]) != (CONSUMER_ROUTE, CONSUMER["name"]):
    raise ValueError("MQ02 sender and receiver disagree")
ORDER = PRODUCER["examples"][0]["payload"]
HEADERS = PRODUCER["examples"][0]["headers"]


def validate(contract, headers, body):
    for name, value in [("headers", headers), ("payload", body)]:
        Draft7Validator.check_schema(contract[name])
        Draft7Validator(contract[name]).validate(value)


def database(schema):
    conn = psycopg.connect(os.environ["MQ03_PG"], autocommit=True, connect_timeout=5)
    conn.execute(psycopg.sql.SQL("SET search_path TO {}").format(psycopg.sql.Identifier(schema)))
    conn.execute("SET statement_timeout = '8s'")
    conn.execute("SET synchronous_commit = on")
    return conn


@contextmanager
def channel():
    params = pika.URLParameters(os.environ["MQ03_AMQP"])
    params.blocked_connection_timeout = 10
    params.socket_timeout = 5
    conn = pika.BlockingConnection(params)
    try:
        yield conn.channel()
    finally:
        if conn.is_open:
            conn.close()


def insert_order(db):
    return db.execute(
        "INSERT INTO orders VALUES (%s, %s) ON CONFLICT DO NOTHING RETURNING id",
        (ORDER["id"], Jsonb(ORDER)),
    ).fetchone()


def produce(db, checkpoint):
    validate(PRODUCER, HEADERS, ORDER)
    with db.transaction():
        if not insert_order(db):
            # The experiment retries the same immutable command only.
            existing = db.execute("SELECT body FROM orders WHERE id=%s", (ORDER["id"],)).fetchone()
            if not existing or existing[0] != ORDER:
                raise ValueError("Order ID reused with different content")
            return
        checkpoint("order-inserted")
        db.execute(
            "INSERT INTO outbox (message_id,order_id,headers,body) VALUES (%s,%s,%s,%s)",
            (EVENT_ID, ORDER["id"], Jsonb(HEADERS), Jsonb(ORDER)),
        )
        checkpoint("outbox-inserted")
    checkpoint("order-committed")


def publish(ch, name, mid, headers, body):
    validate(PRODUCER, headers, body)
    ch.confirm_delivery()
    ch.basic_publish(
        exchange=name,
        routing_key=ROUTE,
        mandatory=True,
        properties=pika.BasicProperties(
            message_id=mid,
            type=PRODUCER["name"],
            content_type="application/json",
            headers=headers,
            delivery_mode=2,
        ),
        body=json.dumps(body, ensure_ascii=False, sort_keys=True).encode(),
    )


def relay(db, ch, name, checkpoint):
    # One row per transaction. An error leaves the row eligible for retry.
    with db.transaction():
        row = db.execute("""SELECT message_id,headers,body FROM outbox
                            WHERE NOT sent ORDER BY message_id LIMIT 1 FOR UPDATE""").fetchone()
        if row is None:
            return
        checkpoint("relay-locked")
        publish(ch, name, *row)
        checkpoint("broker-confirmed")
        db.execute("UPDATE outbox SET sent=true WHERE message_id=%s", (row[0],))
        checkpoint("outbox-marked")
    checkpoint("relay-committed")


def delivery(ch, name):
    method, props, raw = ch.basic_get(queue=name, auto_ack=False)
    if method is None:
        return None
    if (
        method.exchange,
        method.routing_key,
        props.type,
        props.content_type,
        props.delivery_mode,
    ) != (name, CONSUMER_ROUTE, CONSUMER["name"], "application/json", 2) or not props.message_id:
        raise ValueError("Unexpected envelope")
    body = json.loads(raw.decode("utf8"))
    validate(CONSUMER, props.headers, body)
    return method, props.message_id, props.headers, body


def receipt(db, mid, headers, body):
    inserted = db.execute(
        """INSERT INTO inbox VALUES (%s,%s,%s)
                            ON CONFLICT (message_id) DO NOTHING RETURNING message_id""",
        (mid, Jsonb(headers), Jsonb(body)),
    ).fetchone()
    if inserted:
        return True
    if db.execute("SELECT headers,body FROM inbox WHERE message_id=%s", (mid,)).fetchone() != (
        headers,
        body,
    ):
        raise ValueError("Message ID reused with different content")
    return False


def reserve(db, mid, body):
    # Deliberately repeatable so that a missing receipt can cause a visible duplicate.
    db.execute(
        "INSERT INTO reservations (message_id,order_id,units) VALUES (%s,%s,1)", (mid, body["id"])
    )


def acknowledge(ch, name, method):
    ch.basic_ack(delivery_tag=method.delivery_tag)
    # A synchronous request on the same channel fences the preceding one-way ACK.
    ch.queue_declare(queue=name, passive=True)


def consume(db, ch, name, checkpoint):
    item = delivery(ch, name)
    if not item:
        return None
    method, mid, headers, body = item
    checkpoint("message-received")
    with db.transaction():
        fresh = receipt(db, mid, headers, body)
        if fresh:
            checkpoint("inbox-inserted")
            reserve(db, mid, body)
            checkpoint("reservation-inserted")
    checkpoint("inventory-committed")
    acknowledge(ch, name, method)
    checkpoint("acknowledged")
    return {"messageId": mid, "redelivered": method.redelivered, "applied": fresh}

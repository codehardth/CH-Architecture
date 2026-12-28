"""Disposable child. Only named fault points can terminate this process deliberately."""

import os
import signal
import sys
from contextlib import nullcontext

import pika
import psycopg

import pipeline as app


def crash(point):
    print(point, flush=True)
    os.kill(os.getpid(), signal.SIGKILL)


def unsafe_control(db, ch, name, fault):
    # Negative controls are isolated from the reference transaction boundaries.
    if fault == "order-only":
        app.insert_order(db)
    elif fault == "publish-before-commit":
        with db.transaction():
            app.insert_order(db)
            app.publish(ch, name, app.EVENT_ID, app.HEADERS, app.ORDER)
            crash(fault)
    elif fault == "mark-before-publish":
        db.execute("UPDATE outbox SET sent=true")
    else:
        method, mid, headers, body = app.delivery(ch, name)
        if fault == "ack-before-commit":
            with db.transaction():
                app.receipt(db, mid, headers, body)
                app.reserve(db, mid, body)
                app.acknowledge(ch, name, method)
                crash(fault)
        elif fault == "receipt-only":
            app.receipt(db, mid, headers, body)
        elif fault == "effect-only":
            app.reserve(db, mid, body)
        else:
            raise ValueError(fault)
    crash(fault)


def main(name, stage, fault):
    schema = name + ("_inventory" if stage == "consumer" else "_orders")
    # A normal producer needs only PostgreSQL. The broken early-publish
    # control is the sole producer path allowed to open a broker connection.
    broker = (
        app.channel() if stage != "producer" or fault == "publish-before-commit" else nullcontext()
    )
    with app.database(schema) as db, broker as ch:

        def checkpoint(label):
            if fault == label:
                crash(label)
            if (fault, label) in {
                ("reject-order", "outbox-inserted"),
                ("reject-reservation", "reservation-inserted"),
            }:
                # PostgreSQL aborts this transaction on the violated CHECK constraint.
                db.execute("INSERT INTO reject_write VALUES (false)")

        try:
            if fault in {
                "order-only",
                "publish-before-commit",
                "mark-before-publish",
                "ack-before-commit",
                "receipt-only",
                "effect-only",
            }:
                unsafe_control(db, ch, name, fault)
            elif stage == "producer":
                app.produce(db, checkpoint)
            elif stage == "relay":
                app.relay(db, ch, name, checkpoint)
            elif stage == "consumer":
                app.consume(db, ch, name, checkpoint)
            else:
                raise ValueError(stage)
        except psycopg.errors.CheckViolation as error:
            if error.diag.table_name != "reject_write":
                raise
            print("constraint-rejected")
            return
        except pika.exceptions.UnroutableError:
            print("unroutable")
            return
    print("completed")


if __name__ == "__main__":
    main(*sys.argv[1:])

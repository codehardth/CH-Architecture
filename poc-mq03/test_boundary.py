"""Live regression checks beyond the one-crash matrix."""

import unittest
from uuid import uuid4

import pipeline as app
from run import CONFIRMED, DONE, QUEUED, Case, noop, observe, sandbox, settled_ready, worker


class BoundaryTests(unittest.TestCase):
    def test_consumer_commits_before_relay_retries(self):
        name = "mq03_" + uuid4().hex
        with sandbox(name) as (orders, inventory, ch):
            app.produce(orders, noop)
            worker(name, Case("relay", "broker-confirmed", CONFIRMED))
            self.assertEqual(observe(orders, inventory, name, 1), CONFIRMED)
            self.assertTrue(app.consume(inventory, ch, name, noop)["applied"])
            self.assertEqual(orders.execute("SELECT sent FROM outbox").fetchone(), (False,))
            app.relay(orders, ch, name, noop)
            self.assertFalse(app.consume(inventory, ch, name, noop)["applied"])
            self.assertEqual(observe(orders, inventory, name, 0), DONE)

    def test_reused_id_with_different_payload_is_not_acknowledged(self):
        name = "mq03_" + uuid4().hex
        with sandbox(name) as (orders, inventory, ch):
            app.produce(orders, noop)
            app.relay(orders, ch, name, noop)
            app.consume(inventory, ch, name, noop)
            changed = dict(app.ORDER, total=app.ORDER["total"] + 1)
            with app.channel() as other:
                app.publish(other, name, app.EVENT_ID, app.HEADERS, changed)
                with self.assertRaisesRegex(ValueError, "Message ID reused"):
                    app.consume(inventory, other, name, noop)
            # Closing the channel must return the conflicting message to the queue.
            state = observe(orders, inventory, name, 1)
            self.assertEqual((state.ready, state.inbox, state.reservations), (1, 1, 1))

    def test_rollback_of_second_receipt_does_not_erase_first(self):
        name = "mq03_" + uuid4().hex
        with sandbox(name) as (orders, inventory, ch):
            app.produce(orders, noop)
            app.relay(orders, ch, name, noop)
            app.consume(inventory, ch, name, noop)
            with self.assertRaisesRegex(RuntimeError, "abort"), inventory.transaction():
                body = dict(app.ORDER, id="second")
                app.receipt(inventory, "other", app.HEADERS, body)
                app.reserve(inventory, "other", body)
                raise RuntimeError("abort")
            self.assertEqual(observe(orders, inventory, name, 0), DONE)

    def test_unacked_delivery_cannot_pass_as_an_empty_queue(self):
        name = "mq03_" + uuid4().hex
        with sandbox(name) as (orders, inventory, ch):
            app.produce(orders, noop)
            app.relay(orders, ch, name, noop)
            with app.channel() as consumer:
                self.assertIsNotNone(app.delivery(consumer, name))
                self.assertEqual(ch.queue_declare(queue=name, passive=True).method.message_count, 0)
                with self.assertRaisesRegex(RuntimeError, "observed ready=0, unacknowledged=1"):
                    settled_ready(name, 0, timeout=0)
            self.assertEqual(observe(orders, inventory, name, 1), QUEUED)
            self.assertTrue(app.consume(inventory, ch, name, noop)["redelivered"])
            self.assertEqual(observe(orders, inventory, name, 0), DONE)

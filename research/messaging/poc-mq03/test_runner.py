"""Regression tests that need neither a broker nor a database."""

import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import yaml

import run


class ObservationTests(unittest.TestCase):
    def test_delayed_requeue_is_not_an_ack(self):
        with (
            patch("run.queue_counts", side_effect=[(0, 1), (1, 0)]),
            patch("run.time.sleep"),
            patch("run.time.monotonic", side_effect=[0, 1, 6]),
            self.assertRaisesRegex(RuntimeError, "observed ready=1, unacknowledged=0"),
        ):
            run.settled_ready("orders", 0)

    def test_requeue_can_finish_before_deadline(self):
        with (
            patch("run.queue_counts", side_effect=[(0, 1), (1, 0)]),
            patch("run.time.sleep"),
        ):
            self.assertEqual(run.settled_ready("orders", 1), 1)

    def test_missing_queue_is_not_an_empty_queue(self):
        with (
            patch.dict(os.environ, MQ03_AMQP="amqp://localhost/%2F"),
            patch("run.subprocess.run") as command,
        ):
            command.return_value.stdout = "[]"
            with self.assertRaisesRegex(RuntimeError, "missing from broker snapshot"):
                run.settled_ready("orders", 0)


class ContractExitTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.work = root / "poc-mq03"
        self.work.mkdir()
        self.contracts = root / "poc-mq02" / "contracts"
        self.contracts.mkdir(parents=True)
        for filename in ("run.py", "pipeline.py"):
            shutil.copy(run.app.ROOT / filename, self.work)
        for role in ("producer", "consumer"):
            shutil.copy(run.app.CONTRACTS / f"{role}-v2.yaml", self.contracts)

    def check_failure(self, reason):
        env = os.environ.copy()
        for key in ("MQ03_PG", "MQ03_AMQP", "MQ03_RABBIT_CONTAINER"):
            env.pop(key, None)
        result = subprocess.run(
            [sys.executable, "run.py", "--check"],
            check=False,
            cwd=self.work,
            env=env,
            text=True,
            capture_output=True,
            timeout=15,
        )
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("CHECK FAILED", result.stderr)
        self.assertIn(reason, result.stderr)
        self.assertNotIn("Traceback", result.stderr)
        self.assertEqual(result.stdout, "")

    def test_route_mismatch_in_either_document(self):
        for role in ("producer", "consumer"):
            with self.subTest(role=role):
                path = self.contracts / f"{role}-v2.yaml"
                original = path.read_text()
                doc = yaml.safe_load(original)
                doc["channels"]["orders"]["address"] += ".changed"
                path.write_text(yaml.safe_dump(doc))
                self.check_failure("MQ02 sender and receiver disagree")
                path.write_text(original)

    def test_malformed_yaml(self):
        (self.contracts / "consumer-v2.yaml").write_text("channels: [")
        self.check_failure("consumer-v2.yaml")

    def test_missing_orders_channel(self):
        (self.contracts / "producer-v2.yaml").write_text("channels: {}")
        self.check_failure("orders")

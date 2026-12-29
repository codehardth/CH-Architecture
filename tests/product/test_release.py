"""Check the release boundary against the actual packaged pair."""
import json
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "eng"))
import release
import discovery
import adoption
import agent
import mutation


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        work = TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.feed = Path(work.name) / "feed"
        shutil.copytree(FEED, self.feed)
        self.commit = json.loads((self.feed / "manifest.json").read_text())["commit"]

    def test_installed_agent(self):
        agent.exercise(self.feed.parent, self.feed)

    def test_agent_retries(self):
        agent.retries(self.feed.parent)

    def test_installed_adoption(self):
        adoption.exercise(self.feed.parent, self.feed)

    def test_installed_discovery(self):
        discovery.exercise(self.feed.parent, self.feed)

    def test_installed_mutation(self):
        mutation.exercise(self.feed.parent, self.feed)

    def test_version_contract(self):
        prefix = release.PREFIX
        self.assertEqual(release.version("v" + prefix, None), prefix)
        self.assertEqual(release.version("v" + prefix + "-preview.1", None), prefix + "-preview.1")
        self.assertNotEqual(release.version(None, "1.1"), release.version(None, "1.2"))
        for tag in ("main", "v999.0.0", "v" + prefix + "-preview.01", "v" + prefix + "/extra"):
            with self.assertRaises(ValueError):
                release.version(tag, None)

    def test_wrong_commit(self):
        with self.assertRaisesRegex(ValueError, "commit"):
            release.verify(self.feed, "different")

    def test_missing_analyzer(self):
        next(self.feed.glob("CH.Architecture.Purity.*.nupkg")).unlink()
        with self.assertRaisesRegex(ValueError, "missing"):
            release.verify(self.feed, self.commit)

    def test_extra_package(self):
        (self.feed / "stale.nupkg").touch()
        with self.assertRaisesRegex(ValueError, "Unexpected"):
            release.verify(self.feed, self.commit)

    def test_changed_bytes(self):
        with next(self.feed.glob("*.nupkg")).open("ab") as file:
            file.write(b"changed")
        with self.assertRaisesRegex(ValueError, "checksum"):
            release.verify(self.feed, self.commit)


if __name__ == "__main__":
    FEED = Path(sys.argv.pop(1))
    unittest.main()

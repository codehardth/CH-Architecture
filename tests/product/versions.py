"""Compare two package pairs on the public controls and write an accuracy manifest for ch-arch dashboard."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

import mutation

CONTROLS = Path(__file__).resolve().parents[2] / "research/fcis/poc-14h/check.py"


def controls(feed, folder):
    output = folder / "controls.json"
    subprocess.run([sys.executable, CONTROLS, "--feed", feed, "--observe", output], check=True, timeout=600)
    names = dict(reviewed=None, clean="clean", requiredBlocks="mustBlock", exact="exact",
                 falsePositives="falseAlerts", missedViolations="missedBlocks")
    for policy, data in json.loads(output.read_bytes()).items():
        yield policy.capitalize(), {k: data["counts"].get(v, 0) if v else len(data["cases"]) for k, v in names.items()}


def measure(feed):
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        # Two builds can carry the same version number. Never let one reuse the other's cached package.
        os.environ["NUGET_PACKAGES"] = str(folder / "packages")
        writes = mutation.install(folder, feed)
        found = {("Synthetic controls", policy): counts for policy, counts in controls(feed, folder)}
        for policy, entities in (("Strict", []), ("Pragmatic", ["Shop.Order"])):
            found[mutation.FIXTURE, policy] = mutation.labels(writes(entities), policy == "Pragmatic")
        return found


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--before", nargs=2, metavar=("NAME", "FEED"), required=True)
    parser.add_argument("--after", nargs=2, metavar=("NAME", "FEED"), required=True)
    parser.add_argument("--revision", required=True, help="Name the revision that holds the fixtures and labels")
    parser.add_argument("--pilot", nargs=2, metavar=("DECISION", "REASON"))
    args = parser.parse_args()
    runs = [(name, measure(Path(feed).resolve())) for name, feed in (args.before, args.after)]
    manifest = dict(schema="ch.architecture.accuracy/1", accuracy=[
        dict(fixture=fixture, revision=args.revision, policy=policy,
             runs=[dict(analyzer=name, labels=found[fixture, policy]) for name, found in runs])
        for fixture, policy in runs[0][1]])
    if args.pilot:
        manifest["pilot"] = dict(zip(("decision", "reason"), args.pilot))
    print(json.dumps(manifest, indent=2))

"""Black-box contracts. No application names or evidence values may appear in CLI output."""
import json
from pathlib import Path
import subprocess

key = dict(kind="ClientRole", space="lab", owner="orders", name="private-canary")
need = dict(at="/api/0", key=key, prior="Pass", reason="Rule")
offer = dict(at="/realm/1", key=key, prior="Pass", reason="Role")
base = dict(snapshot="pair", catalog="pair", complete=True, needs=[need], offers=[offer])
count = 0


def check(code, *, unused=None, ambiguous=None, **delta):
    global count
    p = subprocess.run(["dotnet", "bin/Release/net10.0/Disc07.dll", "--match"],
                       input=json.dumps(base | delta), text=True, capture_output=True, timeout=15)
    assert p.returncode == code and not p.stderr and "private-canary" not in p.stdout, (count, p.returncode)
    data = json.loads(p.stdout)
    assert data["level"] == ["Pass", "Block", "CheckFailed", "Review"][code]
    if unused is not None:
        assert data["unused"] == unused
    if ambiguous is not None:
        assert data["ambiguous"] == ambiguous
    count += 1


check(0, unused=0)
check(0, needs=[need, need | {"at": "/api/1"}])
check(3, offers=[offer, offer | {"at": "/realm/2"}], ambiguous=1)
check(2, offers=[offer, offer])
check(2, needs=[need, need])
check(1, offers=[])
check(3, offers=[], complete=False)
check(3, needs=[], unused=1)
check(3, needs=[need | {"key": None}], unused=1)
check(3, offers=[offer, offer | {"at": "/two", "key": key | {"owner": "billing"}}], unused=1)
check(2, snapshot="different")
check(2, snapshot="")
check(2, offers=[None])
check(2, invalid=True)
check(1, needs=[need | {"prior": "Block"}], complete=False)
check(2, offers=[offer | {"prior": "CheckFailed"}])
check(3, offers=[offer | {"prior": "Review"}])
for change in [dict(space="other"), dict(owner="billing"), dict(name="PRIVATE-canary"),
               dict(kind="RealmRole", owner=""), dict(kind="Queue")]:
    check(1, offers=[offer | {"key": key | change}], unused=1)
check(2, offers=[offer | {"key": key | {"owner": ""}}])
blank = key | {"space": ""}
check(2, needs=[need | {"key": blank}], offers=[offer | {"key": blank}])
for field, value in [("space", " lab"), ("owner", ""), ("name", "")]:
    check(2, needs=[need | {"key": key | {field: value}}], offers=[])
check(2, needs=[], offers=[offer | {"key": key | {"kind": "RealmRole"}}])
for field in ["at", "reason"]:
    check(2, needs=[need | {field: ""}])
    check(2, offers=[offer | {field: "line\nbreak"}])
check(2, needs=[need | {"prior": "CheckFailed"}])
check(3, needs=[need | {"prior": "Review"}])
check(3, complete=False, unused=0)
other = offer | {"at": "/realm/2", "key": key | {"owner": "billing"}, "prior": "Block"}
check(1, offers=[offer, other], unused=1)
print(f"Verified {count} process checks")

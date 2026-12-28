"""Exercise the stdin interfaces with synthetic input. Never log the subprocess streams."""
import copy
import json
from pathlib import Path
import subprocess
import tempfile

fixture = json.loads(Path("fixtures/realm.json").read_text())
canary = "fixture-sensitive-value"
dll = str(Path("bin/Release/net10.0/Disc03.dll").resolve())
checks = []


def check(label, value, expected, mode="--inspect"):
    raw = value if isinstance(value, str) else json.dumps(value)
    with tempfile.TemporaryDirectory() as temp:
        run = subprocess.run(
            ["dotnet", dll, mode],
            input=raw, text=True, capture_output=True, timeout=30,
            cwd=temp if mode == "--inspect" else ".",
        )
        if any(Path(temp).iterdir()):
            raise AssertionError("Unexpected files")
    if run.returncode != expected or run.stderr or canary in run.stdout:
        raise AssertionError(label)
    summary = json.loads(run.stdout)
    if mode == "--inspect" or expected != 0:
        if summary["quality"] != {0: "Complete", 2: "CheckFailed", 3: "Review"}[expected]:
            raise AssertionError(label)
    checks.append(label)
    return summary


clean = check("baseline", fixture, 0)
noisy = copy.deepcopy(fixture)
noisy["users"] = [{"username": canary, "credentials": [{"value": canary}]}]
noisy["clients"][0]["secret"] = canary
noisy["clients"][0]["attributes"] = {"private.key": canary}
noisy["smtpServer"] = {"password": canary}
noisy["identityProviders"] = [{"config": {"clientSecret": canary}}]
if check("sensitive extras", noisy, 0) != clean:
    raise AssertionError("Unrelated fields changed the inventory")
unread = copy.deepcopy(noisy)
unread["clientScopes"][0]["protocolMappers"][0]["config"][canary] = canary
if check("unknown mapper setting", unread, 3)["issues"] != [{"code": "UnknownMapperSetting", "count": 1}]:
    raise AssertionError("Unknown mapper setting was not counted")
noisy["realm"] = canary
check("no identifier disclosure", noisy, 0)
noisy["clients"][0]["optionalClientScopes"] = [canary]
check("unresolved reference", noisy, 3)
noisy["clients"][0]["enabled"] = canary
check("invalid boolean", noisy, 2)
check("partial inventory", {"realm": canary, "enabled": True}, 3)
check("malformed", '{"realm":"' + canary, 2)
check("duplicate field", '{"realm":"x","realm":"' + canary + '"}', 2)
check("null item", {"realm": canary, "clients": [None]}, 2)
check("empty client", {"realm": canary, "clients": [{}]}, 2)
check("nested duplicate", '{"realm":"x","config":{"x":1,"x":"' + canary + '"}}', 2)
ambiguous = copy.deepcopy(fixture)
ambiguous["scopeMappings"][0]["client"] = canary
check("ambiguous mapping", ambiguous, 2)
invalid = copy.deepcopy(fixture)
invalid["roles"]["realm"][2]["composite"] = False
check("composite contradiction", invalid, 2)
drift = copy.deepcopy(fixture)
drift["clients"][0]["fullScopeAllowed"] = True
check("full scope drift", drift, 2, "--verify-export")
drift = copy.deepcopy(fixture)
drift["clientScopes"][0]["protocolMappers"][0]["config"]["claim.name"] = canary
check("changed claim name", drift, 2, "--verify-export")
drift = copy.deepcopy(fixture)
drift["clientScopeMappings"]["ch-orders"][0]["roles"][0] = "editor"
check("changed role with unchanged count", drift, 2, "--verify-export")
drift = copy.deepcopy(fixture)
drift["clientScopes"][0]["protocolMappers"][0]["config"]["usermodel.clientRoleMapping.rolePrefix"] = canary
check("role prefix drift", drift, 2, "--verify-export")
drift = copy.deepcopy(fixture)
drift["defaultRole"]["name"] = "supervisor"
check("default role drift", drift, 2, "--verify-export")
outside = copy.deepcopy(fixture)
outside["roles"]["realm"].append({"name": "outside"})
check("unrelated realm role", outside, 0, "--verify-export")
outside["roles"]["realm"][-1].update({"composite": True, "composites": {"realm": ["staff"]}})
check("outside role that includes an application role", outside, 2, "--verify-export")
broken = copy.deepcopy(fixture)
broken["roles"]["realm"] += [{"name": "outside"}, {"name": "outside"}]
check("conflict outside the application", broken, 2, "--verify-export")
print(f"Verified {len(checks)} stdin checks.")

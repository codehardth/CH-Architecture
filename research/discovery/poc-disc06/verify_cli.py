"""Exercise the executable from a directory with no project or implicit policy."""
import copy
import itertools
import json
import os
from pathlib import Path
import subprocess
import tempfile

binary = Path("bin/Release/net10.0/Disc06.dll").resolve()
http = json.loads(Path("../../iam/poc-iam02/results/evidence.json").read_text())["runs"]
mq = json.loads(Path("../poc-disc05/results/evidence.json").read_text())
evidence = json.loads(Path("results/evidence.json").read_text())
last = "2027-03-31"
after = "2027-04-01"
secret = "private-canary"
count = 0


def route(index, run=2, **kwargs):
    e = copy.deepcopy(http[run]["rows"][index]["route"])
    e.update(kwargs)
    e["endpoint"] = e["method"] + " " + e["path"]
    return e


def web(*routes):
    return {"endpoints": list(routes), "issues": []}


def rule(name, **changes):
    return {"id": name, "method": "GET", "require": "{resource}.read"} | changes


def config(*rules, approvals=(), kind="http"):
    return {"version": 1, "kind": kind, "conventions": rules, "exceptions": approvals}


def policy(*rules, approvals=()):
    return config(*rules, approvals=approvals, kind="messaging")


def check(name, document, code, rules=None, *, day=last, service="shop", bus=False, target=None,
          audit=None, env=None):
    global count
    command = ["dotnet", str(binary)] + (["--mq"] if bus else ["--http", service])
    data = document if isinstance(document, str) else json.dumps(document)
    with tempfile.TemporaryDirectory() as root:
        # Deliberately malformed files must have no effect without --policy.
        for file in ["architecture.yaml", "conventions.yaml", "http.yaml", "messaging.yaml"]:
            (Path(root) / file).write_text("bad: [")
        if rules is not None:
            (Path(root) / "explicit.yaml").write_text(rules if isinstance(rules, str) else json.dumps(rules))
            command += ["--policy", "explicit.yaml"]
        if day is not None:
            command += ["--as-of", day]
        p = subprocess.run(command, input=data, text=True, capture_output=True, timeout=15,
                           cwd=root, env=os.environ | (env or {}))
    assert p.returncode == code, (name, p.returncode, p.stdout[:500], p.stderr[:100])
    assert not p.stderr and secret not in p.stdout and "Shop.StockHandler" not in p.stdout, name
    output = json.loads(p.stdout)
    assert output["level"] == ["Pass", "Block", "CheckFailed", "Review"][code], name
    if target:
        assert output["decisions"][0]["result"]["code"] == target, (name, output)
    if audit:
        assert output["exceptions"][0]["status"] == audit, (name, output)
    count += 1
    return output


order = web(route(3))
status = web(route(4))
alias = rule("orders", prefix="/api/orders", require="order.read")
broad = rule("reads")
service_rule = rule("shop", service="shop")
specific = alias | {"service": "shop", "id": "joint"}
waiver = dict(id="public", rule="orders", service="shop", method="GET", path="/api/orders/status",
              allow="anonymous", owner=secret, reason=secret, expires=last)
accepted = config(alias, approvals=[waiver])

check("zero configuration", order, 0, day=None, target="RestrictionObserved")
check("anonymous by default", status, 3, target="AllowAnonymous")
check("no singularization", order, 1, config(broad), target="PermissionNotRequired")
check("default-only waiver", status, 0, config(approvals=[waiver | {"rule": "default-http"}]), audit="Applied")
check("before expiry", status, 0, accepted, day="2027-03-30", audit="Applied")
check("inclusive UTC date", status, 0, accepted, env={"TZ": "Asia/Bangkok"}, audit="Applied")
check("next day", status, 1, accepted, day=after, target="AllowAnonymous", audit="Expired")
check("orphan expiry", order, 1, accepted, day=after, audit="Expired")
check("unused waiver", order, 3, accepted, audit="Unused")
check("wrong service", status, 1, accepted, service="other", audit="Unused")
check("wrong method", web(route(4, method="POST")), 3, accepted, audit="Unused")
check("path suffix", web(route(4, path="/api/orders/status/more")), 1, accepted, audit="Unused")
check("wrong case", web(route(4, path="/api/orders/Status")), 1, accepted, audit="Unused")
check("segment boundary", web(route(3, path="/api/orders2")), 1, config(broad, alias), target="PermissionNotRequired")
check("dynamic resource", web(route(3, path="/api/{id}")), 3, config(broad), target="UnresolvedResource")
check("missing policy", web(route(0, 0)), 1, config(broad), target="NoPolicy")
check("broad alternatives", web(route(8, 1)), 1, config(rule("post", method="POST", require="order.write")),
      target="PermissionIsOptional")
either = next(r["anyOf"] for r in route(8, 1)["allOf"] if len(r["anyOf"]) > 1)
for value in either:
    check("one of several alternatives", web(route(8, 1)), 1, config(rule("post", method="POST", require=value)),
          target="PermissionIsOptional")
check("role is not a permission", web(route(7)), 1, config(rule("post", method="POST", require="invoices.write")),
      target="PermissionNotRequired")
check("unknown requirement", web(route(5)), 3, config(broad), target="UnmodelledRequirement")
check("stale anonymous approval", web(route(3, path=waiver["path"])), 3, accepted, audit="Mismatch")
check("missing permission still blocks", web(route(6, path=waiver["path"])), 1, accepted,
      target="PermissionNotRequired", audit="Mismatch")
check("identity finding survives", web(route(4, authentication="Block")), 1, accepted,
      target="AuthenticationFinding", audit="Mismatch")
check("failed check survives", web(route(4, authentication="CheckFailed")), 2, accepted, audit="Mismatch")
check("unresolved route", web(route(4, source="Unresolved")), 3, accepted, audit="Mismatch")
check("unresolved route cannot prove a missing permission", web(route(6, path="/api/orders", source="Unresolved")), 3,
      config(alias), target="UnresolvedEvidence")
check("additional issue", web(route(4, issues=["AllowAnonymous", "AmbiguousEndpoint"])), 3, accepted, audit="Mismatch")
check("claims transformation keeps the anonymous finding", web(route(4, issues=["AllowAnonymous", "ClaimsTransformation"])), 1,
      config(alias), target="AllowAnonymous")
check("claims transformation keeps the approval", web(route(4, issues=["AllowAnonymous", "ClaimsTransformation"])), 0,
      accepted, audit="Applied")
check("anonymous flag without its finding", web(route(4, issues=[])), 3, accepted, target="UnresolvedEvidence", audit="Mismatch")
health = web(route(4, method="*", path="/health"))
check("any method by default", health, 3, target="AllowAnonymous")
check("any method approved exactly", health, 0, config(approvals=[waiver | {"rule": "default-http", "method": "*",
      "path": "/health"}]), audit="Applied")
check("any method approval is not a wildcard", status, 3, config(approvals=[waiver | {"rule": "default-http", "method": "*"}]),
      target="AllowAnonymous", audit="Unused")
check("any method under a rule", web(route(3), route(3, method="*")), 3, config(alias))
check("any method alone under a rule", web(route(3, method="*")), 3, config(alias), target="UnboundedMethod")
check("any method approval under a rule", web(route(4, method="*")), 3,
      config(alias, approvals=[waiver | {"rule": "default-http", "method": "*"}]), audit="Mismatch")
check("any method outside rules", web(route(3), route(3, method="*", path="/internal")), 0, config(alias))
cased = web(route(3, path="/api/Orders/{id}"), route(3))
check("path case under a rule", cased, 3, config(alias), target="PathCaseDiffers")
check("path case in the rule", order, 3, config(alias | {"prefix": "/api/Orders"}), target="PathCaseDiffers")
check("path case without a rule", cased, 0)
check("path case under a narrower rule", cased, 3, config(rule("broad", require="order.read"), alias), target="PathCaseDiffers")
check("path case approval under a rule", web(route(4, path="/api/Orders/status")), 3,
      config(alias, approvals=[waiver | {"rule": "default-http", "path": "/api/Orders/status"}]), audit="Mismatch")
check("resource keeps its case", web(route(3, path="/api/Orders")), 1, config(broad), target="PermissionNotRequired")
check("resource ignores the prefix", web(route(3, path="/api/v1/orders")), 1,
      config(rule("v1", prefix="/api/v1", require="{resource}.read")), target="PermissionNotRequired")
check("rule keeps an identity question", web(route(3, issues=["ClaimsTransformation"])), 3, config(alias),
      target="AuthenticationReview")
unused = check("unused rule", order, 3, config(alias, rule("post", method="POST")), target="PermissionRequired")
assert unused["issues"] == [{"level": "Review", "code": "Unused:post"}], unused
for path in ["/", "/api/files/{name?}", "/docs/{**slug}", "/api/x/{id:range(1,5)}", "/files/{name}.{ext}"]:
    check("literal template " + path, web(route(4, path=path)), 0,
          config(approvals=[waiver | {"rule": "default-http", "path": path}]), audit="Applied")
check("snapshot gap", status | {"issues": [secret]}, 3, accepted, audit="Applied")
check("empty inventory", web(), 3)
check("duplicate endpoint", web(route(3), route(3)), 2)
check("secret service", order, 0, service=secret)
check("secret path", web(route(3, path="/api/" + secret)), 0)

for candidates, level, code in [
        ([broad, alias], 0, "PermissionRequired"),
        ([broad, alias, service_rule], 3, "AmbiguousConvention"),
        ([alias, service_rule, specific], 0, "PermissionRequired"),
        ([alias, service_rule | {"require": "order.read"}], 0, "PermissionRequired"),
        ([alias, alias | {"id": "clash", "require": "other.read"}], 3, "AmbiguousConvention")]:
    first = None
    for permutation in itertools.permutations(candidates):
        result = check("rule permutation", order, level, config(*permutation), target=code)
        if first is not None:
            assert first == result
        first = result
check("waiver cannot break tie", status, 3, config(alias, service_rule, approvals=[waiver]),
      target="AmbiguousConvention", audit="Mismatch")
check("waiver names one of two winners", status, 1, config(alias, alias | {"id": "same"}, approvals=[waiver]),
      target="AllowAnonymous", audit="Mismatch")
check("joint rule supersedes approval", status, 1, config(alias, specific, approvals=[waiver]), audit="Mismatch")

for key in ["owner", "reason", "expires", "path", "service", "rule", "method", "id", "allow"]:
    check("missing " + key, status, 2, config(alias, approvals=[{k: v for k, v in waiver.items() if k != key}]))
for key, value in [("owner", " "), ("reason", "line\nbreak"), ("expires", "2027-02-29"),
                   ("expires", "2027-3-31"), ("path", "/api/*"), ("method", "get"), ("rule", "missing"),
                   ("path", "/api/../status"), ("path", "/api/{id"), ("path", "/api/a b"), ("method", "GET,POST"),
                   ("owner", "*"), ("owner", "a b"), ("allow", "ignore"), ("id", "orders"), ("mystery", secret)]:
    check("invalid " + key, status, 2, config(alias, approvals=[waiver | {key: value}]))
check("duplicate waiver scope", status, 2, config(alias, approvals=[waiver, waiver | {"id": "another"}]))
check("reserved rule id", order, 2, config(alias | {"id": "default-http"}))
check("duplicate rule id", order, 2, config(alias, alias))
for invalid in ["", "version: 1\nkind: http", "x: [", "kind: http\nkind: http", "version: &v 1\nkind: http",
                json.dumps(accepted) + "\n---\n{}", config(alias | {"prefix": "/api/*"}), config(alias | {"extra": 4}),
                config(alias | {"require": "*"}), accepted | {"kind": "messaging"}, accepted | {"version": 2}]:
    check("bad policy", status, 2, invalid)
for invalid in ["{", "null", '{"endpoints":[],' + json.dumps(order)[1:], web(None), web(route(3, source=1)),
                web(route(3, allOf=[None])), web(route(3, authentication="configured")), order | {"extra": secret}]:
    check("bad observation", invalid, 2)
check("invalid clock", order, 2, day="2027-02-29")

stock = dict(id="stock", service="inventory", require="durable-inbox")
migration = dict(id="migration", rule="stock", service="inventory", engine="Wolverine", queue="stock",
                 contract="Shop.OrderPlaced", handler="Shop.StockHandler", owner=secret, reason=secret,
                 expires=last, allow="inline")
rules = policy(stock, approvals=[migration])
check("default delivery", mq[0], 0, bus=True, day=None)
check("no processing guarantee", mq[10], 3, bus=True, target="UnknownProcessing")
check("durable requirement", mq[0], 1, policy(stock), bus=True, target="ProcessingMismatch")
check("exact worker", mq[0], 0, rules, bus=True, audit="Applied")
check("expired worker", mq[0], 1, rules, bus=True, day=after, audit="Expired")
check("moved queue", mq[2], 1, rules, bus=True, audit="Unused")
check("new handler", mq[4], 1, rules, bus=True, audit="Unused")
check("wrong mode", mq[7], 1, rules, bus=True, audit="Mismatch")
check("verified inbox", mq[8], 0, policy(stock), bus=True, target="ProcessingConfirmed")
check("obsolete approval", mq[8], 3, rules, bus=True, audit="Mismatch")
check("storage alone", mq[9], 1, policy(stock), bus=True, target="ProcessingMismatch")
check("unknown row", mq[8] | {"inboxRow": None}, 3, policy(stock), bus=True, target="UnverifiedInbox")
check("missing row", mq[8] | {"inboxRow": False}, 1, rules, bus=True, target="DeliveryFinding")
check("missing receipt", mq[0] | {"receipts": []}, 1, rules, bus=True, target="DeliveryFinding", audit="Mismatch")
check("duplicate receipt", mq[0] | {"receipts": mq[0]["receipts"] * 2}, 1, rules, bus=True, audit="Mismatch")
check("incomplete route", mq[0] | {"routes": []}, 1, rules, bus=True, audit="Mismatch")
check("MassTransit", mq[10], 3, rules, bus=True, audit="Unused")
check("ambiguous consumer", mq[0], 3, policy(stock, dict(id="contract", contract="Shop.OrderPlaced",
      require="inline")), bus=True, target="AmbiguousConvention")
check("unattributed row", mq[5] | {"listeners": [l | {"mode": "Durable"} for l in mq[5]["listeners"]], "inboxRow": True}, 3,
      policy(dict(id="all", require="durable-inbox")), bus=True, target="UnverifiedInbox")
idle = [mq[8]["listeners"][0] | {"contract": "Shop.OrderCancelled"}]
gap = check("unpublished contract", mq[8] | {"listeners": idle, "destinations": [], "receipts": [], "inboxRow": False}, 3,
            policy(stock), bus=True, target="UnverifiedInbox")
assert gap["issues"] == [{"level": "Review", "code": "NoListener"}], gap
check("unexercised listener", mq[0] | {"listeners": mq[0]["listeners"] + [idle[0] | {"queue": "idle"}]}, 3, bus=True)
check("incomplete evidence stays", mq[8] | {"routes": []}, 3, policy(stock), bus=True, target="IncompleteEvidence")
lost = check("change is reported", mq[0] | {"receipts": []}, 1, bus=True, target="DeliveryFinding")
assert lost["issues"] == [{"level": "Block", "code": "MissingReceipt"}], lost
for key, value in [("queue", "other"), ("engine", "MassTransit"), ("contract", "Other")]:
    check("rule scope " + key, mq[0], 3, policy(stock | {key: value}), bus=True, target="DeliveryObserved")
check("approval needs a durable rule", mq[0], 2, policy(stock | {"require": "inline"}, approvals=[migration]), bus=True)
check("no default for messaging", mq[0], 2, policy(stock, approvals=[migration | {"rule": "default-http"}]), bus=True)
for key in ["service", "queue", "contract", "handler", "engine"]:
    change = migration | {key: "MassTransit" if key == "engine" else "other"}
    check("scope " + key, mq[0], 1, policy(stock, approvals=[change]), bus=True, audit="Unused")
    check("required " + key, mq[0], 2, policy(stock, approvals=[{k: v for k, v in migration.items() if k != key}]), bus=True)
for key, value in [("queue", "*"), ("engine", "unknown"), ("allow", "unknown")]:
    check("invalid " + key, mq[0], 2, policy(stock, approvals=[migration | {key: value}]), bus=True)

pointers = 0
for run in evidence["runs"]:
    for row in run["rows"]:
        item = json.loads(Path(row["source"]).read_text())
        for token in row["pointer"].split("/")[1:]:
            item = item[int(token)] if isinstance(item, list) else item[token]
        assert row["subject"] == (item["endpoint"] if "endpoint" in item else
                                  f"{item['service']} / {item['queue']} / {item['handler']}")
        pointers += 1
assert pointers == 46
print(f"Verified {count} process checks and {pointers} source pointers")

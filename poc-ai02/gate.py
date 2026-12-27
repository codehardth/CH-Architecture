"""Bounded executable witness for one monetary contract in a trusted checkout."""

from pathlib import Path
from functools import lru_cache
import argparse, json, sqlite3, subprocess, sys, tempfile, shutil, yaml
from jsonschema import Draft202012Validator
from jsonschema.exceptions import SchemaError

HERE = Path(__file__).resolve().parent
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
FILES = ("architecture.yaml", "schema.sql", "Domain.cs", "openapi.yaml", "view.ts")


class Unique(yaml.SafeLoader):
    def compose_node(self, parent, index):
        ensure(not self.check_event(yaml.AliasEvent), "YAML aliases outside profile")
        return super().compose_node(parent, index)

    def construct_mapping(self, node, deep=False):
        row = super().construct_mapping(node, deep)
        if len(row) != len(node.value):
            raise ValueError("duplicate key")
        return row


def read(root):
    return {f: (root / f).read_text() for f in FILES}


def load(text):
    return yaml.load(text, Loader=Unique)


def ensure(ok, error):
    if not ok:
        raise ValueError(error)


def command(cmd, work, stdin=""):
    p = subprocess.run(
        cmd, text=True, input=stdin, cwd=work, capture_output=True, timeout=90
    )
    ensure(
        p.returncode == 0,
        Path(cmd[0]).name
        + " failed: "
        + (p.stderr or p.stdout)[-500:].replace(str(work), "<work>"),
    )
    return p.stdout


@lru_cache(maxsize=16)
def domain(source, amounts):
    with tempfile.TemporaryDirectory() as folder:
        tmp = Path(folder)
        for name in ("Quote.csproj", "Program.cs", "global.json"):
            shutil.copyfile(HERE / name, tmp / name)
        (tmp / "Domain.cs").write_text(source)
        command(
            [
                "dotnet",
                "build",
                "Quote.csproj",
                "-c",
                "Release",
                "-m:1",
                "-p:RestoreSources=" + folder,
            ],
            tmp,
        )
        return json.loads(
            command(
                ["dotnet", "bin/Release/net11.0/Quote.dll"], tmp, json.dumps(amounts)
            )
        )


@lru_cache(maxsize=32)
def ui(source, serialized):
    with tempfile.TemporaryDirectory() as folder:
        tmp = Path(folder)
        (tmp / "view.ts").write_text(source)
        (tmp / "package.json").write_text('{"type":"module"}')
        return json.loads(
            command(["node", HERE / "ui.mjs", tmp / "view.ts"], tmp, serialized)
        )


def storage(sql, amounts, maximum, flag):
    db = sqlite3.connect(":memory:")
    try:
        ensure(
            sql.lstrip().upper().startswith("CREATE TABLE "),
            "expected a table definition",
        )
        db.execute(sql)
        cols = {r[1]: r for r in db.execute("PRAGMA table_info(orders)")}
        col = cols.get("amount_usd_cents")
        if col is None:
            flag("UNIT", "database", "amount_usd_cents missing")
            return
        if (
            col[2] != "INTEGER"
            or not db.execute(
                "SELECT strict FROM pragma_table_list WHERE name='orders'"
            ).fetchone()[0]
        ):
            flag("PRECISION", "database", "expected strict integer")
        if not col[3]:
            flag("NULL", "database", "nullable amount")
        returned = []
        for value in (*amounts, None, -1, maximum + 1, 1.25):
            valid = type(value) is int and 0 <= value <= maximum
            try:
                stored = db.execute(
                    "INSERT INTO orders(amount_usd_cents) VALUES (?) RETURNING amount_usd_cents",
                    (value,),
                ).fetchone()[0]
            except sqlite3.IntegrityError:
                if valid:
                    flag("RANGE", "database", "rejected " + str(value))
                continue
            if not valid:
                if value is not None:
                    flag("RANGE", "database", "accepted " + str(value))
            elif type(stored) is not int or stored != value:
                flag("VALUE", "database", "changed " + str(value))
            else:
                returned.append(stored)
        return tuple(returned)
    finally:
        db.close()


def api(text, contract, rows, flag):
    doc = load(text)
    ensure(doc["openapi"] == "3.1.0", "expected OpenAPI 3.1.0")
    schema = doc["paths"]["/quote"]["get"]["responses"]["200"]["content"][
        "application/json"
    ]["schema"]

    def inline(value):
        if isinstance(value, dict):
            ensure(
                not (value.keys() & {"$ref", "$dynamicRef", "$recursiveRef"}),
                "only inline schema supported",
            )
            for item in value.values():
                inline(item)
        if isinstance(value, list):
            for item in value:
                inline(item)

    inline(schema)
    Draft202012Validator.check_schema(schema)
    validator = Draft202012Validator(schema)
    props = schema["properties"]
    amount = props.get("amountCents", {})
    if amount.get("x-unit") != contract["unit"]:
        flag("UNIT", "api", "x-unit")
    if amount.get("type") != "integer":
        flag("PRECISION", "api", "integer required")
    if any(amount.get(k) != contract[k] for k in ("minimum", "maximum")):
        flag("RANGE", "api", "bounds")
    if props.get("requiresReview", {}).get("type") != "boolean":
        flag("DECISION", "api", "expected boolean")
    for field in ("amountCents", "requiresReview"):
        if field not in schema.get("required", []) or validator.is_valid(
            dict(rows[0], **{field: None})
        ):
            flag("NULL", "api", field)
    for row in rows:
        if not validator.is_valid(row):
            flag("WIRE", "api", str(row))
    for invalid in (-1, contract["maximum"] + 1, 1.25):
        if validator.is_valid(dict(rows[0], amountCents=invalid)):
            flag("WIRE", "api", "accepted " + str(invalid))


def evaluate(files):
    events = []

    def flag(rule, layer, detail, status="block"):
        events.append(dict(rule=rule, layer=layer, detail=detail, status=status))

    evidence = {}
    stage = "specification"
    try:
        policy = load(files["architecture.yaml"])
        money = policy["money"]
        review = policy["review"]
        hi = money["maximum"]
        threshold = review["aboveCents"]
        ensure(
            set(policy) == {"version", "decision", "money", "review"}
            and set(money) == {"unit", "nullable", "minimum", "maximum"}
            and set(review) == {"owner", "aboveCents"}
            and type(policy["version"]) is int
            and policy["version"] == 1
            and policy["decision"] == "ADR-AI02-001"
            and money["unit"] == "USD-cent"
            and money["nullable"] is False
            and type(money["minimum"]) is int
            and money["minimum"] == 0
            and type(hi) is int
            and type(threshold) is int
            and 100 < threshold < hi <= 2**53 - 1
            and review["owner"] == "domain",
            "unsupported policy",
        )
        amounts = tuple(
            sorted(
                {
                    0,
                    1,
                    99,
                    100,
                    101,
                    threshold - 1,
                    threshold,
                    threshold + 1,
                    hi - 1,
                    hi,
                }
            )
        )
        stage = "database"
        stored = storage(files["schema.sql"], amounts, hi, flag)
        # Continue diagnostic probes with original values if storage already failed.
        passed_storage = stored == amounts
        stage = "domain"
        result = domain(files["Domain.cs"], stored if passed_storage else amounts)
        if result["type"] != "Int64":
            flag("PRECISION", stage, result["type"])
        if result["nullable"]:
            flag("NULL", stage, "nullable amount")
        if result["unit"] != money["unit"]:
            flag("UNIT", stage, str(result["unit"]))
        rows = result["rows"]
        ensure(len(rows) == len(amounts), "missing domain output")
        for value, row in zip(amounts, rows):
            if row["amountCents"] != value:
                flag("VALUE", stage, str(value))
            if row["requiresReview"] is not (value > threshold):
                flag("DECISION", stage, str(value))
        stage = "api"
        api(files["openapi.yaml"], money, rows, flag)
        stage = "ui"
        view = ui(files["view.ts"], json.dumps(rows))
        amount, decision = view["amount"], view["flag"]
        ensure(amount and decision, "missing UI property")
        for meta, expected in [(amount, "number"), (decision, "boolean")]:
            if (
                meta["optional"]
                or "null" in meta["type"]
                or "undefined" in meta["type"]
            ):
                flag("NULL", stage, str(meta))
            if meta["type"] != expected:
                flag("TYPE", stage, str(meta))
        if amount["annotation"] != "UsdCents":
            flag("UNIT", stage, str(amount))
        if not view["declared"]:
            flag("TYPE", stage, "render must accept Quote")
        flipped = [
            r["requiresReview"]
            for r, v in zip(rows, view["inverted"], strict=True)
            if v is not (not r["requiresReview"])
        ]
        if flipped:
            flag("OWNER", stage, f"ignored {len(flipped)} inverted flags")
        if view["ownership"] == "computed":
            flag("OWNER", stage, "local review expression")
        elif view["ownership"] != "forwarded":
            flag("OWNER", stage, "indirect expression", "review")
        witnesses = []
        for value, row, rendered in zip(amounts, rows, view["rendered"], strict=True):
            expected = f"${value//100}.{value%100:02d}"
            if rendered.get("display") != expected:
                flag(
                    "DISPLAY",
                    stage,
                    f"{value}: expected {expected}, observed {rendered.get('display')}",
                )
            if rendered.get("review") is not row["requiresReview"]:
                flag("DECISION", stage, str(value))
            witnesses.append(dict(cents=value, wire=row, ui=rendered))
        evidence = dict(
            storageRoundTrip=passed_storage,
            ownership=view["ownership"],
            ignoredFlags=len(flipped),
            witnesses=witnesses,
        )
    except (
        ValueError,
        RecursionError,
        KeyError,
        IndexError,
        AttributeError,
        TypeError,
        OverflowError,
        sqlite3.Error,
        OSError,
        subprocess.SubprocessError,
        yaml.YAMLError,
        SchemaError,
    ) as e:
        flag("INCOMPLETE", stage, str(e)[:520], "check-failed")
    statuses = {e["status"] for e in events}
    status = next(
        (k for k in ("check-failed", "block", "review") if k in statuses), "pass"
    )
    return dict(
        status=status, decision="ADR-AI02-001", events=events, evidence=evidence
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=HERE)
    try:
        report = evaluate(read(parser.parse_args().root))
    except (OSError, ValueError) as exc:
        report = dict(status="check-failed", error=str(exc))
    print(json.dumps(report, indent=2))
    sys.exit(CODES[report["status"]])

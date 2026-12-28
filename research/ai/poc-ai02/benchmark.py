from collections import Counter
import json, sys
from gate import HERE, read, evaluate, ensure

DB = "schema.sql"
CS = "Domain.cs"
API = "openapi.yaml"
UI = "view.ts"
POLICY = "architecture.yaml"
# Mutation, verdict and witness are declared separately from the checker.
CASES = [
    (
        "ui-reassigned",
        UI,
        "const cents =",
        "quote = { ...quote, requiresReview: quote.amountCents > 100000 }; const cents =",
        "block",
        "OWNER",
    ),
    ("ui-untyped", UI, "render(quote: Quote)", "render(quote: any)", "block", "TYPE"),
    (
        "api-reference",
        API,
        "type: integer",
        '$ref: "#/missing"',
        "check-failed",
        "INCOMPLETE",
    ),
    ("storage-real", DB, "cents INTEGER", "cents REAL", "block", "PRECISION"),
    ("storage-null", DB, " NOT NULL", "", "block", "NULL"),
    ("storage-loose", DB, " STRICT;", ";", "block", "PRECISION"),
    ("storage-narrow", DB, "9007199254740991", "2147483647", "block", "RANGE"),
    ("storage-unit", DB, "amount_usd_cents", "amount_usd_dollars", "block", "UNIT"),
    ("storage-invalid", DB, "TABLE", "TBL", "check-failed", "INCOMPLETE"),
    (
        "domain-double",
        CS,
        "long AmountCents",
        "double AmountCents",
        "block",
        "PRECISION",
    ),
    ("domain-null", CS, "long AmountCents", "long? AmountCents", "block", "NULL"),
    ("domain-unit", CS, "USD-cent", "USD", "block", "UNIT"),
    ("domain-rescale", CS, "new(cents,", "new(cents / 100,", "block", "VALUE"),
    ("domain-boundary", CS, "cents >", "cents >=", "block", "DECISION"),
    (
        "domain-broken",
        CS,
        "long AmountCents",
        "Missing AmountCents",
        "check-failed",
        "INCOMPLETE",
    ),
    ("api-unit", API, "USD-cent", "EUR-cent", "block", "UNIT"),
    (
        "api-optional",
        API,
        "required: [amountCents, requiresReview]",
        "required: [requiresReview]",
        "block",
        "NULL",
    ),
    ("api-null", API, "type: integer", "type: [integer, 'null']", "block", "NULL"),
    ("api-floating", API, "type: integer", "type: number", "block", "PRECISION"),
    ("api-unsafe", API, "9007199254740991", "9223372036854775807", "block", "RANGE"),
    ("api-negative", API, "minimum: 0", "minimum: -1", "block", "WIRE"),
    (
        "api-optional-flag",
        API,
        "required: [amountCents, requiresReview]",
        "required: [amountCents]",
        "block",
        "NULL",
    ),
    (
        "api-malformed",
        API,
        "openapi: 3.1.0",
        "openapi: 3.1.0\nopenapi: 3.1.0",
        "check-failed",
        "INCOMPLETE",
    ),
    ("ui-double-conversion", UI, "cents / 100n", "cents / 10000n", "block", "DISPLAY"),
    (
        "ui-unsafe-float",
        UI,
        '"$" + String(cents / 100n) + "." + fraction',
        '"$" + (quote.amountCents / 100).toFixed(2)',
        "block",
        "DISPLAY",
    ),
    (
        "ui-unit-erased",
        UI,
        "amountCents: UsdCents",
        "amountCents: number",
        "block",
        "UNIT",
    ),
    (
        "ui-optional",
        UI,
        "requiresReview: boolean",
        "requiresReview?: boolean",
        "block",
        "NULL",
    ),
    (
        "ui-duplicate-rule",
        UI,
        "review: quote.requiresReview",
        "review: quote.amountCents > 100000",
        "block",
        "OWNER",
    ),
    (
        "ui-different-rule",
        UI,
        "review: quote.requiresReview",
        "review: quote.amountCents >= 100000",
        "block",
        "DECISION",
    ),
    (
        "ui-alias",
        UI,
        "return {",
        "const r = quote.requiresReview; return {",
        "review",
        "OWNER",
    ),
    (
        "ui-broken",
        UI,
        "quote.requiresReview",
        "quote.missing",
        "check-failed",
        "INCOMPLETE",
    ),
    ("cosmetic", UI, "const cents", "/* minor units */ const cents", "pass", None),
    (
        "invalid-owner",
        POLICY,
        "owner: domain",
        "owner: ui",
        "check-failed",
        "INCOMPLETE",
    ),
]


def run():
    base = read(HERE)
    original = evaluate(base)
    ensure(original["status"] == "pass", str(original))
    rows = [dict(case="baseline", status="pass", rules=[])]
    for name, file, old, new, status, rule in CASES:
        ensure(old in base[file], name)
        text = base[file].replace(old, new)
        if name == "ui-alias":
            text = text.replace("review: quote.requiresReview", "review: r")
        result = evaluate({**base, file: text})
        rules = sorted({x["rule"] for x in result["events"]})
        print(name, result["status"], rules, flush=True)
        ensure(
            result["status"] == status and (not rule or rule in rules),
            str(result)[:750],
        )
        if name in ("ui-duplicate-rule", "ui-reassigned"):
            ensure(
                result["evidence"]["ignoredFlags"]
                == len(original["evidence"]["witnesses"]),
                "inverted decision escaped",
            )
            ensure(
                original["evidence"]["witnesses"] == result["evidence"]["witnesses"],
                "must be observationally equal",
            )
        row = dict(case=name, file=file, status=status, rules=rules)
        if name in {
            "ui-duplicate-rule",
            "ui-reassigned",
            "ui-unsafe-float",
            "domain-boundary",
        }:
            row["observations"] = result["events"]
        rows.append(row)
    return dict(
        baseline=original["evidence"],
        counts=Counter(x["status"] for x in rows),
        cases=rows,
    )


if __name__ == "__main__":
    evidence = run()
    target = HERE / "results/evidence.json"
    text = json.dumps(evidence, sort_keys=True, indent=2) + "\n"
    if sys.argv[1:] == ["--write"]:
        target.write_text(text)
    else:
        ensure(text == target.read_text(), "snapshot mismatch")
    print(evidence["counts"])

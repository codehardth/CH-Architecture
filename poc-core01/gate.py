"""Standalone Python candidate for the normalized POC-13 decision."""

import json
import sys

SLOTS = ("backend", "frontend", "database", "rest", "grpc", "sse", "ws")
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}


def decide(rows):
    if not isinstance(rows, list) or len(rows) != len(SLOTS):
        return "check-failed"
    result = "pass"
    for slot, row in zip(SLOTS, rows):
        if not isinstance(row, list) or len(row) != 3:
            return "check-failed"
        name, status, code = row
        if (
            name != slot
            or not isinstance(status, str)
            or type(code) is not int
            or CODES.get(status) != code
            or status == "check-failed"
        ):
            return "check-failed"
        if status == "block" or (status == "review" and result == "pass"):
            result = status
    return result


def encode(status):
    return f"{status}/{CODES[status]}"


def main():
    batch = sys.argv[1:] == ["--batch"]
    if not batch and len(sys.argv) != 1:
        return 2
    try:
        for line in sys.stdin:
            data = json.loads(line)
            if not batch:
                status = decide(data)
                print(encode(status))
                return CODES[status]
            if not isinstance(data, list):
                return 2
            print(" ".join(encode(decide(case)) for case in data), flush=True)
    except (ValueError, RecursionError):
        return 2
    return 0 if batch else 2


if __name__ == "__main__":
    sys.exit(main())

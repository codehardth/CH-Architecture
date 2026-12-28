"""Run the IAM01 disposable realm with two accounts sharing one audience."""
import copy
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "poc-iam01"))
from verify_keycloak import configure, main


def setup(home):
    reader, writer = configure(home)
    target = home / "data/import/ch-iam01-realm.json"
    realm = json.loads(target.read_text())
    audience = next(m for m in reader["protocolMappers"] if m["name"] == "orders-audience")
    for client, permission in [(reader, "order.read"), (writer, "order.write")]:
        # Vary permission while keeping issuer, protected API and signing keys fixed.
        registered = next(c for c in realm["clients"] if c["clientId"] == client["clientId"])
        registered["protocolMappers"] = [copy.deepcopy(audience), {
            "name": "fixture-permission",
            "protocol": "openid-connect",
            "protocolMapper": "oidc-hardcoded-claim-mapper",
            "config": {"claim.name": "permission", "claim.value": permission,
                       "jsonType.label": "String", "access.token.claim": "true", "id.token.claim": "false"}
        }]
    target.write_text(json.dumps(realm))
    return reader, writer


if __name__ == "__main__":
    main(setup, "Iam02")

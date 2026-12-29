"""Issue all comparison profiles together on IAM03's disposable Keycloak server."""
import copy
import json
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(ROOT.parent / "poc-iam03"))
import live as issuer


def setup():
    data, clients = issuer.configure()
    data["groups"] = [dict(name="writers", clientRoles={"ch-orders": ["order.write"]})]
    reader = next(c for c in clients if c["clientId"] == "probe-read")
    user = next(u for u in data["users"] if u["serviceAccountClientId"] == "probe-read")
    for name in ["group", "constant"]:
        cid = "probe-" + name
        app = copy.deepcopy(reader)
        app["clientId"] = cid
        account = copy.deepcopy(user)
        account.update(username="service-account-" + cid, serviceAccountClientId=cid)
        if name == "group":
            account["groups"] = ["/writers"]
        else:
            app["protocolMappers"] = [app["protocolMappers"][0], dict(
                name="fixed", protocol="openid-connect", protocolMapper="oidc-hardcoded-claim-mapper",
                config={"claim.name": "permission", "claim.value": "order.write",
                        "jsonType.label": "String", "access.token.claim": "true"})]
        for mappings in [data["scopeMappings"], *data["clientScopeMappings"].values()]:
            mappings.append(dict(next(m for m in mappings if m.get("client") == "probe-read"), client=cid))
        data["clients"].append(app)
        data["users"].append(account)
        clients.append(app)
    return data, clients


def check(packet, args, port, protocol):
    packet["config"] = {}  # Only issuer, public keys and ephemeral tokens cross the pipe.
    subprocess.run(["dotnet", "bin/Release/net10.0/Iam09.dll", "--write" if args.write else "--live"],
                   input=json.dumps(packet), text=True, cwd=ROOT, check=True, timeout=60)


if __name__ == "__main__":
    issuer.main(setup, check)

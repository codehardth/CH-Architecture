"""Local synthetic identities only. Reuse IAM03's pinned disposable realm launcher."""
import copy
import http.client
import json
from pathlib import Path
import secrets
import subprocess
import sys
import urllib.parse

ROOT = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(ROOT.parent / "poc-iam03"))
import live as issuer
EXAMPLE = "--example" in sys.argv
if EXAMPLE:
    sys.argv.remove("--example")

USERS = [("alice", "north", "both"), ("bob", "north", "both"),
         ("cara", "south", "both"), ("reader", "north", "read"), ("unassigned", None, "both")]
PASSWORDS = {name: secrets.token_urlsafe(32) for name, _, _ in USERS}


def setup():
    data = json.loads(issuer.SEED.read_text())
    web = data["clients"][0]
    audience = web["protocolMappers"][0]
    roles = data["clientScopes"][0]["protocolMappers"][0]
    roles["config"]["claim.name"] = "permission"
    tenant = dict(name="tenant", protocol="openid-connect", protocolMapper="oidc-usermodel-attribute-mapper",
                  config={"user.attribute": "tenant", "claim.name": "tenant",
                          "jsonType.label": "String", "access.token.claim": "true"})
    data["clientScopes"].append(dict(name="dispatch", protocol="openid-connect",
                                     attributes={"include.in.token.scope": "true"}))
    data["users"] = []
    for name, region, access in USERS:
        grants = ["order.read"] if access == "read" else ["order.read", "order.write"]
        data["users"].append(dict(username=name, enabled=True, firstName=name, lastName="Probe",
                                  email=name + "@example.invalid", emailVerified=True,
                                  attributes={"tenant": [region]} if region else {},
                                  credentials=[dict(type="password", value=PASSWORDS[name], temporary=False)],
                                  clientRoles={"ch-orders": grants}))
    services = []
    for client in ["portal", "inventory", "reporter", "no-scope", "other-api", "limited"]:
        machine = client != "portal"
        aud = copy.deepcopy(audience)
        if client == "other-api":
            aud["config"]["included.client.audience"] = "ch-web"
        app = dict(clientId=client, protocol="openid-connect", enabled=True, publicClient=not machine,
                   standardFlowEnabled=False, directAccessGrantsEnabled=not machine,
                   serviceAccountsEnabled=machine, fullScopeAllowed=False,
                   defaultClientScopes=["dispatch"] if machine and client != "no-scope" else [],
                   optionalClientScopes=[], protocolMappers=[aud, copy.deepcopy(roles), tenant])
        data["clients"].append(app)
        data["clientScopeMappings"]["ch-orders"].append(dict(client=client, roles=["order.read", "order.write"]))
        if not machine:
            app["protocolMappers"].append(dict(name="subject", protocol="openid-connect",
                                              protocolMapper="oidc-sub-mapper",
                                              config={"access.token.claim": "true"}))
        if machine:
            app["clientAuthenticatorType"] = "client-secret"
            services.append(app)
            grants = ["order.read"] if client == "limited" else ["order.read", "order.write"]
            data["users"].append(dict(username="service-account-" + client, enabled=True,
                                      serviceAccountClientId=client, attributes={"tenant": ["north"]},
                                      clientRoles={"ch-orders": grants}))
    return data, services


def evaluate(packet, args, port, protocol):
    # This disposable public client exists solely to mint test users on loopback.
    for user, _, _ in USERS:
        conn = http.client.HTTPConnection(issuer.HOST, port, timeout=10)
        try:
            body = urllib.parse.urlencode(dict(grant_type="password", client_id="portal",
                                               username=user, password=PASSWORDS[user]))
            conn.request("POST", protocol + "/token", body, {"Content-Type": "application/x-www-form-urlencoded"})
            response = conn.getresponse()
            if response.status != 200:
                raise RuntimeError(f"Fixture account returned HTTP {response.status}")
            packet["tokens"][user] = json.loads(response.read())["access_token"]
        finally:
            conn.close()
    del packet["config"]
    subprocess.run(["dotnet", "bin/Release/net10.0/Authorization.dll", "--write" if args.write else "--live",
                    *(["--example"] if EXAMPLE else [])],
                   input=json.dumps(packet), text=True, check=True, cwd=ROOT, timeout=150)


if __name__ == "__main__":
    issuer.main(setup, evaluate)

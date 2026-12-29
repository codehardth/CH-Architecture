"""Local-only Keycloak import, OAuth observations and one in-memory handoff."""
import base64
import hashlib
from html.parser import HTMLParser
import http.client
from http.cookies import SimpleCookie
import json
from pathlib import Path
import secrets
import subprocess
import sys
from urllib.parse import parse_qs, urlencode, urlsplit

ROOT = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(ROOT.parent / "poc-iam03"))
import live as issuer

CALLBACK = "https://portal.example.invalid/callback"
PASSWORD = secrets.token_urlsafe(32)
PROFILES = {
    "signed": None, "reader": "order.read", "writer": "order.write",
    "approver": "order.approve", "south": "order.approve", "missing": "order.approve",
    "invalid": "order.approve", "other": "order.read", "alias": "order.read"
}


def mapper(name, kind, config):
    return dict(name=name, protocol="openid-connect", protocolMapper=kind,
                config={**config, "access.token.claim": "true", "id.token.claim": "false"})


def claim(name, value):
    return mapper(name, "oidc-hardcoded-claim-mapper",
                  {"claim.name": name, "claim.value": value, "jsonType.label": "String"})


def setup():
    clients = []
    users = [dict(username="reviewer", enabled=True, emailVerified=True, email="user@example.invalid",
                  firstName="Fixture", lastName="User",
                  credentials=[dict(type="password", value=PASSWORD, temporary=False)])]
    common = dict(protocol="openid-connect", enabled=True, fullScopeAllowed=False,
                  directAccessGrantsEnabled=False, implicitFlowEnabled=False,
                  defaultClientScopes=[], optionalClientScopes=[], redirectUris=[])
    for name, permission in PROFILES.items():
        attributes = {"employee": name, "tenant": "south" if name == "south" else "north",
                      "limit_minor": "bad" if name == "invalid" else "10000"}
        if name != "missing":
            attributes["department"] = "shipping"
        if permission:
            attributes["label" if name == "alias" else "permission"] = permission
        # These APIs are audience identifiers, not clients in the imported realm.
        audience = "billing" if name == "other" else "orders"
        mappers = [mapper("aud", "oidc-audience-mapper", {"included.custom.audience": audience})]
        mappers.extend(claim(k, v) for k, v in attributes.items())
        clients.append(dict(common, clientId=name, publicClient=False, clientAuthenticatorType="client-secret",
                            standardFlowEnabled=False, serviceAccountsEnabled=True, protocolMappers=mappers))
        users.append(dict(username="service-account-" + name, serviceAccountClientId=name, enabled=True))
    browser = dict(common, clientId="portal", publicClient=True, serviceAccountsEnabled=False,
                   standardFlowEnabled=True, redirectUris=[CALLBACK],
                   attributes={"pkce.code.challenge.method": "S256"},
                   protocolMappers=[mapper("aud", "oidc-audience-mapper", {"included.custom.audience": "orders"}),
                                    mapper("subject", "oidc-sub-mapper", {}), claim("permission", "order.read")])
    return dict(realm="ch-disc03", enabled=True, users=users, clients=[browser, *clients]), clients


class Login(HTMLParser):
    action = None

    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        if tag == "form" and fields.get("id") == "kc-form-login":
            self.action = fields["action"]


def observe(port, protocol):
    # Only connect to the ephemeral issuer. Capture redirects without visiting the callback.
    cookies = {}

    def local(path, form=None):
        conn = http.client.HTTPConnection("127.0.0.1", port, timeout=10)
        try:
            headers = {"Cookie": "; ".join(k + "=" + v for k, v in cookies.items())}
            if form is not None:
                headers["Content-Type"] = "application/x-www-form-urlencoded"
            conn.request("POST" if form else "GET", path, urlencode(form) if form else None, headers)
            r = conn.getresponse()
            for key, value in r.getheaders():
                if key.lower() == "set-cookie":
                    cookies.update({k: v.value for k, v in SimpleCookie(value).items()})
            return r.status, r.getheader("Location", ""), r.read()
        finally:
            conn.close()

    state = secrets.token_urlsafe(20)
    verifier = secrets.token_urlsafe(48)
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
    query = dict(client_id="portal", response_type="code", scope="openid", redirect_uri=CALLBACK, state=state)
    pkce = dict(code_challenge=challenge, code_challenge_method="S256")
    auth = protocol + "/auth?"
    status, location, _ = local(auth + urlencode(query))
    if status != 302 or location.split("?")[0] != CALLBACK or parse_qs(urlsplit(location).query).get("error") != ["invalid_request"]:
        raise RuntimeError(f"Unexpected missing-PKCE outcome {status}")
    status, location, _ = local(auth + urlencode({**query, "code_challenge": verifier, "code_challenge_method": "plain"}))
    if status != 302 or location.split("?")[0] != CALLBACK or parse_qs(urlsplit(location).query).get("error") != ["invalid_request"]:
        raise RuntimeError(f"Unexpected plain-PKCE outcome {status}")
    status, location, _ = local(auth + urlencode({**query, **pkce, "redirect_uri": CALLBACK + "/unlisted"}))
    if status != 400 or location:
        raise RuntimeError("Unexpected redirect outcome")
    status, _, body = local(auth + urlencode({**query, **pkce}))
    login = Login()
    login.feed(body.decode())
    action = urlsplit(login.action or "")
    if (status != 200 or action.scheme != "http" or action.netloc != f"127.0.0.1:{port}"
            or not action.path.startswith("/realms/ch-disc03/login-actions/")):
        raise RuntimeError("Unexpected fixture login form")
    status, location, _ = local(action.path + "?" + action.query, dict(username="reviewer", password=PASSWORD))
    params = parse_qs(urlsplit(location).query)
    if status != 302 or location.split("?")[0] != CALLBACK or params.get("state") != [state] or len(params.get("code", [])) != 1:
        raise RuntimeError(f"Unexpected fixture callback {status}")

    def exchange(code, proof):
        status, _, body = local(protocol + "/token", dict(client_id="portal", grant_type="authorization_code",
                                redirect_uri=CALLBACK, code=code, code_verifier=proof))
        return status, json.loads(body)

    status, body = exchange(params["code"][0], verifier)
    if status != 200:
        raise RuntimeError(f"Authorization code exchange failed {status}")
    # The signed-in session returns a second code, so only the verifier differs from the exchange above.
    _, location, _ = local(auth + urlencode({**query, **pkce}))
    codes = parse_qs(urlsplit(location).query).get("code", [])
    if location.split("?")[0] != CALLBACK or len(codes) != 1:
        raise RuntimeError("Second authorization code was not issued")
    status, failure = exchange(codes[0], secrets.token_urlsafe(48))
    if status != 400 or failure.get("error") != "invalid_grant" or "access_token" in failure:
        raise RuntimeError(f"Unexpected wrong-verifier outcome {status} {failure.get('error')}")
    token = body["access_token"]
    status, _, body = local(protocol + "/token", dict(client_id="reader", grant_type="client_credentials"))
    failure = json.loads(body)
    if status != 401 or failure.get("error") != "unauthorized_client" or "access_token" in failure:
        raise RuntimeError(f"Unexpected unauthenticated client outcome {status} {failure.get('error')}")
    return token


def consume(packet, args, port, protocol):
    packet["tokens"]["portal"] = observe(port, protocol)
    packet["clients"] = packet.pop("config")["clients"]
    print("IAM08 verified S256 exchange, wrong verifier, missing and plain challenge, unlisted redirect and missing client authentication", flush=True)
    subprocess.run(["dotnet", "bin/Release/net10.0/PolicyLab.dll", "--write" if args.write else "--live"],
                   input=json.dumps(packet), text=True, check=True, cwd=ROOT, timeout=120)


if __name__ == "__main__":
    issuer.main(setup, consume, startup_timeout=540)

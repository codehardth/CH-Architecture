"""One ephemeral realm. Never persist access tokens, JWKS or generated credentials."""
import argparse
import copy
import hashlib
import http.client
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import subprocess
import sys
import tarfile
import tempfile
import time

ROOT = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(ROOT.parent / "poc-iam01"))
from verify_keycloak import request, HOST, VERSION, SHA256, SEED


def configure():
    realm = json.loads(SEED.read_text())
    realm["users"] = []
    web, _, billing = realm["clients"]
    billing["enabled"] = True
    clients = []
    for case in json.loads(Path("fixtures/cases.json").read_text()):
        cid = "probe-" + case["name"]
        audience = copy.deepcopy(web["protocolMappers"][0])
        audience["config"]["included.client.audience"] = case.get("audience", "ch-orders")
        mapper = copy.deepcopy(realm["clientScopes"][0]["protocolMappers"][0])
        mapper["config"].update({
            "claim.name": case.get("claim", "permission"),
            "access.token.claim": str(case.get("access", True)).lower(),
            "usermodel.clientRoleMapping.clientId": case.get("source", "ch-orders")
        })
        app = dict(clientId=cid, enabled=True, protocol="openid-connect", publicClient=False,
                   serviceAccountsEnabled=True, standardFlowEnabled=False, fullScopeAllowed=False,
                   clientAuthenticatorType="client-secret", defaultClientScopes=[], optionalClientScopes=[],
                   protocolMappers=[audience, mapper])
        realm["clients"].append(app)
        clients.append(app)
        for owner, roles in [("ch-orders", case.get("scope", ["order.read", "order.write"])),
                             ("ch-billing", ["order.read"])]:
            realm["clientScopeMappings"][owner].append(dict(client=cid, roles=roles))
        realm["scopeMappings"].append(dict(client=cid, roles=["order.read"]))
        realm["users"].append(dict(username="service-account-" + cid, serviceAccountClientId=cid,
                                   enabled=True, realmRoles=case.get("realm", []),
                                   clientRoles={"ch-orders": case["orders"], "ch-billing": case.get("billing", [])}))
    return realm, clients


def run(packet, args):
    mode = "--check" if args.offline else "--write" if args.write else "--live"
    targets = [(ROOT, "Iam03")]
    if args.with_worker:
        targets.append((ROOT.parent / "poc-iam04", "Iam04"))
    for cwd, name in targets:
        subprocess.run(["dotnet", f"bin/Release/net10.0/{name}.dll", mode], cwd=cwd,
                       input=json.dumps(packet), text=True, check=True, timeout=90)


def verify(home, work, args, setup, consume, *, startup_timeout=180):
    data, clients = setup()
    packet = {"config": copy.deepcopy(data)}
    for client in clients:
        client["secret"] = secrets.token_hex(32)
    target = home / "data/import"
    target.mkdir(parents=True, exist_ok=True)
    (target / "ch-disc03-realm.json").write_text(json.dumps(data))
    with socket.socket() as sock:
        sock.bind((HOST, 0))
        port = sock.getsockname()[1]
    base = f"http://{HOST}:{port}"
    realm = "/realms/ch-disc03"
    protocol = realm + "/protocol/openid-connect"
    env = {"PATH": os.environ["PATH"], "HOME": str(work),
           "JAVA_OPTS_APPEND": "-XX:ActiveProcessorCount=3 -Xmx768m"}
    command = [str(home / "bin/kc.sh"), "start-dev", "--import-realm", f"--http-host={HOST}",
               f"--http-port={port}", f"--hostname={base}", "--cache=local"]
    server = subprocess.Popen(command, cwd=work, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        deadline = time.monotonic() + startup_timeout
        while time.monotonic() < deadline:
            if server.poll() is not None:
                raise RuntimeError("Disposable Keycloak failed to start")
            try:
                metadata = request(port, realm + "/.well-known/openid-configuration")
                if metadata["issuer"] == base + realm:
                    break
            except (OSError, http.client.HTTPException, RuntimeError):
                pass
            time.sleep(1)
        else:
            raise TimeoutError("Local realm was not ready")
        packet.update(issuer=metadata["issuer"], jwks=request(port, protocol + "/certs"),
                      tokens={c["clientId"]: request(port, protocol + "/token", c)["access_token"]
                              for c in clients})
        consume(packet, args, port, protocol)
    finally:
        server.terminate()
        try:
            server.wait(timeout=15)
        except subprocess.TimeoutExpired:
            server.kill()
            server.wait()


def main(setup=configure, consume=None, *, startup_timeout=180):
    os.chdir(ROOT)
    parser = argparse.ArgumentParser()
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--offline", action="store_true")
    modes.add_argument("--write", action="store_true")
    parser.add_argument("--with-worker", action="store_true")
    parser.add_argument("--archive")
    args = parser.parse_args()
    if consume is not None and (args.offline or args.with_worker):
        parser.error("This study uses the live issuer only")
    if args.offline:
        return run({"config": configure()[0]}, args)
    os.umask(0o077)
    with tempfile.TemporaryDirectory() as temp:
        work = Path(temp).resolve()
        archive = work / "server.tar.gz"
        if args.archive:
            shutil.copyfile(args.archive, archive)
        else:
            url = f"https://github.com/keycloak/keycloak/releases/download/{VERSION}/keycloak-{VERSION}.tar.gz"
            subprocess.run(["curl", "-fsSL", "--retry", "2", "--max-time", "240", url, "-o", archive], check=True)
        with archive.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != SHA256:
                raise ValueError("Unexpected Keycloak distribution digest")
        with tarfile.open(archive) as tar:
            tar.extractall(work, filter="data")
        verify(work / f"keycloak-{VERSION}", work, args, setup,
               consume or (lambda packet, args, port, protocol: run(packet, args)),
               startup_timeout=startup_timeout)


if __name__ == "__main__":
    main()

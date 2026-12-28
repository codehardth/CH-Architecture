"""Issue test tokens on a disposable loopback-only Keycloak after a Release build."""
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
import urllib.parse

VERSION = "26.8.4"
SHA256 = "2668ac3b86df262d3ee1356ab90610606d2648ef7f0cce7b718d62be52e9f9cd"
HOST = "127.0.0.1"
SEED = Path("../../discovery/poc-disc03/fixtures/realm.json")


def configure(home):
    realm = json.loads(SEED.read_text())
    realm["realm"] = "ch-iam01"
    realm.pop("defaultRole", None)
    web = next(c for c in realm["clients"] if c["clientId"] == "ch-web")
    # Preserve DISC03's orders audience mapper on ch-web only.
    other = dict(clientId="ch-other", protocol="openid-connect", enabled=True,
                 fullScopeAllowed=False, defaultClientScopes=[], optionalClientScopes=[])
    billing = next(c for c in realm["clients"] if c["clientId"] == "ch-billing")
    billing["enabled"] = True
    mapper = copy.deepcopy(next(m for m in web["protocolMappers"] if m["name"] == "orders-audience"))
    mapper["name"] = "billing-audience"
    mapper["config"]["included.client.audience"] = billing["clientId"]
    other["protocolMappers"] = [mapper]
    realm["clients"].append(other)
    for client in [web, other]:
        client.update(publicClient=False, serviceAccountsEnabled=True, standardFlowEnabled=False,
                      clientAuthenticatorType="client-secret", secret=secrets.token_hex(32))
    target = home / "data/import"
    target.mkdir(parents=True, exist_ok=True)
    (target / "ch-iam01-realm.json").write_text(json.dumps(realm))
    return web, other


def request(port, path, client=None):
    connection = http.client.HTTPConnection(HOST, port, timeout=5)
    try:
        if client is None:
            connection.request("GET", path)
        else:
            body = urllib.parse.urlencode(dict(grant_type="client_credentials",
                                              client_id=client["clientId"], client_secret=client["secret"]))
            connection.request("POST", path, body, {"Content-Type": "application/x-www-form-urlencoded"})
        response = connection.getresponse()
        if response.status != 200:
            raise RuntimeError(f"Local realm returned HTTP {response.status}")
        return json.loads(response.read())
    finally:
        connection.close()


def verify(home, work, setup, assembly):
    web, other = setup(home)
    with socket.socket() as sock:
        sock.bind((HOST, 0))
        port = sock.getsockname()[1]
    base = f"http://{HOST}:{port}"
    realm = "/realms/ch-iam01"
    protocol = realm + "/protocol/openid-connect"
    env = {"PATH": os.environ["PATH"], "HOME": str(work),
           "JAVA_OPTS_APPEND": "-XX:ActiveProcessorCount=3 -Xmx768m"}
    command = [str(home / "bin/kc.sh"), "start-dev", "--import-realm", f"--http-host={HOST}",
               f"--http-port={port}", f"--hostname={base}", "--cache=local"]
    server = subprocess.Popen(command, cwd=work, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        deadline = time.monotonic() + 180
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
        packet = {"issuer": metadata["issuer"], "jwks": request(port, protocol + "/certs"),
                  "orders": request(port, protocol + "/token", web)["access_token"],
                  "other": request(port, protocol + "/token", other)["access_token"]}
        subprocess.run(["dotnet", f"bin/Release/net10.0/{assembly}.dll", "--keycloak"],
                       input=json.dumps(packet), text=True, check=True, timeout=45)
    finally:
        server.terminate()
        try:
            server.wait(timeout=15)
        except subprocess.TimeoutExpired:
            server.kill()
            server.wait()


def main(setup=configure, assembly="Iam01"):
    os.umask(0o077)
    with tempfile.TemporaryDirectory() as temp:
        work = Path(temp).resolve()
        archive = work / "server.tar.gz"
        if len(sys.argv) == 2:
            shutil.copyfile(sys.argv[1], archive)
        else:
            url = f"https://github.com/keycloak/keycloak/releases/download/{VERSION}/keycloak-{VERSION}.tar.gz"
            subprocess.run(["curl", "-fsSL", "--retry", "2", "--max-time", "240", url, "-o", archive], check=True)
        with archive.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != SHA256:
                raise ValueError("Unexpected Keycloak distribution digest")
        with tarfile.open(archive) as tar:
            tar.extractall(work, filter="data")
        verify(work / f"keycloak-{VERSION}", work, setup, assembly)


if __name__ == "__main__":
    main()

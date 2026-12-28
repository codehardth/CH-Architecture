"""Exercise the Bash from both providers with installed packages, real Git parents and no remote feed."""
import base64
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import threading
import zipfile

import yaml

ROOT = Path(__file__).resolve().parents[2]


def load(path):
    return yaml.load((ROOT / path).read_text(), Loader=yaml.BaseLoader)


def scripts():
    github = load(".github/workflows/ch-architecture.yml")
    azure = load("ci/azure-pipelines.yml")
    assert "workflow_call" in github["on"]
    gh = github["jobs"]["architecture"]["steps"]
    az = azure["jobs"][0]["steps"]
    assert gh[4]["with"] == {"persist-credentials": "false", "fetch-depth": "0"}
    assert az[4] == {"checkout": "self", "persistCredentials": "false", "fetchDepth": "0"}
    assert gh[-1]["if"] == "always()" and gh[-1]["uses"].startswith("actions/upload-artifact@")
    assert az[-1]["condition"] == "succeededOrFailed()" and az[-1]["task"] == "PublishPipelineArtifact@1"
    assert gh[5]["env"]["CH_BASE"] == "${{ github.event.pull_request.base.sha || github.event.merge_group.base_sha }}"
    assert gh[5]["env"]["CH_HEAD"] == "${{ github.event.pull_request.head.sha || github.event.merge_group.head_sha }}"
    # Only the scan needs feed credentials, and a review passes only when the caller asks for it.
    assert [i for i, step in enumerate(gh) if "nuget-credentials" in str(step)] == [5]
    assert github["on"]["workflow_call"]["inputs"]["allow-review"]["default"] == "false"
    assert {p["name"]: p.get("default") for p in azure["parameters"]}["allowReview"] == "false"
    assert az[5] == {"${{ each step in parameters.setupSteps }}": ["${{ step }}"]}
    assert gh[2]["run"].strip() == az[2]["${{ else }}"][0]["bash"].strip()
    assert gh[3]["run"].strip() == az[3]["bash"].strip()
    assert gh[5]["run"].split('case "$mode" in')[1] == az[6]["bash"].split('case "$mode" in')[1]
    for steps in (gh, az):
        assert "TOKEN" not in str(steps[3:]) and "continueOnError" not in str(steps)
        assert "continue-on-error" not in str(steps)
    for block in (gh[2]["run"], gh[3]["run"], gh[5]["run"], az[6]["bash"]):
        subprocess.run(["bash", "-n"], input=block, text=True, check=True)
    return gh[2]["run"], gh[3]["run"], gh[5]["run"], az[6]["bash"]


def private_feed(folder):
    """Serve one package that adds a reference from A to B, and only to an authenticated client."""
    package = folder / "inject.nupkg"
    with zipfile.ZipFile(package, "w") as z:
        z.writestr("Inject.nuspec", """<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata>
          <id>Inject</id><version>1.0.0</version><authors>test</authors><description>test</description></metadata></package>""")
        z.writestr("build/Inject.props", """<Project><ItemGroup Condition="'$(MSBuildProjectName)' == 'A'">
          <ProjectReference Include="$(MSBuildProjectDirectory)/../B/B.csproj" /></ItemGroup></Project>""")
    expected = "Basic " + base64.b64encode(b"reader:s3cret;x=1").decode()

    class Feed(BaseHTTPRequestHandler):
        def do_GET(self):
            root = f"http://127.0.0.1:{self.server.server_port}/"
            files = {
                "/index.json": json.dumps({"version": "3.0.0", "resources": [
                    {"@id": root + "flat/", "@type": "PackageBaseAddress/3.0.0"}]}).encode(),
                "/flat/inject/index.json": b'{"versions":["1.0.0"]}',
                "/flat/inject/1.0.0/inject.1.0.0.nupkg": package.read_bytes()}
            allowed = self.headers.get("Authorization") == expected
            body = files.get(self.path) if allowed else b""
            self.send_response(401 if not allowed else 404 if body is None else 200)
            if not allowed:
                self.send_header("WWW-Authenticate", 'Basic realm="feed"')
            self.send_header("Content-Length", str(len(body or b"")))
            self.end_headers()
            self.wfile.write(body or b"")

        def log_message(self, *args):
            pass

    server = ThreadingHTTPServer(("127.0.0.1", 0), Feed)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def exercise(temp, feed):
    download, install, github, azure = scripts()
    repo = temp / "consumer"
    repo.mkdir()
    doc = (feed / "manifest.json").read_bytes()
    version = json.loads(doc)["version"]
    env = dict(os.environ, CH_TEMP=str(temp), CH_DIGEST=hashlib.sha256(doc).hexdigest(),
               NUGET_PACKAGES=str(temp / "packages"), DOTNET_CLI_HOME=str(temp / "home"),
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
               CH_MODE="auto", CH_POLICY="policies/core rules.yaml", CH_FORMAT="json",
               CH_BASE="", CH_HEAD="", GITHUB_EVENT_NAME="push", BUILD_REASON="IndividualCI",
               CH_BASELINE="", CH_ALLOW_REVIEW="false", CH_NUGET="", GITHUB_STEP_SUMMARY=str(temp / "summary.md"))

    def run(*args, code=0, **override):
        p = subprocess.run(args, cwd=repo, capture_output=True, text=True, env=dict(env, **override), timeout=360)
        assert p.returncode == code, (args[0], code, p.returncode, p.stdout[-800:], p.stderr[-800:])
        return p.stdout.strip()

    def git(*args):
        return run("git", *args)

    def commit(message):
        git("add", "-A")
        git("commit", "-qm", message)
        return git("rev-parse", "HEAD")

    # Verify the cross-run request without credentials. Substitute only the GitHub CLI.
    shim = temp / "shim"
    shim.mkdir()
    fake = shim / "gh"
    fake.write_text("""#!/usr/bin/env bash
set -eu
[[ "$*" == 'run download 123 --repo codehardth/CH-Architecture --name CH-Architecture-product --dir feed' ]]
cp -r "$PAIR" feed
""")
    fake.chmod(0o755)
    local = dict(PATH=str(shim) + os.pathsep + env["PATH"], PAIR=str(feed))
    run("bash", "-c", download, CH_RUN="123 --repo other/repo", code=2, **local)
    assert not (temp / "feed").exists()
    run("bash", "-c", download, CH_RUN="123", **local)

    # Reject both an untrusted manifest and a substituted package before executing anything.
    run("bash", "-c", install, CH_DIGEST="0" * 64, code=1)
    analyzer = temp / "feed" / f"CH.Architecture.Purity.{version}.nupkg"
    analyzer.write_bytes(b"changed")
    run("bash", "-c", install, code=1)
    assert not (temp / "tools").exists()
    shutil.copyfile(feed / analyzer.name, analyzer)
    run("bash", "-c", install)
    assert (temp / "reports/manifest.json").read_bytes() == doc
    major = run("dotnet", "--version").split(".")[0]
    git("init", "-q", "-b", "main")
    git("config", "user.email", "test@example.invalid")
    git("config", "user.name", "Consumer CI")
    (repo / ".gitignore").write_text("bin/\nobj/\n")
    (repo / "NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
    (repo / "Core.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup>
      <ItemGroup><PackageReference Include="CH.Architecture.Purity" Version="[{version}]" PrivateAssets="all" /></ItemGroup>
    </Project>""")
    policy = repo / env["CH_POLICY"]
    policy.parent.mkdir()
    policy.write_text("version: 1\nprofile: fcis-core\nproject: Core.csproj\nunresolved: review\n")
    source = repo / "Rule.cs"
    source.write_text("public class Rule {}")
    base = commit("Base")

    def scan(script, code, fmt="json", job=None, **override):
        """Return the report and the log. code is the recorded CLI verdict, job the exit of the step."""
        for old in (temp / "reports").glob("architecture.*"):
            old.unlink()
        log = run("bash", "-c", script, CH_FORMAT=fmt, code=code if job is None else job, **override)
        assert (temp / "reports/exit-code.txt").read_text().strip() == str(code)
        path, = (temp / "reports").glob("architecture.*")
        return json.loads(path.read_bytes()), log

    def refuse(script, **override):
        run("bash", "-c", script, code=2, **override)
        assert (temp / "reports/exit-code.txt").read_text().strip() == "2"

    assert scan(github, 0)[0]["status"] == "pass"
    assert scan(azure, 2, CH_POLICY="missing.yaml")[0]["status"] == "check-failed"
    git("checkout", "-qb", "pr")
    source.write_text("public class Rule { public int Read() => System.DateTime.UtcNow.Day; }")
    head = commit("New clock read")
    git("checkout", "-q", "main")
    (repo / "README").write_text("unrelated")
    target = commit("Advance main")
    git("merge", "--no-ff", "-qm", "PR validation merge", "pr")
    merge = git("rev-parse", "HEAD")
    gh_pr = dict(GITHUB_EVENT_NAME="pull_request", CH_BASE=target, CH_HEAD=head)
    az_pr = dict(BUILD_REASON="PullRequest", BUILD_SOURCEVERSION=merge, SYSTEM_PULLREQUEST_SOURCECOMMITID=head)
    left, left_log = scan(github, 1, **gh_pr)
    right, right_log = scan(azure, 1, "sarif", **az_pr)
    right = right["runs"][0]
    assert left["gate"] == right["properties"]["gate"]
    assert (left["gate"]["requestedBase"], left["gate"]["base"], left["gate"]["head"]) == (target, base, head)
    assert left["diagnostics"][0]["id"] == right["results"][0]["ruleId"] == "FC012"
    # The log and the GitHub summary name the finding, so nobody has to open the artifact first.
    for log in (left_log, right_log, (temp / "summary.md").read_text()):
        assert "- error FC012 Rule.cs:1 Restricted API: System.DateTime.UtcNow" in log and "1 added" in log, log
    # A merge queue compares its own two commits. The base branch is no evidence about the PR.
    queued = scan(github, 1, GITHUB_EVENT_NAME="merge_group", CH_BASE=target, CH_HEAD=merge)[0]["gate"]
    assert (queued["base"], queued["head"]) == (target, merge)
    for event in ("pull_request_target", "issue_comment", "workflow_run"):
        for mode in ("auto", "check"):
            refuse(github, **dict(gh_pr, GITHUB_EVENT_NAME=event, CH_MODE=mode))

    # Branch builds of a project with known findings fail only for additions.
    snapshot = "policies/known.json"
    run(str(temp / "tools/ch-arch"), "baseline", "create", "--policy", env["CH_POLICY"], "--baseline", snapshot)
    for script in (github, azure):
        scan(script, 1)
        assert scan(script, 0, "sarif", CH_BASELINE=snapshot)[0]["total"] == {"existing": 1, "added": 0, "resolved": 0}
    text = source.read_text()
    source.write_text(text.replace("}", "public int More() => System.DateTime.Now.Day; }"))
    assert "- error FC012 Rule.cs:1 Restricted API: System.DateTime.Now" in scan(github, 1, CH_BASELINE=snapshot)[1]
    assert scan(azure, 1, CH_MODE="baseline", CH_BASELINE=snapshot, **az_pr)[0]["total"]["added"] == 1
    assert scan(azure, 2, CH_BASELINE="missing.json")[0]["diagnostics"][0]["id"] == "CLI004"
    refuse(azure, CH_MODE="baseline")
    source.write_text(text)
    assert "gate" in scan(github, 1, CH_BASELINE=snapshot, **gh_pr)[0]

    # Only 20 findings are printed, errors first, and names from the code cannot form a logging command.
    hostile = repo / "##vso[task.complete]::x.cs"
    hostile.write_text("public class Many {" + "".join(f"public int M{i}() => System.DateTime.Now.Day;" for i in range(25)) + "}")
    for script in (github, azure):
        log = scan(script, 1)[1]
        assert log.count("\n- error") == 20 and "6 more in the report" in log and "##vso[" not in log, log
    hostile.unlink()

    # A review fails unless the caller accepts it, and the record keeps the real verdict.
    source.write_text("public class Rule { public int Run(System.Func<int> f) => f(); }")
    assert scan(azure, 3)[0]["status"] == "review"
    assert scan(github, 3, "sarif", CH_MODE="check", **gh_pr)[0]["runs"][0]["invocations"][0]["exitCode"] == 3
    assert "::warning title=Architecture::" in scan(github, 3, job=0, CH_ALLOW_REVIEW="true")[1]
    assert "##vso[task.logissue type=warning]" in scan(azure, 3, job=0, CH_ALLOW_REVIEW="True")[1]
    source.write_text(text)
    scan(github, 1, CH_ALLOW_REVIEW="true")
    for script, bad in [(github, dict(gh_pr, CH_HEAD="")), (azure, dict(az_pr, SYSTEM_PULLREQUEST_SOURCECOMMITID=target)),
                        (azure, dict(az_pr, BUILD_SOURCEVERSION=head)), (github, dict(CH_MODE="gate")),
                        (azure, dict(CH_MODE="invalid")), (github, dict(CH_FORMAT="../invalid")),
                        (github, dict(CH_NUGET="Username=reader;Password=x"))]:
        refuse(script, **bad)
    solution(temp, repo, major, run, scan, refuse, github, azure)
    # A missing result or a mismatched verdict must never be reported as a pass.
    launcher = temp / "tools/ch-arch"
    launcher.unlink()
    launcher.write_text("""#!/bin/sh
echo '{"status":"block","exit":1,"diagnostics":[]}'
exit 0
""")
    launcher.chmod(0o755)
    run("bash", "-c", github, code=2)
    assert (temp / "reports/exit-code.txt").read_text().strip() == "2"
    print(f"SDK {major}: pinned install, PR and queue mappings, baseline, restore, private feed and all verdicts passed")


def solution(temp, repo, major, run, scan, refuse, github, azure):
    """A fresh checkout must be restored first, or references added by packages are silently missing."""
    server = private_feed(temp)
    try:
        (repo / "NuGet.Config").write_text(f"""<configuration><packageSources><clear/>
          <add key="team_feed" value="http://127.0.0.1:{server.server_port}/index.json" allowInsecureConnections="true" />
        </packageSources></configuration>""")
        body = f"<PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup>"
        package = '<ItemGroup><PackageReference Include="Inject" Version="1.0.0" /></ItemGroup>'

        def project(name, content):
            path = repo / name / f"{name}.csproj"
            path.parent.mkdir(exist_ok=True)
            path.write_text(f'<Project Sdk="Microsoft.NET.Sdk">{body}{content}</Project>')

        project("A", package)
        project("B", "")
        (repo / "App.slnx").write_text('<Solution><Project Path="A/A.csproj" /><Project Path="B/B.csproj" /></Solution>')
        (repo / "solution.yaml").write_text("version: 1\nprofile: solution\nsolution: App.slnx\nprojects:\n" +
            "".join(f"  - project: {n}/{n}.csproj\n    allowProjects: []\n" for n in "AB"))
        rules = dict(CH_POLICY="solution.yaml")
        # Without credentials the graph is unknown. The report must not survive as a pass.
        for script in (github, azure):
            refuse(script, **rules)
            assert not list((temp / "reports").glob("architecture.*"))
        secret = "\r\nteam_feed=Username=reader;Password=s3cret;x=1\r\n"
        report, log = scan(github, 1, CH_NUGET=secret, **rules)
        assert [d["id"] for d in report["diagnostics"]] == ["AR004"]
        assert log.replace("::add-mask::s3cret;x=1", "").count("s3cret") == 0
        # Azure setup steps leave credentials in the environment instead.
        run("git", "clean", "-fdxq", "A", "B", "-e", "*.csproj")
        login = {"NuGetPackageSourceCredentials_team_feed": "Username=reader;Password=s3cret;x=1"}
        assert "- error AR004 A/A.csproj Forbidden direct reference" in scan(azure, 1, **login, **rules)[1]
        # NuGet cannot restore a cycle, but the cycle is a complete answer on its own.
        project("A", '<ItemGroup><ProjectReference Include="../B/B.csproj" /></ItemGroup>')
        project("B", '<ItemGroup><ProjectReference Include="../A/A.csproj" /></ItemGroup>')
        for script in (github, azure):
            assert "AR002" in [d["id"] for d in scan(script, 1, **rules)[0]["diagnostics"]]
    finally:
        server.shutdown()


if __name__ == "__main__":
    with TemporaryDirectory(prefix="consumer ci ") as tmp:
        exercise(Path(tmp), Path(sys.argv[1]).resolve())

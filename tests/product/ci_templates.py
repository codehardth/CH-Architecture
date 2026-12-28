"""Exercise the Bash from both providers with installed packages, real Git parents and no remote feed."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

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
    assert gh[5]["env"]["CH_BASE"] == "${{ github.event.pull_request.base.sha }}"
    assert gh[5]["env"]["CH_HEAD"] == "${{ github.event.pull_request.head.sha }}"
    assert gh[2]["run"].strip() == az[2]["${{ else }}"][0]["bash"].strip()
    assert gh[3]["run"].strip() == az[3]["bash"].strip()
    assert gh[5]["run"].split('case "$mode" in')[1] == az[5]["bash"].split('case "$mode" in')[1]
    for steps in (gh, az):
        assert "TOKEN" not in str(steps[3:]) and "continueOnError" not in str(steps)
        assert "continue-on-error" not in str(steps)
    for block in (gh[2]["run"], gh[3]["run"], gh[5]["run"], az[5]["bash"]):
        subprocess.run(["bash", "-n"], input=block, text=True, check=True)
    return gh[2]["run"], gh[3]["run"], gh[5]["run"], az[5]["bash"]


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
               CH_BASE="", CH_HEAD="", GITHUB_EVENT_NAME="push", BUILD_REASON="IndividualCI")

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

    def scan(script, code, fmt="json", **override):
        path = temp / "reports" / ("architecture." + fmt)
        path.unlink(missing_ok=True)
        run("bash", "-c", script, CH_FORMAT=fmt, code=code, **override)
        assert (temp / "reports/exit-code.txt").read_text().strip() == str(code)
        return json.loads(path.read_bytes())

    assert scan(github, 0)["status"] == "pass"
    assert scan(azure, 2, CH_POLICY="missing.yaml")["status"] == "check-failed"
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
    left = scan(github, 1, **gh_pr)
    right = scan(azure, 1, "sarif", **az_pr)["runs"][0]
    assert left["gate"] == right["properties"]["gate"]
    assert (left["gate"]["requestedBase"], left["gate"]["base"], left["gate"]["head"]) == (target, base, head)
    assert left["diagnostics"][0]["id"] == right["results"][0]["ruleId"] == "FC012"
    source.write_text("public class Rule { public int Run(System.Func<int> f) => f(); }")
    assert scan(azure, 3)["status"] == "review"
    assert scan(github, 3, "sarif", CH_MODE="check", **gh_pr)["runs"][0]["invocations"][0]["exitCode"] == 3
    for script, bad in [(github, dict(gh_pr, CH_HEAD="")), (azure, dict(az_pr, SYSTEM_PULLREQUEST_SOURCECOMMITID=target)),
                        (azure, dict(az_pr, BUILD_SOURCEVERSION=head)), (github, dict(CH_MODE="gate")),
                        (azure, dict(CH_MODE="invalid")), (github, dict(CH_FORMAT="../invalid"))]:
        run("bash", "-c", script, code=2, **bad)
        assert (temp / "reports/exit-code.txt").read_text().strip() == "2"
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
    print(f"SDK {major}: pinned install, both PR mappings, check, JSON, SARIF and all four verdicts passed")


if __name__ == "__main__":
    with TemporaryDirectory(prefix="consumer ci ") as tmp:
        exercise(Path(tmp), Path(sys.argv[1]).resolve())

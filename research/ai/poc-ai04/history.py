"""Build an isolated first-parent Git fixture. Read candidate blobs as data only."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent
PROJECT = "Shop.Core.csproj"
LEDGER = "approvals.json"
COMMON = '<ProjectReference Include="Shared.csproj"/>'
PACKAGE = '<PackageReference Include="Npgsql" Version="10.0.3"/>'
INFRA = '<ProjectReference Include="Infrastructure.csproj"/>'
CONDITIONAL = '<PackageReference Include="Npgsql" Version="10.0.3" Condition="true"/>'
# Label, XML additions, IAM09 profile, proposed policy edit.
STEPS = [
    ("Trusted", "", "read", False),
    ("Accepted", PACKAGE, "group", False),
    ("Reorder", PACKAGE, "both", False),
    ("Expiry", PACKAGE, "both", False),
    ("Self approval", PACKAGE + INFRA, "read", True),
    ("Capture gap", None, None, False),
    ("Conditional", CONDITIONAL + INFRA, "read", False),
    ("Cleanup", "", "read", False),
    ("Reintroduced", PACKAGE, "group", False),
    ("Version change", PACKAGE.replace("10.0.3", "10.0.4"), "read", False),
    ("Fixed", "", "read", False),
    ("Policy edit only", "", "read", True),
    ("Verified", "", "read", False),
]


def dependencies(raw):
    if not raw or "<!" in raw:
        return [], False
    try:
        root = ET.fromstring(raw)
    except ET.ParseError:
        return [], False
    if root.tag != "Project" or root.attrib:
        return [], False
    facts = []
    complete = True
    for group in root:
        if group.tag != "ItemGroup" or group.attrib:
            complete = False
            continue
        for node in group:
            name = node.get("Include", "")
            if len(node) or not re.fullmatch(r"[A-Za-z0-9_.-]+", name):
                complete = False
            elif node.tag == "ProjectReference" and set(node.attrib) == {"Include"} and name.endswith(".csproj"):
                facts.append([node.tag, name])
            elif (node.tag == "PackageReference" and set(node.attrib) == {"Include", "Version"}
                  and re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", node.attrib["Version"])):
                facts.append([node.tag, name.lower() + "@" + node.attrib["Version"]])
            else:
                complete = False
    return sorted(facts), complete


def capture(repo):
    env = dict(PATH=os.environ["PATH"], HOME=str(repo), GIT_CONFIG_NOSYSTEM="1",
               GIT_CONFIG_GLOBAL=os.devnull, GIT_AUTHOR_NAME="Fixture", GIT_COMMITTER_NAME="Fixture",
               GIT_AUTHOR_EMAIL="study@example.invalid", GIT_COMMITTER_EMAIL="study@example.invalid")

    def git(*args):
        return subprocess.check_output(["git", *args], cwd=repo, env=env, text=True)

    git("init", "-q", "--object-format=sha1", "-b", "fixture")
    trusted = (ROOT / LEDGER).read_text()
    for day, (label, refs, profile, edit) in enumerate(STEPS, 1):
        env["GIT_AUTHOR_DATE"] = env["GIT_COMMITTER_DATE"] = f"2027-03-{day:02d}T00:00:00Z"
        if refs is None:
            xml = "<Project>"
        else:
            items = refs + COMMON if label in ("Reorder", "Expiry") else COMMON + refs
            xml = "<Project><ItemGroup>" + items + "</ItemGroup></Project>"
        (repo / PROJECT).write_text(xml)
        (repo / LEDGER).write_text(trusted.replace('"through": 4', '"through": 99') if edit else trusted)
        (repo / "profile").write_text(profile or "")
        git("add", PROJECT, LEDGER, "profile")
        git("commit", "-q", "--allow-empty", "-m", label)

    revisions = git("rev-list", "--reverse", "--first-parent", "HEAD").splitlines()
    if len(revisions) != len(STEPS):
        raise ValueError("Unexpected history length")
    grants = json.loads((ROOT / "../../iam/poc-iam09/results/grants.json").read_text())
    lookup = {row["name"]: row["grants"]["permissions"] for row in grants if row["grants"]["accepted"]}
    baseline = git("cat-file", "blob", revisions[0] + ":" + LEDGER)
    if baseline != trusted:
        raise ValueError("Changed trusted ledger")
    frames = []
    for day, sha in enumerate(revisions, 1):
        def blob(name):
            return git("cat-file", "blob", sha + ":" + name)
        refs, complete = dependencies(blob(PROJECT))
        profile = blob("profile")
        frames.append(dict(sha=sha, parent=git("show", "-s", "--format=%P", sha).strip(), day=day,
                           label=git("show", "-s", "--format=%s", sha).strip(),
                           edited=blob(LEDGER) != baseline, refs=refs, complete=complete,
                           profile=profile, grants=lookup[profile] if profile else None))
    return frames


def verify_extractor():
    """An unsupported form must lower coverage. It must never look like a dependency that was removed."""
    def project(items, open_tag="<ItemGroup>", root="<Project>"):
        return root + open_tag + items + "</ItemGroup></Project>"
    package = ["PackageReference", "npgsql@10.0.3"]
    partial = {
        "empty": "", "malformed": "<Project>", "other root": "<Projects/>",
        "comment": project("<!-- " + PACKAGE + " -->"),
        "entity": '<!DOCTYPE Project [<!ENTITY v "10.0.3">]>' + project(PACKAGE),
        "SDK attribute": project(PACKAGE, root='<Project Sdk="Microsoft.NET.Sdk">'),
        "conditional group": project(PACKAGE, '<ItemGroup Condition="false">'),
        "import": "<Project><Import Project=\"extra.props\"/><ItemGroup>" + PACKAGE + "</ItemGroup></Project>",
        "child element": project('<PackageReference Include="Npgsql" Version="10.0.3"><PrivateAssets/></PackageReference>'),
        "conditional project": project('<ProjectReference Include="A.csproj" Condition="false"/>'),
        "floating version": project(PACKAGE.replace("10.0.3", "10.*")),
        "property version": project(PACKAGE.replace("10.0.3", "$(Npgsql)")),
        "missing version": project('<PackageReference Include="Npgsql"/>'),
        "item list": project('<ProjectReference Include="A.csproj;B.csproj"/>'),
        "update": project('<PackageReference Update="Npgsql" Version="10.0.3"/>'),
        "other item": project('<Reference Include="Legacy"/>'),
    }
    for name, raw in partial.items():
        if dependencies(raw)[1]:
            raise ValueError("Unsupported project reported as complete: " + name)
    if (dependencies(project(PACKAGE + COMMON)) != ([package, ["ProjectReference", "Shared.csproj"]], True)
            or dependencies(project(PACKAGE + CONDITIONAL)) != ([package], False)
            or dependencies("<Project/>") != ([], True)):
        raise ValueError("Unexpected dependencies")
    print(f"AI04 verified {len(partial) + 3} project forms")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--write", action="store_true")
    args = parser.parse_args()
    verify_extractor()
    with tempfile.TemporaryDirectory() as tmp:
        data = capture(Path(tmp))
    subprocess.run(["dotnet", "bin/Release/net10.0/Ai04.dll", "--write" if args.write else "--check"],
                   input=json.dumps(data), cwd=ROOT, check=True, text=True)

"""Fetch pinned upstream files and apply build-only adapters. No shell execution."""

from pathlib import Path
import hashlib, io, os, shutil, tarfile, urllib.request

os.chdir(Path(__file__).resolve().parent)
sources = [
    (
        "Y",
        "ymassad/PurityAnalyzer",
        "146e07b63057378bb2d7b23dd9e1d1044ab89099",
        "bfbfe5f706f412eb0bccc553151e0796ea3798ab183c54ac678e1e3e3198cd11",
        "PurityAnalyzer/",
    ),
    (
        "R",
        "ralphpw/Purity.Analyzer",
        "8c2ba3a5433ddcdbdfa90744b040dc540c318393",
        "a23c34ca4099f6ddd7695aa38e7a91ec3e23e2a193a781fa98c61486301b799c",
        "src/Purity.Analyzer.Roslyn/",
    ),
]
cache = Path(".work")
cache.mkdir(exist_ok=True)
for key, repo, sha, digest, sub in sources:
    arch = cache / (sha + ".tar.gz")
    if not arch.exists():
        with urllib.request.urlopen(
            f"https://codeload.github.com/{repo}/tar.gz/{sha}", timeout=60
        ) as r:
            data = r.read()
    else:
        data = arch.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        raise RuntimeError(
            "Archive checksum mismatch. Review the pinned source before continuing."
        )
    arch.write_bytes(data)
    dest = Path("src") / key
    if dest.exists():
        raise FileExistsError(
            f"{dest} exists. Use a clean checkout or reuse already prepared sources."
        )
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as tar:
        for m in tar:
            rel = m.name.partition("/")[2]
            if not m.isfile() or ".." in Path(rel).parts or Path(rel).is_absolute():
                continue
            if rel == "LICENSE":
                target = dest / "LICENSE"
            elif rel == "src/Purity.Analyzer.Attributes/EnforcedPureAttribute.cs":
                target = dest / "EnforcedPureAttribute.cs.txt"
            elif rel.startswith(sub) and rel.endswith((".cs", ".txt", ".csv", ".resx")):
                target = dest / rel[len(sub) :]
            else:
                continue
            if not target.resolve().is_relative_to(dest.resolve()):
                raise ValueError(rel)
            target.parent.mkdir(parents=True, exist_ok=True)
            b = tar.extractfile(m).read()
            if rel.endswith("/ImpuritiesFinder.cs"):
                b = b.replace(b"using Microsoft.CodeAnalysis.FindSymbols;\n", b"")
            target.write_bytes(b)
    for proj in (Path("adapters") / key).glob("*.csproj"):
        shutil.copy(proj, dest)
    print("Prepared", repo, sha)

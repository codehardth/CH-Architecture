"""Build the real candidate with CH.Purity and challenge the same build with injected code."""

import argparse
import re
import subprocess
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent


def check(source=None, diagnostic=None, allow_clean=False):
    with tempfile.TemporaryDirectory() as tmp:
        cmd = ["dotnet", "build", "Core", "-c", "Release", "-m:1", "--no-incremental"]
        if source:
            file = Path(tmp) / "Canary.cs"
            file.write_text(
                "public static class Canary { public static " + source + " }\n"
            )
            cmd.append(f"-p:CanaryFile={file}")
        run = subprocess.run(
            cmd,
            cwd=HERE,
            text=True,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            timeout=120,
        )
        errors = [
            line for line in run.stdout.splitlines() if re.search(r": error ", line)
        ]
        if allow_clean and run.returncode == 0:
            diagnostic = None
        if diagnostic:
            expected = rf"Canary\.cs\(\d+,\d+\): error {diagnostic}:"
            ok = (
                run.returncode != 0
                and errors
                and all(re.search(expected, line) for line in errors)
            )
        else:
            ok = run.returncode == 0
        if not ok:
            raise RuntimeError(run.stdout)
        print(source or "Core", "=>", diagnostic or "clean", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--project-root",
        type=Path,
        default=HERE,
        help="Directory containing Core/Core.csproj",
    )
    HERE = parser.parse_args().project_root.resolve()
    check()
    check("DateTime Read() => DateTime.UtcNow;", "FC012")
    check("int Invoke(Func<int> callback) => callback();", "FC012U")
    # A future analyzer may learn that array length is safe.
    check("int Size(int[] values) => values.Length;", "FC012U", allow_clean=True)
    check()

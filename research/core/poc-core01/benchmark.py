"""Linux only. Record paired wall times and sampled per-process peak RSS."""

from contextlib import ExitStack
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import platform
import statistics
import subprocess
import time

from suite import HERE, PROGRAMS, PUBLISH, batch, cases, publish, require, wire

ROUNDS = 30
WARMUP = 8


def paired(action):
    raw = {lang: [] for lang in PROGRAMS}
    for i in range(ROUNDS):
        for lang in list(PROGRAMS)[:: 1 if i % 2 == 0 else -1]:
            raw[lang].append(round(action(lang) / 1e6, 4))
    return {
        k: dict(
            medianMs=round(statistics.median(v), 4),
            p95Ms=sorted(v)[math.ceil(0.95 * len(v)) - 1],
            samplesMs=v,
        )
        for k, v in raw.items()
    }


def cold(first):
    data = wire(first[1])

    def once(lang):
        start = time.perf_counter_ns()
        result = subprocess.run(
            PROGRAMS[lang], input=data, stdout=subprocess.PIPE, timeout=20
        )
        elapsed = time.perf_counter_ns() - start
        require(result.returncode == 0 and result.stdout == b"pass/0\n", lang)
        return elapsed

    return paired(once)


def warm(items):
    data, expected = batch(items)
    with ExitStack() as stack:
        workers = {
            k: stack.enter_context(
                subprocess.Popen(
                    cmd + ["--batch"], stdin=subprocess.PIPE, stdout=subprocess.PIPE
                )
            )
            for k, cmd in PROGRAMS.items()
        }

        def run(lang):
            worker = workers[lang]
            start = time.perf_counter_ns()
            worker.stdin.write(data)
            worker.stdin.flush()
            result = worker.stdout.readline()
            elapsed = time.perf_counter_ns() - start
            require(result == expected, lang)
            return elapsed

        for _ in range(WARMUP):
            for lang in PROGRAMS:
                run(lang)
        results = paired(run)
        for lang, worker in workers.items():
            status = Path(f"/proc/{worker.pid}/status").read_text().splitlines()
            results[lang]["peakKiB"] = next(
                int(line.split()[1]) for line in status if line.startswith("VmHWM:")
            )
            worker.stdin.close()
            require(worker.wait(timeout=10) == 0, lang)
        return dict(
            cases=len(items),
            inputBytes=len(data),
            inputSha256=sha256(data).hexdigest(),
            results=results,
        )


def measure():
    os.chdir(HERE)
    publish()
    items = list(cases())
    require(
        sha256(batch(items)[0]).hexdigest()
        == json.loads((HERE / "results/correctness.json").read_text())["inputSha256"],
        "suite changed",
    )
    cpu = next(
        (
            l.partition(":")[2].strip()
            for l in Path("/proc/cpuinfo").read_text().splitlines()
            if l.startswith("model name")
        ),
        "unknown",
    )
    report = dict(
        host=dict(
            os=platform.system(),
            architecture=platform.machine(),
            cpu=cpu,
            python=platform.python_version(),
            sdk=subprocess.check_output(["dotnet", "--version"], text=True).strip(),
            runtime=subprocess.check_output(["dotnet", "--list-runtimes"], text=True)
            .split("Microsoft.NETCore.App ")[1]
            .split()[0],
            dotnetProcessorCount=os.getenv("DOTNET_PROCESSOR_COUNT"),
        ),
        rounds=ROUNDS,
        warmup=WARMUP,
        payloadBytes=dict(
            python={"gate.py": (HERE / "gate.py").stat().st_size},
            dotnet={
                p.name: p.stat().st_size
                for p in sorted(PUBLISH.iterdir())
                if p.is_file()
            },
        ),
        coldOne=cold(items[0]),
        warmReplay=warm(items[:26]),
        warmSuite=warm(items),
    )
    (HERE / "results/benchmark.json").write_text(json.dumps(report, indent=2) + "\n")
    for workload in ("coldOne", "warmReplay", "warmSuite"):
        result = report[workload].get("results", report[workload])
        for lang, row in result.items():
            print(workload, lang, row["medianMs"], row["p95Ms"], row.get("peakKiB"))


if __name__ == "__main__":
    measure()

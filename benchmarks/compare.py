"""Check equivalent integer workloads, then time fresh CLI processes in rotating order."""
import argparse
import datetime
import json
import os
from pathlib import Path
import platform
import shutil
import statistics
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parent
TASKS = ("recurrence", "primes", "threshold")
SUFFIX = ".exe" if os.name == "nt" else ""


def reference(task, scale):
    if task == 1:
        return 17 * pow(48271, scale * 500000, 2147483647) % 2147483647
    if task == 2:
        size = scale * 20000 + 1
        sieve = bytearray([1]) * size
        for p in range(2, size):
            if sieve[p]:
                for i in range(p * p, size, p):
                    sieve[i] = 0
        return sum(sieve[2:])
    # Contributions repeat in a finite cycle. Sum full cycles and a prefix.
    seen, sums, state = {}, [0], 17
    while state not in seen:
        seen[state] = len(sums) - 1
        state = (state * 251 + 11) % 65521
        sums.append(sums[-1] + state * (1 if state >= 15000 else -1))
    start = seen[state]
    cycles, rest = divmod(400000 * scale - start, len(sums) - 1 - start)
    return cycles * (sums[-1] - sums[start]) + sums[start + rest]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--compiler", help="Standalone ArcticC x64 compiler. Defaults to arcticc selfhost.")
    parser.add_argument("--gcc", default="gcc")
    parser.add_argument("--go", default="go")
    parser.add_argument("--scale", type=int, default=5, choices=range(1, 10))
    parser.add_argument("--runs", type=int, default=7, choices=range(1, 101))
    parser.add_argument("--out", type=Path, help="New JSON file")
    args = parser.parse_args()
    if args.out and args.out.exists():
        parser.error("Choose a new report file.")
    ac = [args.compiler] if args.compiler else ["arcticc", "selfhost"]
    for tool in (ac[0], args.gcc, args.go):
        if not shutil.which(tool):
            parser.error(f"Cannot find {tool}")
    versions = {"Python": platform.python_version()}
    for name, tool in (("ArcticC", [*ac, "--version"]), ("C", [args.gcc, "--version"]), ("Go", [args.go, "version"])):
        versions[name] = subprocess.check_output(tool, timeout=30, text=True).splitlines()[0]
    report = dict(utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
                  platform=platform.platform(), architecture=platform.machine(),
                  versions=versions, scale=args.scale, runs=args.runs, workloads={})
    with tempfile.TemporaryDirectory() as folder:
        paths = {name: Path(folder) / (name.lower() + "-bench" + SUFFIX) for name in versions if name != "Python"}
        for command in ([*ac, ROOT / "workloads.arcticc", "-o", paths["ArcticC"]],
                        [args.gcc, "-O3", "-std=c11", ROOT / "workloads.c", "-o", paths["C"]],
                        [args.go, "build", "-trimpath", "-o", paths["Go"], ROOT / "workloads.go"]):
            subprocess.run(command, timeout=180, check=True, env={**os.environ, "GOTOOLCHAIN": "local", "GOWORK": "off"})
        commands = {name: [file] for name, file in paths.items()}
        commands["Python"] = [sys.executable, "-I", ROOT / "workloads.py"]
        for task, label in enumerate(TASKS, 1):
            expected = str(reference(task, args.scale)).encode()
            data = f"{task}{args.scale}".encode()
            samples = {key: [] for key in commands}
            names = list(commands)
            for i in range(args.runs + 1):
                for name in names:
                    t0 = time.perf_counter_ns()
                    output = subprocess.check_output(commands[name], input=data, timeout=45)
                    elapsed = time.perf_counter_ns() - t0
                    if output.strip() != expected:
                        raise ValueError(f"{label} {name} produced {output!r}, expected {expected!r}")
                    if i:
                        samples[name].append(elapsed)
                names.append(names.pop(0))
            medians = {k: round(statistics.median(v) / 1e6, 3) for k, v in samples.items()}
            report["workloads"][label] = dict(expected=int(expected), samples_ns=samples, median_ms=medians)
            print(label, "median ms", medians)
    if args.out:
        with args.out.open("x", encoding="utf-8") as file:
            json.dump(report, file, indent=2)
            file.write("\n")


if __name__ == "__main__":
    main()

# Performance lab

The [four programs and runner](https://github.com/zannx/ArcticC/tree/master/benchmarks) compare three integer workloads on a single machine. Each receives the same two bytes on standard input. The first selects a task and the second sets its scale from 1 to 9.

## Repeat the experiment

Use the repository or a complete desktop archive. Install Python 3.10+, Go and GCC. Use an x64 build of ArcticC on Windows or Linux. Run from the folder containing `benchmarks`.

~~~sh
python benchmarks/compare.py --scale 5 --runs 7 --out timings.json
~~~

By default the runner invokes `arcticc selfhost`. Pass `--compiler native/arcticc.exe` on Windows or `--compiler native/arcticc` on Linux to test that standalone compiler directly. Paths to GCC and Go can be supplied with `--gcc` and `--go`. Choose a new output file for every experiment. Temporary executables are removed after the run.

## What is measured

- **Recurrence** advances a sequence of integers modulo 2,147,483,647. The reference uses modular exponentiation.
- **Primes** counts primes by trial division. An independent sieve checks the count.
- **Threshold** adds and subtracts readings according to a cutoff. The reference sums repeated cycles.

Compilation, reference calculations and one warm-up per language and task are excluded. The runner rotates execution order and records elapsed time for a fresh process, including startup, standard input and output. It verifies every answer before saving the report. Raw times are in nanoseconds. Medians are in milliseconds. C uses GCC with `-O3`, Go uses its regular compiler, Python runs in isolated mode, and ArcticC uses its standalone x64 compiler.

## One Windows x64 run

These are medians from seven runs at scale 5 on Windows 11 with ArcticC 2.2.0, GCC 16.1, Go 1.27.5 and CPython 3.14.6. See the [raw samples](../benchmarks/windows-x64.json) for tool versions, inputs and expected results.

| Workload | ArcticC ms | C ms | Go ms | Python ms |
| --- | ---: | ---: | ---: | ---: |
| Recurrence | 26.447 | 19.491 | 21.405 | 216.462 |
| Primes | 20.546 | 14.716 | 19.446 | 98.609 |
| Threshold | 28.973 | 17.520 | 22.166 | 153.482 |

On this machine the compiled programs finished faster than Python on these short tasks. Startup costs and background activity can influence the ranking. The experiment says little about long-running servers, memory use, the interpreter or desktop rendering. CI checks answers at a smaller scale and does not enforce a speed target.

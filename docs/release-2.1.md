# ArcticC 2.1.0

[Download ArcticC 2.1.0 for Windows or Linux](https://github.com/zannx/ArcticC/releases/tag/v2.1.0).
The CLI and IDE require .NET 10. On Windows install the Desktop Runtime
for the IDE. In the Playground you can edit and run examples in the browser.
The compiler, desktop debugger and restricted CLI commands below run locally.

## Run a program with limits

The full CLI on Windows x64 and Linux x64 can run ArcticC source in a
separate, restricted interpreter process. Start with a dedicated project
folder containing only files the program may read. From the package root try

~~~sh
arcticc check --safe Examples/typed.arcticc
arcticc run --safe Examples/typed.arcticc
arcticc run --safe --memory-mb 192 --cpu-seconds 2 --timeout 5 Examples/typed.arcticc
~~~

The example prints `22 C`. In the Windows IDE, open a saved source file
and select **Varni zagon** (the shield) or press **Ctrl+Shift+F5**. The IDE
runs the current buffer with the default limits, read access and no network.
Its root is the open project if the file belongs to it, otherwise the file's
directory. **F5** keeps its existing unrestricted behavior.

| Control | Default | How to change it for one CLI invocation |
| --- | --- | --- |
| Memory | 256 MiB | `--memory-mb 128` to `--memory-mb 1024` |
| Total processor time across threads | 10 seconds | `--cpu-seconds 1` to `--cpu-seconds 300` |
| Elapsed time including input waits | 30 seconds | `--timeout 1` to `--timeout 300` |
| Source and project data | Read inside the selected root | Pass a directory to include its subdirectories or a file to select just its containing directory |
| File writes and directory creation | Denied | `--allow-write` permits changes inside that root |
| Network, including DNS and local servers | Denied | `--allow-network` grants all supported network operations for this run |
| SQLite | Denied | Use an ordinary run only for trusted projects |

`check --safe` resolves imports, checks the program and inspects statically
visible operations without executing the program. It can reject a forbidden
call in an unused function. It cannot predict every computed path or dynamic
call. `run --safe` performs the same checks before starting and checks actual
file and network operations again, including in workers. Pass application
arguments after `--`. Permission flags placed after that separator are data.

Pass a directory containing `main.arcticc` or `src/main.arcticc` when imports
or data live beside `src`. Relative file operations start at the selected
root. Linked paths, special files, hard-linked files, filesystem roots and
Windows UNC paths are rejected. Each source or manifest is limited to 4 MiB,
each data read or write to 16 MiB. A run has 32 MiB of file reads, 32 MiB of
writes and 1,024 write or directory creation operations. The combined output
limit is 1,048,576 UTF-16 code units. The safe CLI filters control characters
except newlines, carriage returns and tabs.

### What these controls protect

The supervisor sets limits before sending the program to the worker. On
Windows it uses a [job object](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects)
for process memory, user CPU time, process count and cleanup. On 64-bit Linux
it sets [RLIMIT_CPU](https://man7.org/linux/man-pages/man2/getrlimit.2.html)
and samples resident memory. Both systems also limit the managed heap to
half the requested budget and poll elapsed time, memory and CPU every 50 ms.
Linux memory usage can exceed the requested budget between samples. Processor
time limits cumulative work, so a busy program may still occupy a core.
The CLI returns 124 if the supervisor stops the worker or it terminates
abnormally, 1 for language or policy errors and 2 for invalid usage or setup.

The [Windows worker](windows-restrictions.md) also uses a restricted token,
low integrity for read-only access and tighter executable loading rules.
Network restrictions on Windows are enforced by ArcticC. Keep the project
tree stable during the run. The [Linux worker](linux-restrictions.md)
pins the project directory and uses `openat2`, Landlock and seccomp where
available. Watch for warnings about reduced protection on older kernels.
These measures reduce the effects of accidents. They do not guarantee
containment of a runtime exploit. Network permission allows a program to
transmit anything it can read. Write permission allows it to replace project
files. Use a disposable virtual machine without private files or credentials
for hostile code.
Ordinary `run`, compiled executables, IDE builds, previews, debugging and
opening a project are outside this mode.

## Choose a compiler

| Task | Command or requirement |
| --- | --- |
| Direct x64 output when supported | `arcticc compile Examples/hello.arcticc --verbose` |
| Reuse unchanged functions and modules | `arcticc compile Examples/typed.arcticc --incremental -o first.exe` |
| Require native x64 code with the full runtime | `arcticc compile Examples/workers.arcticc --backend aot --verbose` |
| Source-level interactive debugging without GCC | `arcticc compile Examples/typed.arcticc --debug -o inspect.exe` |
| GDB debug symbols for an application | `arcticc compile Examples/typed.arcticc --backend gcc --debug -o symbols.exe` |
| Compiled data and local APIs | Use the bundled backend for [SQLite](sqlite.md) and [routed requests](sdk.md#routed-applications-and-json-apis) |
| Freestanding x86 kernels and apps | Automatic builds can use GNU Binutils directly. Install matching `as`, `objcopy` and `ld` on PATH. Explicit `--gcc` still uses GCC. |

The full x64 CLI uses the compact compiler for simple programs when it can
bound intermediate results. For other programs the bundled compiler now
generates machine code ahead of time (AOT). This includes fractional
division, workers, libraries, incremental builds and source debugging.
Generated code branches directly and calls runtime functions for operations
such as arithmetic and indexing. Use `--verbose` to see the selected path.

The x64 runtime reserves 512 KiB for generated code and operands. If a
program exceeds that space or a development runtime lacks the section,
`auto` and `self` can still package register bytecode. `--backend aot`
requires native output and reports an error on overflow. `--backend bytecode`
selects the bytecode runtime explicitly. Both produce a single executable
that runs without the ArcticC CLI or .NET. Compiled release builds include
SQLite. Ordinary interpreted runs still load the system library. Linux
applications using HTTP or crypto need their corresponding system libraries.

The [standalone compiler](../compiler/README.md) under `native/` still implements
a smaller language. Building the C runtime from source, GCC machine-code
builds and some cross-compilation targets still require a C toolchain.

## Debug a compiled program

For the `inspect.exe` build above, in PowerShell set `$env:ARCTICC_DEBUG = '1'`,
run `.\inspect.exe` and then use `Remove-Item Env:ARCTICC_DEBUG`. In a POSIX
shell use `ARCTICC_DEBUG=1 ./inspect.exe`. Without that setting the debug image
runs normally. Release images ignore the switch.

The prompt on standard error accepts `s` to step into a function, `n` to
step over a call, `f` to finish the current function, `c` to continue,
`l` to list current locals and `q` to quit. Use `b 12` to stop at line 12
in any file or `b math.arcticc:12` to select one source file. If filenames
repeat, give a longer unique path as printed by the debugger. You can set
up to 64 breakpoints. Use `b` to list them and `b 0` to clear all.
The debugger follows the main thread and shares
standard input with the program. For editor integration use `arcticc dap`.
In the Windows IDE, **F6** starts [source debugging](ide-source-debug.md)
for an ordinary program and **Ctrl+F6** selects native GDB debugging.
See [incremental builds](incremental.md) for reuse rules.

## Build and verify a release

Follow the [bootstrap and packaging procedure](release-2.0.md#build-and-verify-a-release)
with one change for 2.1. On each host build the runtime with static SQLite.
For example, after bootstrapping into `artifacts/bootstrap` on Windows use

~~~sh
python -B compiler/hosted/build.py --static-sqlite --out artifacts/bootstrap
python -B compiler/hosted/build.py --static-sqlite --verify windows --out artifacts/bootstrap
~~~

On Linux use `python3` and `--verify linux`. An offline build can use a
[verified SQLite archive](sqlite.md) with `--sqlite-archive` in the build
step. The release script checks both static manifests before packaging.

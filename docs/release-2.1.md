# ArcticC 2.1.0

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

These are interpreter restrictions. They depend on the host filesystem
remaining stable during checks and access. They do not isolate mounts, guard
against concurrent path replacement by another program, or contain a runtime
exploit. Network permission allows a program to transmit anything it can
read. Write permission allows it to replace project files. Use a disposable
virtual machine without private files or credentials for hostile code.
Ordinary `run`, compiled executables, IDE builds, previews, debugging and
opening a project are outside this mode.

## Choose a compiler

| Task | Command or requirement |
| --- | --- |
| Direct x64 output when supported | `arcticc compile Examples/hello.arcticc --verbose` |
| Reuse unchanged functions and modules | `arcticc compile Examples/typed.arcticc --incremental -o first.exe` |
| Source-level interactive debugging without GCC | `arcticc compile Examples/typed.arcticc --backend self --debug -o inspect.exe` |
| GDB debug symbols for an application | `arcticc compile Examples/typed.arcticc --debug -o symbols.exe` uses GCC |
| Compiled data and local APIs | Use the bundled backend for [SQLite](sqlite.md) and [routed requests](sdk.md#routed-applications-and-json-apis) |
| Freestanding x86 kernels and apps | Automatic builds can use GNU Binutils directly. Install matching `as`, `objcopy` and `ld` on PATH. Explicit `--gcc` still uses GCC. |

The full CLI now selects direct x64 machine code for more integer expressions
and simple counted loops when it can bound the intermediate results. Use
`--verbose` to check the choice. Complex programs, fractional division,
libraries, incremental builds and the bundled debugger still use register
bytecode with a runtime in one executable. The resulting program runs without
the ArcticC CLI or .NET. SQLite loads the system library. Linux applications
using HTTP or crypto need their corresponding system libraries.

The [standalone compiler](../compiler/README.md) under `native/` still implements
a smaller language. Building the C runtime from source, GCC machine-code
builds and some cross-compilation targets still require a C toolchain.

## Debug a compiled program

For the `inspect.exe` build above, in PowerShell set `$env:ARCTICC_DEBUG = '1'`,
run `.\inspect.exe` and then use `Remove-Item Env:ARCTICC_DEBUG`. In a POSIX
shell use `ARCTICC_DEBUG=1 ./inspect.exe`. Without that setting the debug image
runs normally. Release images ignore the switch.

The prompt on standard error accepts `s` to step to a different source line,
`b 12` to set a single breakpoint on line 12, `b 0` to clear it, `c` to
continue, `l` to list current locals and `q` to quit. The breakpoint uses a
line number across files. The debugger follows the main thread and shares
standard input with the program. For editor integration use `arcticc dap`.
See [incremental builds](incremental.md) for reuse rules and [2.0 packaging
instructions](release-2.0.md) for bootstrap details.

# Linux restrictions for safe runs

The full CLI starts a separate worker for `check --safe` and `run --safe`.
The [safe run options and budgets](release-2.1.md#run-a-program-with-limits)
apply. The following protections take effect before the worker reads the
entry source. They require no administrator privileges or system changes.

## What Linux enforces

- The worker pins the project directory using
  [openat2](https://www.man7.org/linux/man-pages/man2/openat2.2.html).
  File and directory lookups start at that descriptor. The kernel rejects
  symlinks, paths leaving the tree and crossings into nested mounts, including
  bind mounts. The project itself may be on a separate mount. Renaming it
  during execution leaves the worker attached to the original directory.
- Reads first pin the target with `O_PATH`, verify a regular file with one
  link, then open the pinned file through `/proc/self/fd`. Directory listings
  use pinned directories too. Writes stage a new file beside its destination
  and rename it within the same pinned parent. Directory creation uses
  `mkdirat`. These checks also cover imports, manifests and worker tasks.
- [Landlock](https://docs.kernel.org/userspace-api/landlock.html) restricts
  filesystem access independently of the interpreter. It allows project
  reads, with file creation, writes, replacement and directory creation
  enabled only by `run --safe --allow-write`. The host also needs read access
  to the .NET runtime and `/dev/urandom`. Explicit network permission adds
  system name resolution and certificate files. ArcticC code still uses
  project-relative descriptor lookups.
- The worker sets `no_new_privs` and synchronizes a
  [seccomp filter](https://docs.kernel.org/userspace-api/seccomp_filter.html)
  across all its threads. It blocks execution of other programs and
  `io_uring`. It also denies socket creation and network calls unless
  `run --safe --allow-network` was requested.
- Preflight can check code with either permission enabled. The preflight
  worker itself retains read-only project access and the socket restrictions.

## Requirements and limits

Use the Linux x64 CLI on a kernel with `openat2`, seccomp filters, Landlock
ABI 3 or later and a normal procfs mount. The worker prints a warning on
standard error if the kernel lacks a protection. Interpreter checks remain
active. Without `openat2`, use a stable project tree without nested mounts.
If an available protection fails to install, startup stops with an error.

Before Landlock ABI 8, its policy covers the calling thread and threads
subsequently created by it. Existing .NET helper threads may lack this
additional layer. The seccomp filter and the interpreter's descriptor-based
project access still cover ArcticC worker tasks. Landlock leaves existing
open descriptors usable and allows some metadata operations. It cannot
prevent another program from moving or modifying files the worker has
already opened. Keep the chosen project root and its parent directories
under trusted control during startup. Use a disposable virtual machine
without private files or credentials for hostile code.

## Verify the restrictions

From the repository root with .NET 10 SDK and Python, run

```sh
dotnet build ArcticC/ArcticC.csproj -c Release
cli=ArcticC/bin/Release/net10.0/ArcticC.dll
python3 compiler/tests/safe_run.py --cli "$cli"
python3 compiler/tests/linux_restrictions.py --cli "$cli"
```

The Linux suite checks the running worker's thread filters and replaces
the project directory between statements. A separate .NET probe tests
direct filesystem access and TCP/UDP socket creation without relying on
the interpreter. Where `/dev/shm` is a separate mount the probe checks
that a lookup from `/dev` cannot cross into it. No mounts are created.

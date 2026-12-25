# Windows restrictions for safe runs

The full CLI's `check --safe` and `run --safe` commands and the IDE's
**Varni zagon** run the interpreter in a dedicated worker.
[Safe run options and budgets](release-2.1.md#run-a-program-with-limits)
still apply. Ordinary runs, builds, debugging and previews keep their
existing behavior.

## What Windows enforces

- The supervisor uses a [job object](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects)
  to bound memory, processor time and the number of processes.
- Before resolving project files, the worker applies a
  [process image load policy](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-process_mitigation_image_load_policy).
  Windows blocks subsequent executable image loads from remote locations and
  low-integrity files. The standard DLL search order prefers System32.
  This policy lasts until the worker exits, including with `--allow-network`.
- Project resolution and execution use a
  [restricted token](https://learn.microsoft.com/en-us/windows/win32/api/securitybaseapi/nf-securitybaseapi-createrestrictedtoken).
  The Administrators group can only deny access. Windows removes privileges
  except the one that permits directory traversal. The token follows the
  [impersonated .NET execution context](https://learn.microsoft.com/en-us/dotnet/api/system.security.principal.windowsidentity.runimpersonated),
  including ArcticC worker tasks.
- By default the token has [Low integrity](https://learn.microsoft.com/en-us/windows/win32/secauthz/mandatory-integrity-control).
  Windows denies writes to ordinary medium-integrity project and user files
  even if a direct .NET file operation misses an interpreter check.
  `run --safe --allow-write` retains the caller's integrity level so the
  interpreter can make permitted changes within the project. Preflight
  keeps Low integrity even when checking code with `--allow-write`.

If Windows cannot apply the restrictions, the worker reports an error and
stops before executing the program. No installation, administrative rights,
ACL changes or firewall rules are required.

Use a project folder your individual Windows account can read without
administrator access. If Windows grants access only through the
Administrators group, the worker will reject the folder. Copy a trusted
project into your own readable directory before running it there.

## Limits

The interpreter enforces the project boundary and checks every supported
write and network operation. Low integrity alone allows reading many user
files and writing to some low-integrity locations. The image policy does
not block TCP, UDP or DNS. The impersonation token applies to the managed
execution context, while the process retains its original primary token
and already-open handles.
These controls cannot contain arbitrary native code or a compromised runtime.
Use an isolated virtual machine without sensitive files or network access for
hostile code.

## Verify the restrictions

From the repository root on Windows with .NET 10 and Python, run

```powershell
python compiler/tests/windows_restrictions.py
```

This temporary .NET program reads and attempts to modify its own test files
directly, on both the entry thread and a task. It also checks the worker image
policy, restoration after an exception and explicit write permission.
Run `compiler/tests/safe_run.py` with `--cli` and `--ide` pointing at built
binaries to check both interpreter entry points, including loopback HTTP.

# Asynchronous jobs and worker threads

Use `std:async` in hosted command-line programs. Each `spawn` starts a function
on a separate thread and immediately gives the caller a job handle. The caller
can continue computing, check a job, or wait for its result. The interpreter
uses .NET threads. Native executables use Windows threads or POSIX threads.

```arcticc
import "std:async" as tasks;

func square(n: number): number { return n * n; }

a = tasks.spawn("square", 12);
b = tasks.spawn("square", 7);
values = tasks.joinAll([a, b]);
print(values[0], values[1]);
```

This prints `144,49` regardless of which function finished first.
Try `arcticc run Examples/workers.arcticc` for a larger example, or compile
the same file with `arcticc compile Examples/workers.arcticc`.

| Operation | Behavior |
| --- | --- |
| `spawn(functionName, argument)` | Name a previously declared top-level function with exactly one parameter. Returns a positive integer handle. |
| `isDone(job)` | Check completion without blocking or consuming the handle. |
| `waitAnyJob(jobs)` | Poll in input order at approximately 1 ms intervals. Return the first ready index, or -1 for no jobs. Leaves the results available. |
| `join(job)` | Wait for a job, return its value and consume the handle. |
| `joinAll(jobs)` | Join distinct handles in input order and return a list of results. An empty input returns an empty list. |

## Isolation and errors

A worker receives a snapshot of the entry program's currently declared
functions and types. It can call those helpers, use built-ins and create local
collections. It has a private heap and no access to the caller's variables,
module aliases, input or jobs. Inside the worker, `args()` is empty and
`readLine()` returns `null`. Global values needed by the worker must be passed
as its argument. Use a number, string, character, Boolean or `null` for both
the argument and the result. A function without a return value produces
`null`. For deterministic output, print joined results on the main thread.

Up to 32 jobs can be outstanding, including completed jobs with unclaimed
results. Join them before starting another batch. Reusing an old handle
reports an error. On normal exit the program waits for all outstanding jobs.
A nonterminating worker can therefore keep a program alive.

In the interpreter, errors surface at join or while waiting on program exit.
In native programs a runtime error terminates the process immediately, even
if it occurred on another thread. A job that fails can prevent other jobs
from finishing. Avoid depending on the order of effects across threads.

The [timer functions](standard-library.md#timers-and-dates) remain available
independently. `waitAny` accepts timers, and `waitAnyJob` accepts jobs.
Worker jobs are a library API for hosted programs. They are unavailable in
the visual preview and freestanding kernel. A thread per job has overhead.
Batch small items together when the work per item is short.

# ArcticC standard library

Import a module with an alias, for example `import "std:json" as json;`.
The modules below run in the interpreter and in hosted executables unless
otherwise noted. For compiled SQLite and routed HTTP servers, use the bundled
hosted compiler in ArcticC 2.1 on Windows or Linux x64. These two features
are unavailable with `--backend gcc`.

| Module | Operations |
| --- | --- |
| `std:collections` | `set()`, `setAdd(set, key)`, `setHas(set, key)`, `setRemove(set, key)`, `setValues(set)`, `queue()`, `enqueue(queue, value)`, `queueLength(queue)`, `peek(queue)`, `dequeue(queue)`, `tree(value)`, `addChild(parent, child)` |
| `std:io` | `readLine()`, `write(value)`, `writeLine(value)`, `writeError(value)`, `flush()` |
| `std:fs` | `readText(path)`, `writeText(path, text)`, `isFile(path)`, `isDirectory(path)`, `makeDirectory(path)`, `entries(path)`, `currentDirectory()`, `glob(root, pattern)` |
| `std:path` | `join(basePath, part)`, `normalize(path)`, `relative(basePath, path)`, `directoryName(path)`, `fileName(path)`, `extension(path)`, `isAbsolute(path)` |
| `std:diff` | `lines(before, after)` |
| `std:net` | `resolve(host)`, `exchange(host, port, request, timeoutMs)` |
| `std:http` | `get(url, timeoutMs = 5000)`, `post(url, contentType, body, timeoutMs)`, `serveOnce(port, contentType, body, timeoutMs)` |
| `std:json` | `parse(text)`, `tryParse(text)`, `stringify(value)` |
| `std:csv`, `std:xml`, `std:yaml` | `parse(text)`, `stringify(value)` |
| [`std:async`](concurrency.md) | `after(milliseconds)`, `ready(timer)`, `wait(timer)`, `waitAny(timers)`, `spawn(functionName, argument)`, `isDone(job)`, `join(job)`, `waitAnyJob(jobs)`, `joinAll(jobs)` |
| `std:time` | `now()`, `formatIso(milliseconds)`, `parseIso(text)`, `formatOffset(milliseconds, offsetMinutes)`, `formatLocal(milliseconds)` |
| `std:crypto` | `sha256(text)`, `randomHex(byteCount)`, `encrypt(keyHex, plaintext)`, `decrypt(keyHex, sealedHex)` |
| `std:test` | `require(condition, message)`, `equal(actual, expected)` |
| `std:log` | `info(message)`, `warn(message)`, `error(message)` |
| `std:string`, `std:math` | See the [string](language-reference.md#bundled-string-library) and [math](language-reference.md#bundled-math-library) references. |
| [`std:game`](sdk.md#games) | `grid(rows, wall = "#")`, `canEnter(world, x, y)`, `move(world, position, direction)`, `route(world, start, goal)`, `render(world, position, marker = "@")` |
| [`std:ui`](sdk.md#graphical-applications) | `numbers(input, low, high, limit = 32)`, `sparkline(values, low, high)`, `progress(value, total, width = 10)` |
| [`std:desktop`](desktop.md) | `window`, `label`, `input`, `checkbox`, `listbox`, `button`, `close`. Use `arcticc desktop` for native Windows controls or headless replay. |
| [`std:game` scenes](sdk.md#real-time-2d-games) | `scene`, `spawn`, `despawn`, `overlaps`, `clamp`, `contain`, `axis`, `advance`, `ticks`, `accelerate`, `bounce`, `frameAt`, `effect`, `snapshot` |
| [`std:page`](web-export.md) | `escape`, `heading`, `paragraph`, `card`, `bullets`, `table`, `link`, `render` |
| [`std:sqlite`](sqlite.md) | `execute`, `query`, `statement`, `transaction`, `tryExecute`, `tryQuery`, `tryTransaction`. Requires the system SQLite library. |
| [`std:web` routing](sdk.md#routed-applications-and-json-apis) | `route`, `serve`, `kind`, `data`, `html`, `script`, `plain`, `problem`. The persistent server listens on IPv4 loopback. |
| [`std:web`](sdk.md#local-http-servers) | `escapeHtml(value)`, `report(title, fields)`, `serveReport(port, title, fields, timeoutMs = 10000)`, `serveJson(port, value, timeoutMs = 10000)` |
| [`std:board`](sdk.md#arduino-uno) | `elapsed(now, since)`, `button(debounceMs = 25)`, `sample(buttonState, now, pressed)`, `toggleSketch(pin, debounceMs = 25)` |

The [application SDK](sdk.md) includes examples and version requirements.
The web module uses the same loopback listener and build dependencies as `std:http`.

## Collections, streams, and files

Sets store strings, and `setAdd` reports whether a key was new. Queues are
first in, first out. `enqueue` returns the new length, and `peek` and
`dequeue` return `null` on an empty queue. Check `queueLength` if you
also queue null values. Tree nodes have `value` and `children` fields.
Arrays, lists, and dictionaries remain available as built-ins.

`readLine` returns `null` at EOF. `writeLine` appends a newline and
`writeError` writes to standard error. `flush` flushes both output streams.
`entries` returns the names of files and subdirectories in unspecified order.
`makeDirectory` creates one directory with an existing parent and returns
`true` if the directory exists or was created. Relative paths start in the
process's working directory.

## Paths and file globs

`std:path` operates on path text using the host platform's separators. `join`
combines two paths and normalizes the result. A rooted second path takes
precedence over the first. `normalize` collapses redundant separators and
dot components while preserving leading `..` in relative paths. `relative`
resolves both arguments from the working directory and expresses the second
path relative to the first. For paths on different Windows roots it returns
the normalized absolute second path.

`directoryName` returns `.` for a bare relative filename. `fileName` returns
the last component, ignoring any trailing separator. `extension` includes
the leading dot, with an empty result for a dotfile such as `.gitignore`.
`isAbsolute` requires a fully qualified root. For example, `C:report.txt`
is drive-relative on Windows.

`fs.glob(root, pattern)` returns an array of matching file paths relative to
`root`, sorted by Unicode scalar value and separated with `/`. `*` matches
within a component, `?` matches one Unicode scalar, and a complete `**`
component matches zero or more directories. Patterns are case-insensitive
on Windows and case-sensitive on Linux. Use a relative pattern without
`.` or `..` components. Traversal skips symbolic links and Windows reparse
points.

~~~arcticc
import "std:fs" as fs;
import "std:path" as path;

files = fs.glob(".", "src/**/*.arcticc");
if (len(files) > 0) {
    print(path.fileName(files[0]));
}
~~~

## Comparing text by line

`std:diff.lines(before, after)` returns a list of changes. Each has a `kind`
of `equal`, `remove`, or `add`, the line `text`, and one-based `oldLine` and
`newLine` values. A removed row has `newLine == null`. An added row has
`oldLine == null`.

~~~arcticc
import "std:diff" as diff;

changes = diff.lines("Uvod\nStaro", "Uvod\nNovo");
for (i = 0; i < len(changes); i = i + 1) {
    row = changes[i];
    if (row.kind != "equal") {
        print(row.kind + " " + row.text + "\n");
    }
}
~~~

LF, CRLF, and CR count as equivalent line breaks. A final line break adds
an empty final line. Each input is limited to 4 MiB of UTF-8 and 50,000 lines.
For a large changed section, the comparison keeps matching lines at the start
and end and lists the middle as removed and added rows.

## Network and HTTP

`resolve` returns numeric IP addresses. `exchange` sends a UTF-8 request over
TCP, closes the send side, and reads a UTF-8 response until the peer closes.
HTTP clients return a value with `status` and `body` fields, including for
non-2xx responses. HTTPS verifies the server's certificate. Clients accept
HTTP or HTTPS URLs without embedded credentials and return redirects as
responses. Input and output bodies are limited to 4 MiB. Operations that take
`timeoutMs` accept 1 through 60,000 milliseconds.
Native TCP hostname lookup uses the operating system resolver and can
outlast the socket deadline.

`serveOnce` binds to `127.0.0.1`, serves one GET or HEAD with a 200 response,
and returns the request's `method` and `target` fields. It is intended for
local examples and tests.

Hosted Windows builds use WinHTTP and Winsock. On Linux, the bundled
runtime for programs importing `std:http`, `std:web` or `std:crypto` uses
the system libcurl and OpenSSL libcrypto libraries. Linux builds with
`--backend gcc` also need the development files for the libraries they use.

## Data formats

- **JSON** objects become dictionaries and arrays become lists. The serializer
  supports dictionaries, lists, fixed arrays, numbers, booleans, text, and null.
  `json.parse(text)` stops the program on invalid input. Use `json.tryParse(text)`
  to handle an error and continue. Both functions require a string argument.
- **CSV** uses comma-separated rows. The parser returns a list of rows, each
  a list of strings. Quoted fields can contain commas, quotes, and line breaks.
- **XML** elements become dictionaries with `name`, `attributes`, and
  `children`. A child may be text or another element. External entities and
  document type declarations are rejected.
- **YAML** handles a subset with indentation-based mappings and sequences,
  ordinary scalars, and JSON-style flow values. The serializer emits
  JSON-style flow YAML. Advanced YAML syntax such as anchors, alias nodes,
  tags, and multiline block scalars is outside this subset.

### Handling JSON errors

`json.tryParse(text)` returns a `ParseResult`. On success, `ok` is true, `value`
holds the parsed data and `error` is null. Invalid JSON, unsupported numbers
and nesting beyond 64 levels give `ok == false`, a null `value` and an error
message. Always check `ok` because `"null"` is valid JSON. The message can
differ between the interpreter and a hosted executable.

```arcticc
import "std:json" as json;

result = json.tryParse("{\"items\":[1,2]}");
if (result.ok) {
    print(result.value["items"][0]);
} else {
    print(result.error);
}
```

## Timers and dates

`after` creates a timer from a monotonic clock and accepts 0 through
60,000 milliseconds. Multiple timers can be pending together. `ready`
polls one timer. `wait` pauses until it expires. `waitAny` waits for the
earliest timer, returning its zero-based index or `-1` for an empty list.
Use [worker jobs](concurrency.md) to start functions concurrently. A timer
alone does not create a thread.

`now` returns Unix milliseconds. `formatIso` emits UTC with millisecond
precision. `parseIso` takes an ISO timestamp with seconds and a UTC designator
or numeric offset. `formatOffset` uses an explicit offset in minutes
from `-840` to `840`. `formatLocal` uses the operating system's configured
time zone and daylight-saving rules for dates from 1601 onward.

## Cryptography, tests, and logging

`sha256` hashes UTF-8 text and returns lowercase hexadecimal.
`randomHex` returns 0 through 65,536 random bytes encoded in hexadecimal.
`encrypt` and `decrypt` use AES-256-GCM and a key of 64 hexadecimal digits.
Hashing and encryption accept up to 1 MiB of UTF-8 text.
The hexadecimal encrypted value consists of a randomly generated 12-byte
nonce, the encrypted bytes, and a 16-byte authentication tag. Decryption
reports an error if authentication fails.

`test.require` reports a failed assertion with the supplied message.
`test.equal` compares using ArcticC's `==`. Both work with `arcticc test`.
The three log levels write to standard error.

~~~arcticc
import "std:json" as json;
import "std:time" as time;
import "std:io" as io;

entry = dict();
entry["message"] = "Živjo iz ArcticC";
entry["time"] = time.formatIso(time.now());
io.writeLine(json.stringify(entry));
~~~

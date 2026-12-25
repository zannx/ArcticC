# SQLite databases

Use `std:sqlite` to keep data between runs of a script or compiled program.
On x64 Windows and Linux the full ArcticC CLI can compile database programs
with its bundled runtime. Both `arcticc compile` and `arcticc compile --backend self`
select that runtime automatically for programs that import `std:sqlite`.

Programs compiled with the release CLI on x64 Windows and Linux include
SQLite 3.55.0 in the executable. They need no separate SQLite installation.
`arcticc run` uses the operating system's SQLite library. Windows loads
`winsqlite3.dll` from the system directory, Linux uses `libsqlite3.so.0`
and macOS uses `/usr/lib/libsqlite3.dylib`. SQL features may vary with
the system SQLite version.
Safe mode blocks SQLite access. The GCC backend, freestanding targets,
browser Playground and WebAssembly export do not support this module.

## Record a reading

Run the [weather example](../Examples/sdk/sqlite/main.arcticc) from the SDK
root. Choose a new database file in a writable directory.

~~~sh
arcticc run Examples/sdk/sqlite/main.arcticc -- weather.sqlite
arcticc run Examples/sdk/sqlite/main.arcticc -- weather.sqlite Bled 23
arcticc run Examples/sdk/sqlite/main.arcticc -- weather.sqlite "Škofja Loka" -5.25
~~~

The first call records 20 °C in Bled. The second reports two samples for
Bled with a mean of 21.5 °C. The third starts a separate series in the same
file. Relative paths start at the current working directory.

To add another reading to the same database from a compiled program, run
these commands on Windows in PowerShell.

~~~powershell
arcticc compile Examples/sdk/sqlite/main.arcticc -o weather.exe
.\weather.exe weather.sqlite Bled 27
~~~

On Linux, use the following commands.

~~~sh
arcticc compile Examples/sdk/sqlite/main.arcticc -o weather
./weather weather.sqlite Bled 27
~~~

After the three interpreter calls above, either executable prints
`Bled | samples=3 | average=23.33 °C`. Pass arguments directly to the
executable. The `--` separator is for `arcticc run`.

## Bind values

~~~arcticc
import "std:sqlite" as db;

file = "notes.sqlite";
db.execute(file, "CREATE TABLE IF NOT EXISTS notes (id INTEGER PRIMARY KEY, title TEXT NOT NULL)");
db.execute(file, "INSERT INTO notes(title) VALUES (?)", ["Mia's notebook"]);
rows = db.query(file, "SELECT id, title FROM notes WHERE title LIKE ? ORDER BY id LIMIT ?", ["Mia%", 10]);
for (note : rows) {
    print(note["id"] + " " + note["title"] + "\n");
}
~~~

Pass data in an array or list, in the order of the `?` placeholders. Omit
the final argument for statements without parameters. The placeholder count
must match exactly. Keep table names, column names and the SQL itself under
your program's control. Use distinct result names in joins, for example
`SELECT a.id AS author_id, n.id AS note_id`.

- `execute(path, sql, values)` creates a missing database, applies one write
  or schema statement and returns SQLite's [total changes](https://www.sqlite.org/c3ref/total_changes.html)
  for that call. Counts include trigger and foreign-key changes.
- `query(path, sql, values)` opens an existing database read-only. It returns
  a list of dictionaries keyed by column name. Zero matches return an empty list.
- `statement(sql, values)` prepares a description for a batch. It performs no I/O.
- `transaction(path, statements)` applies a nonempty array or list of up to
  1,000 write statements in order and returns their combined change count.
  An error rolls back all writes in the batch.

## Handle a failed transaction

~~~arcticc
import "std:sqlite" as db;

file = "library.sqlite";
db.execute(file, "CREATE TABLE IF NOT EXISTS books (code TEXT PRIMARY KEY, title TEXT)");
saved = db.tryTransaction(file, [
    db.statement("INSERT INTO books VALUES (?, ?)", ["A", "Northern Lights"]),
    db.statement("INSERT INTO books VALUES (?, ?)", ["B", "Snow Trails"])
]);
if (saved.ok) {
    print("Saved " + saved.value + " books\n");
} else {
    print("Could not save this pair. " + saved.error + "\n");
}
~~~

Run twice to see the duplicate-key error. `tryQuery`, `tryExecute` and
`tryTransaction` return a result with `ok`, `value` and `error` fields.
Success yields the usual value and a null error. Failure yields a null
value and an error string. The plain calls raise an ArcticC diagnostic.
Program cancellation still stops execution.

## Types and limits

Strings use UTF-8. Integer inputs must fit a signed 64-bit value.
Fractional numbers use SQLite REAL and may lose precision. Use integer
minor units for exact amounts. Booleans are stored and read as 1 or 0.
SQL NULL maps to ArcticC `null`. For binary data select `hex(column_name)`
to obtain text. Direct BLOB results are unsupported.

Each call opens and closes one connection, so use a file path. SQLite
URIs and `:memory:` are unsupported. Foreign keys are enabled. A write can
create an empty file even if the statement fails. The host manages transaction
boundaries and rejects manual transaction control, PRAGMAs and attached
databases. Use one statement per SQL string, with only whitespace after
an optional final semicolon. Writes with `RETURNING` are unsupported.

Each statement accepts up to 64 KiB of SQL, 256 parameters and 4 MiB of
bound text. SQLite's value and row length limit is set to 4 MiB. A query
returns at most 10,000 rows, 100,000 cells and 4 MiB of text. Larger results
raise an error. Select fewer columns or page with `ORDER BY` and `LIMIT`.
A busy database can wait up to one second for a lock. The interpreter checks
for cancellation between statements and rows and periodically during SQL
execution. In compiled web handlers, SQLite checks the request deadline
between statements and periodically during SQL execution.

## Build a runtime with SQLite included

After [bootstrapping the compiler](../compiler/README.md#build-from-a-checkout),
build the hosted runtime on each target platform. Use `--verify windows`
for Windows and `--verify linux` for Linux.

~~~sh
python -B compiler/hosted/build.py --out artifacts/bootstrap --static-sqlite
python -B compiler/hosted/build.py --out artifacts/bootstrap --static-sqlite --verify linux
~~~

The build downloads the [SQLite 3.55.0 amalgamation](https://www.sqlite.org/2026/sqlite-amalgamation-3550000.zip)
from SQLite. For an offline build, add `--sqlite-archive PATH` to the first
command and point it to a local copy of the same ZIP. Both methods check
the [upstream SHA3-256](https://www.sqlite.org/download.html) before reading
the [public domain](https://www.sqlite.org/copyright.html) sources
`sqlite3.c` and `sqlite3.h`.

~~~
d1ae05ff834bde94ce8d795034d3727ea12fae09711b96703539ba580b824214
~~~

The build enables SQLite thread safety and omits loadable extensions.
Manifest verification works offline and checks the selected linkage mode,
the source pin, build script, runtime sources and host binaries. After
embedding the hosts in the CLI, run the integration tests on each platform.

~~~sh
python -B compiler/tests/hosted_sqlite.py --static-sqlite --cli ArcticC/bin/Release/net10.0/ArcticC.dll
~~~

For local development, omit `--static-sqlite` throughout to build without
downloading any SQLite sources. Executables built with that runtime load
the system SQLite library on first use.

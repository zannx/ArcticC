#!/usr/bin/env python3
"""Exercise std:sqlite in hosted executables and the full CLI's interpreter."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import textwrap
import unittest


EXAMPLE = Path(__file__).resolve().parents[2] / "Examples/sdk/sqlite/main.arcticc"
BUILDER = Path(__file__).resolve().parents[1] / "hosted/build.py"


class HostedSqlite(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory(prefix="arcticc sqlite ")
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.output = self.root / ("app.exe" if sys.platform == "win32" else "app")

    def invoke(self, *command, status=0):
        result = subprocess.run(command, cwd=self.root, input=b"", capture_output=True, timeout=60)
        self.assertEqual(result.returncode, status, (command, result.stdout, result.stderr))
        if status:
            self.assertEqual(result.stdout, b"")
            return result.stderr
        self.assertEqual(result.stderr, b"")
        return result.stdout.decode("utf-8").replace("\r\n", "\n")

    def compile(self, entry, *options):
        log = self.invoke(*self.cli, "compile", "--verbose", *options, entry, "-o", self.output)
        self.assertIn("Backend: self (hosted)", log)

    def compare(self, program, failure=None):
        entry = self.root / "main.arcticc"
        entry.write_text('import "std:sqlite" as db;\np = args()[0];\n' + textwrap.dedent(program),
                         encoding="utf-8")
        self.compile(entry, "--backend", "self")
        for db, command in (("reference", [*self.cli, "run", entry, "--"]), ("compiled", [self.output])):
            with self.subTest(runtime=db):
                path = self.root / f"{db} Ž.sqlite"
                if failure:
                    self.assertIn(failure, self.invoke(*command, path, status=1))
                    self.assertFalse(path.exists())
                else:
                    self.assertEqual(self.invoke(*command, path), "")
                    path.unlink()

    def test_default_compiler_and_interpreter_share_a_database(self):
        self.compile(EXAMPLE)
        path = "meritve Ž.sqlite"
        self.assertEqual(self.invoke(self.output, path), "Bled | samples=1 | average=20 °C\n")
        self.assertEqual(self.invoke(*self.cli, "run", EXAMPLE, "--", path, "Bled", "23"),
                         "Bled | samples=2 | average=21.5 °C\n")
        self.assertEqual(self.invoke(self.output, path, "Bled", "27"), "Bled | samples=3 | average=23.33 °C\n")
        self.assertEqual(self.invoke(self.output, path, "Škofja Loka", "-5.25"),
                         "Škofja Loka | samples=1 | average=-5.25 °C\n")

    def test_bad_sqlite_archive_is_rejected_before_compilation(self):
        archive = self.root / "sqlite.zip"
        archive.write_bytes(b"corrupt")
        # A compiler need not be installed to exercise the archive check.
        error = self.invoke(sys.executable, "-B", BUILDER, "--host-only", "--static-sqlite",
                            "--sqlite-archive", archive, "--gcc", sys.executable, "--out", self.root, status=1)
        self.assertIn(b"SQLite SHA3-256 mismatch", error)
        self.assertEqual(list(self.root.iterdir()), [archive])

    def test_linked_sqlite_in_each_host(self):
        if not self.static_sqlite:
            self.skipTest("requires a CLI built with --static-sqlite")
        variants = ("basic", "full") if sys.platform == "linux" else ("full",)
        for variant in variants:
            with self.subTest(host=variant):
                entry = self.root / "main.arcticc"
                crypto = ('import "std:crypto" as crypto;\nassert(crypto.sha256("x") != "");\n'
                          if variant == "full" else "")
                entry.write_text('import "std:sqlite" as db;\n' + crypto + textwrap.dedent("""
                    db.execute("test.db", "CREATE TABLE IF NOT EXISTS t(x)");
                    sql = "SELECT sqlite_source_id() AS id, sqlite_compileoption_used('OMIT_LOAD_EXTENSION') AS ext, ";
                    sql = sql + "sqlite_compileoption_used('THREADSAFE=1') AS safe";
                    row = db.query("test.db", sql)[0];
                    assert(row["ext"] == 1 and row["safe"] == 1);
                    print(row["id"]);
                """), encoding="utf-8")
                self.compile(entry, "--backend", "self")
                image = self.output.read_bytes().lower()
                for name in (b"libsqlite3.so", b"sqlite3.dll", "sqlite3.dll".encode("utf-16le")):
                    self.assertFalse(name in image, f"Executable still references {name!r}")
                self.assertEqual(self.invoke(self.output), "2026-12-07 14:18:39 "
                                 "c63252be05c68d554991a6c822b67595ea358916c16f2c27d1c611000e56a985")
                self.output.unlink()

    def test_binding_and_results(self):
        self.compare("""
            assert(db.execute(p, "CREATE TABLE t(id INTEGER PRIMARY KEY, label, score, ok, note)") == 0);
            label = "Žalec 🌍'); DROP TABLE t; --";
            values = [9223372036854775807, label, -7.25, true, null];
            saved = db.tryExecute(p, "INSERT INTO t VALUES(?, ?, ?, ?, ?);", values);
            assert(saved.ok and saved.value == 1 and saved.error == null);
            params = list();
            push(params, label);
            found = db.tryQuery(p, "SELECT * FROM t WHERE label=?;   ", params);
            assert(found.ok and len(found.value) == 1 and found.error == null);
            row = found.value[0];
            assert(row["id"] == values[0] and row["label"] == label);
            assert(row["ok"] == 1 and row["score"] == -7.25);
            assert(has(row, "note") and row["note"] == null);
            assert(len(db.query(p, "SELECT * FROM t WHERE ok=?", [false])) == 0);
            nul = db.query(p, "SELECT char(0) AS c")[0]["c"];
            assert(db.query(p, "SELECT hex(?) AS h", ["a" + nul + "b"])[0]["h"] == "610062");
            assert(db.query(p, "SELECT ? AS s", [""])[0]["s"] == "");
            assert(db.query(p, "SELECT ? AS n", [-9223372036854775808])[0]["n"] == -9223372036854775808);
        """)

    def test_rollback_including_deferred_constraints(self):
        self.compare("""
            setup = list();
            push(setup, db.statement("CREATE TABLE parent(id INTEGER PRIMARY KEY)"));
            push(setup, db.statement("CREATE TABLE child(ref REFERENCES parent(id) DEFERRABLE INITIALLY DEFERRED)"));
            push(setup, db.statement("INSERT INTO parent VALUES(?)", [1]));
            assert(db.transaction(p, setup) == 1);
            insert = db.statement("INSERT INTO parent VALUES(?)", [2]);
            for (bad : [
                db.statement("INSERT INTO child VALUES(3)"),
                db.statement("INSERT INTO parent VALUES(1)"),
                db.statement("INSERT INTO parent VALUES(?)"),
                db.statement("COMMIT"),
                db.statement("SAVEPOINT tmp"),
                db.statement("PRAGMA foreign_keys=OFF"),
                db.statement("ATTACH ':memory:' AS other"),
                db.statement("DELETE FROM parent; COMMIT"),
                db.statement("SELECT 1"),
                null
            ]) {
                failed = db.tryTransaction(p, [insert, bad]);
                assert(not failed.ok and failed.value == null and failed.error != null);
                assert(len(db.query(p, "SELECT * FROM parent")) == 1);
            }
            assert(not db.tryTransaction(p, []).ok);
            assert(not db.tryTransaction(p, 1).ok);
            assert(db.tryTransaction(p, [insert]).value == 1);
            assert(len(db.query(p, "SELECT * FROM parent")) == 2);
        """)

    def test_invalid_queries_and_arguments(self):
        self.compare("""
            assert(not db.tryExecute(":memory:", "CREATE TABLE t(x)").ok);
            assert(not db.tryExecute("FiLe:other", "CREATE TABLE t(x)").ok);
            assert(not db.tryExecute("  ", "CREATE TABLE t(x)").ok);
            db.execute(p, "CREATE TABLE t(v)");
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?)", [9223372036854775808]).ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?)", [dict()]).ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?)", [1, 2]).ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(1) RETURNING v").ok);
            assert(not db.tryQuery(p, "SELECT ?", "not an array").ok);
            assert(not db.tryQuery(p, "SELECT ?1", [1]).ok);
            assert(not db.tryQuery(p, "SELECT :n", [1]).ok);
            for (sql : [
                "SELECT v,v FROM t", "SELECT 1 AS ''", "SELECT x'FF' AS bytes",
                "SELECT CAST(x'FF' AS TEXT) AS invalid", "SELECT 1; -- extra",
                "PRAGMA table_info(t)", "-- empty", "INSERT INTO t VALUES(2)"
            ]) {
                result = db.tryQuery(p, sql);
                assert(not result.ok and result.value == null and result.error != null);
            }
            assert(len(db.query(p, "SELECT * FROM t")) == 0);
        """)

    def test_limits(self):
        self.compare("""
            db.execute(p, "CREATE TABLE t(v)");
            seq = "WITH RECURSIVE seq(x) AS (VALUES(0) UNION ALL SELECT x+1 FROM seq WHERE x<10000) ";
            assert(not db.tryQuery(p, seq + "SELECT x FROM seq").ok);
            cells = "SELECT x,1,2,3,4,5,6,7,8,9,10 FROM seq LIMIT 9999";
            assert(not db.tryQuery(p, seq + cells).ok);
            large = db.query(p, "SELECT hex(zeroblob(1100000)) AS s")[0]["s"];
            assert(not db.tryQuery(p, "SELECT ? AS a, ? AS b", [large, large]).ok);
            assert(not db.tryQuery(p, "SELECT ? AS s UNION ALL SELECT s FROM (SELECT hex(zeroblob(1100000)) AS s)", [large]).ok);
            assert(not db.tryQuery(p, "SELECT 1 --" + large).ok);
            sql = "SELECT ? AS c0";
            values = list();
            push(values, 0);
            for (i = 1; i < 256; i = i + 1) {
                sql = sql + ",? AS c" + i;
                push(values, i);
            }
            assert(db.query(p, sql, values)[0]["c255"] == 255);
            push(values, 256);
            assert(not db.tryQuery(p, sql + ",? AS c256", values).ok);
            batch = list();
            for (i = 0; i < 1001; i = i + 1) {
                push(batch, db.statement("INSERT INTO t VALUES(1)"));
            }
            assert(not db.tryTransaction(p, batch).ok);
            assert(len(db.query(p, "SELECT * FROM t")) == 0);
        """)

    def test_missing_database_does_not_get_created(self):
        self.compare("""
            assert(not db.tryQuery(p, "SELECT 1").ok);
            db.query(p, "SELECT 1");
        """, failure=b"sqlite.query: SQLite error")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="full ArcticC executable or ArcticC.dll")
    parser.add_argument("--static-sqlite", action="store_true", help="require the pinned SQLite in each host")
    args = parser.parse_args()
    HostedSqlite.static_sqlite = args.static_sqlite
    cli = args.cli.resolve(strict=True)
    HostedSqlite.cli = ["dotnet", cli] if cli.suffix.lower() == ".dll" else [cli]
    unittest.main(argv=[sys.argv[0]], verbosity=2)

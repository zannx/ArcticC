using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class StandardSqliteTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("arcticc-sqlite-");
    private string Database => Path.Combine(folder.FullName, "meritve Ž.sqlite");
    private const string Header = """
        import "std:sqlite" as db;
        p = args()[0];

        """;

    [Fact]
    public void PersistsBoundValuesBetweenProgramsAndReleasesFile()
    {
        Run("""
            assert(db.execute(p, "CREATE TABLE t(id INTEGER PRIMARY KEY, name TEXT, score REAL, done, note)") == 0);
            name = "Žalec 🌍'); DROP TABLE t; --";
            values = [9223372036854775807, name, -7.25, true, null];
            assert(db.execute(p, "INSERT INTO t VALUES(?, ?, ?, ?, ?);", values) == 1);
            assert(db.execute(p, "ALTER TABLE t ADD COLUMN info TEXT DEFAULT ''") == 0);
            """);
        Run("""
            argsList = list();
            push(argsList, "Žalec 🌍'); DROP TABLE t; --");
            rows = db.query(p, "SELECT * FROM t WHERE name = ?", argsList);
            assert(len(rows) == 1);
            assert(rows[0]["id"] == 9223372036854775807);
            assert(rows[0]["name"] == argsList[0]);
            assert(rows[0]["done"] == 1 and rows[0]["score"] == -7.25);
            assert(has(rows[0], "note") and rows[0]["note"] == null);
            assert(rows[0]["info"] == "");
            assert(db.execute(p, "DELETE FROM t WHERE done = ?", [true]) == 1);
            assert(len(db.query(p, "SELECT * FROM t")) == 0);
            """);
        using var exclusive = File.Open(Database, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    [Fact]
    public void CommitsWholeBatchOrRollsBackOnFailure()
    {
        Run("""
            setup = db.tryTransaction(p, [
                db.statement("CREATE TABLE parent(id INTEGER PRIMARY KEY)"),
                db.statement("CREATE TABLE child(ref INTEGER REFERENCES parent(id))"),
                db.statement("INSERT INTO parent VALUES(?)", [1]),
                db.statement("INSERT INTO child VALUES(?)", [1])
            ]);
            assert(setup.ok and setup.value == 2 and setup.error == null);
            insert = db.statement("INSERT INTO parent VALUES(?)", [2]);
            for (bad : [
                db.statement("INSERT INTO parent VALUES(?)", [1]),
                db.statement("INSERT INTO child VALUES(3)"),
                db.statement("INSERT INTO parent VALUES(?)"),
                db.statement("COMMIT"),
                db.statement("SAVEPOINT tmp"),
                db.statement("PRAGMA foreign_keys=OFF"),
                db.statement("ATTACH ':memory:' AS other"),
                db.statement("DELETE FROM parent; COMMIT"),
                db.statement("SELECT 1")
            ]) {
                result = db.tryTransaction(p, [insert, bad]);
                assert(not result.ok and result.value == null and result.error != null);
                assert(len(db.query(p, "SELECT * FROM parent")) == 1);
            }
            assert(db.transaction(p, [insert]) == 1);
            assert(len(db.query(p, "SELECT * FROM parent")) == 2);
            """);
    }

    [Fact]
    public void ChecksParametersAndResultShapeWithoutApplyingPartialWrites()
    {
        Run("""
            db.execute(p, "CREATE TABLE t(label TEXT)");
            assert(not db.tryExecute(p, "INSERT INTO t VALUES('one'); DELETE FROM t").ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?)", ["a", "b"]).ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?1)", ["named"]).ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?)", [dict()]).ok);
            assert(not db.tryExecute(p, "INSERT INTO t VALUES(?)", [9223372036854775808]).ok);
            assert(not db.tryQuery(p, "INSERT INTO t VALUES('two')").ok);
            assert(not db.tryQuery(p, "SELECT label, label FROM t").ok);
            assert(not db.tryQuery(p, "SELECT x'FF' AS bytes").ok);
            assert(not db.tryQuery(p, "SELECT CAST(x'FF' AS TEXT) AS invalid").ok);
            assert(not db.tryQuery(p, "-- empty").ok);
            assert(not db.tryQuery(p, "WITH RECURSIVE seq(x) AS (VALUES(0) UNION ALL SELECT x+1 FROM seq WHERE x<10000) SELECT x FROM seq").ok);
            assert(len(db.query(p, "SELECT * FROM t")) == 0);
            saved = db.tryExecute(p, "INSERT INTO t VALUES(?)", [""]);
            assert(saved.ok and saved.value == 1);
            found = db.tryQuery(p, "SELECT label FROM t;");
            assert(found.ok and found.value[0]["label"] == "");
            """);
    }

    [Fact]
    public void QueryNeverCreatesMissingFileAndErrorsIdentifyOperation()
    {
        Run("""
            assert(not db.tryQuery(":memory:", "SELECT 1").ok);
            assert(not db.tryQuery(p, "SELECT 1").ok);
            """);
        Assert.False(File.Exists(Database));
        using var input = new StringReader(Header + """db.query(p, "SELECT 1");""");
        using var error = new StringWriter();
        int exit = Program.Run(["run", "-", "--", Database], input, TextWriter.Null, error, false);
        Assert.Equal(1, exit);
        Assert.Contains("sqlite.query: SQLite error", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void HostedDatabaseModuleIsExcludedFromBrowserAndGccBuilds()
    {
        Assert.False(ModuleLoader.BrowserImport("std:sqlite"));
        string file = Path.Combine(folder.FullName, "query.arcticc");
        string output = Path.Combine(folder.FullName, "query.exe");
        File.WriteAllText(file, Header + """db.query(p, "SELECT 1");""");
        using var error = new StringWriter();
        int exit = Program.Run(["compile", file, "--backend", "gcc", "-o", output], TextReader.Null, TextWriter.Null, error, false);
        Assert.NotEqual(0, exit);
        Assert.Contains("std:sqlite requires the bundled hosted compiler", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void CancellingAnExpensiveStatementRollsBackAndReleasesDatabase()
    {
        Run("""db.execute(p, "CREATE TABLE t(x)");""");
        var source = Parser.Parse(Lexer.Tokenize(Header + """
            db.tryTransaction(p, [
                db.statement("INSERT INTO t VALUES(1)"),
                db.statement("WITH RECURSIVE seq(x) AS (VALUES(1) UNION ALL SELECT x+1 FROM seq WHERE x<20000000) INSERT INTO t SELECT SUM(x) FROM seq")
            ]);
            """));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(75));
        var interpreter = new Interpreter(TextWriter.Null, TextReader.Null, TextWriter.Null, [Database], stop.Token);
        Assert.ThrowsAny<OperationCanceledException>(() => interpreter.Execute(source));
        Run("""
            assert(len(db.query(p, "SELECT * FROM t")) == 0);
            assert(db.execute(p, "INSERT INTO t VALUES(2)") == 1);
            """);
    }

    private void Run(string source)
    {
        using var input = new StringReader(Header + source);
        using var error = new StringWriter();
        int exit = Program.Run(["run", "-", "--", Database], input, TextWriter.Null, error, false);
        Assert.True(exit == 0, error.ToString());
    }

    public void Dispose() => folder.Delete(recursive: true);
}

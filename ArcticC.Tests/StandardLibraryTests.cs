namespace ArcticC.Tests;

public sealed class StandardLibraryTests
{
    internal const string Source = """
        import "std:collections" as col;
        import "std:fs" as fs;
        import "std:io" as io;
        import "std:async" as timers;
        import "std:log" as log;
        import "std:test" as test;

        group = col.set();
        test.require(col.setAdd(group, "Ž"), "set adds a new value");
        test.require(not col.setAdd(group, "Ž"), "set deduplicates");
        test.require(col.setHas(group, "Ž"), "set contains its key");
        test.require(col.setRemove(group, "Ž"), "set removes its key");
        test.equal(len(col.setValues(group)), 0);

        queue = col.queue();
        for (i = 0; i < 140; i = i + 1) {
            col.enqueue(queue, i);
        }
        test.equal(col.peek(queue), 0);
        for (i = 0; i < 140; i = i + 1) {
            test.equal(col.dequeue(queue), i);
        }
        test.equal(col.queueLength(queue), 0);
        test.equal(col.dequeue(queue), null);

        root = col.tree("koren");
        col.addChild(root, col.tree("list"));
        test.equal(root.children[0].value, "list");

        folder = args()[0];
        file = folder + "/Ž.txt";
        test.require(fs.makeDirectory(folder), "created directory");
        test.require(fs.makeDirectory(folder), "directory already exists");
        test.require(fs.isDirectory(folder), "recognized directory");
        test.require(fs.writeText(file, io.readLine()).ok, "wrote UTF-8 data");
        test.require(fs.isFile(file), "recognized file");
        test.equal(fs.entries(folder)[0], "Ž.txt");
        test.equal(fs.readText(file).text, "živjo");
        test.require(fs.isDirectory(fs.currentDirectory()), "working directory exists");

        completed = timers.after(0);
        test.equal(timers.ready(completed), true);
        test.equal(timers.waitAny([timers.after(10000), completed]), 1);
        test.equal(timers.waitAny([]), -1);
        timers.wait(completed);
        log.info("živo");
        io.writeLine("končano");
        io.flush();
        """;

    [Fact]
    public void HostedCoreLibrariesKeepUtf8IoAndQueueOrdering()
    {
        var scratch = Directory.CreateTempSubdirectory("arcticc-stdlib-");
        string source = Path.Combine(scratch.FullName, "core.arcticc");
        string folder = Path.Combine(scratch.FullName, "Poročila Ž");
        try
        {
            File.WriteAllText(source, Source);
            using var input = new StringReader("živjo\n");
            using var output = new StringWriter();
            using var error = new StringWriter();
            int result = Program.Run(["run", source, "--", folder], input, output, error);
            Assert.True(result == 0, error.ToString());
            Assert.Equal("končano\n", output.ToString());
            Assert.Equal("[INFO] živo\n", error.ToString());
        }
        finally
        {
            CleanLibraryFolder(folder);
            File.Delete(source);
            scratch.Delete();
        }
    }

    internal static void CleanLibraryFolder(string folder)
    {
        if (!Directory.Exists(folder))
            return;
        File.Delete(Path.Combine(folder, "Ž.txt"));
        Directory.Delete(folder);
    }
}

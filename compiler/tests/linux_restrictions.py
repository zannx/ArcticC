"""Verify Linux restrictions on the actual supervised interpreter process."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import unittest


# Call ordinary .NET and libc operations directly to test the kernel layer.
# Use a fresh process for each configuration, since privileges cannot be restored.
PROBE = r"""
using System.Runtime.InteropServices;
using ArcticC.Runtime;
using ArcticC.Tooling;

[DllImport("libc", SetLastError = true)]
static extern int socket(int domain, int type, int protocol);
[DllImport("libc")]
static extern int close(int fd);

static void Denied(Action operation)
{
    try { operation(); }
    catch (UnauthorizedAccessException) { return; }
    throw new Exception("Kernel allowed a forbidden file operation.");
}

if (args.Contains("mount"))
{
    using var dev = LinuxProject.Pin("/dev");
    try { dev!.Attributes("/dev/shm"); }
    catch (IOException ex) when (ex.Message.Contains("mounts")) { return; }
    throw new Exception("Nested mount was not rejected.");
}
string root = Path.GetFullPath("project");
string data = Path.Combine(root, "data");
string external = Path.GetFullPath("external");
bool write = args.Contains("write"), network = args.Contains("network");
using var scope = SafeExecutionPolicy.Enter(root, write, network);
LinuxRestrictions.Apply(root, write, network);

void Verify()
{
    if (File.ReadAllText(data) != "inside") throw new Exception("Project read failed.");
    Denied(() => File.ReadAllText(external));
    Denied(() => File.WriteAllText(external, "bad"));
    Denied(() => File.ReadAllText(Path.Combine(root, "link")));
    // ArcticC stages new files and replaces atomically. No need for TRUNCATE.
    if (write) File.AppendAllText(Path.Combine(root, "new"), "allowed");
    else Denied(() => File.AppendAllText(Path.Combine(root, "new"), "bad"));
    foreach (int kind in new[] { 1, 2 }) // TCP and UDP sockets, no connection or packets
    {
        int fd = socket(2, kind, 0);
        int code = Marshal.GetLastPInvokeError();
        if (fd >= 0) close(fd);
        if (network ? fd < 0 : fd >= 0 || code != 1)
            throw new Exception("Unexpected kernel socket permission.");
    }
}
Verify();
Task.Factory.StartNew(Verify, TaskCreationOptions.LongRunning).GetAwaiter().GetResult();
"""

PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>ArcticC.Tests</AssemblyName>
    <ImplicitUsings>enable</ImplicitUsings>
    <RestoreSources>$(MSBuildProjectDirectory)</RestoreSources>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup><Reference Include="ArcticC"><HintPath>ArcticC.dll</HintPath></Reference></ItemGroup>
</Project>"""


@unittest.skipUnless(sys.platform == "linux", "Linux CLI")
class LinuxRestrictions(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name) / "project"
        self.root.mkdir()
        self.main = self.root / "main.arcticc"
        self.command = (["dotnet"] if cli.suffix == ".dll" else []) + [
            str(cli), "run", "--safe", str(self.root), "--timeout", "10"]

    def execute(self, source, *flags):
        self.main.write_text(source)
        return subprocess.run(self.command + list(flags), capture_output=True, input=b"", timeout=20)

    def test_direct_kernel_permissions(self):
        project = self.root.parent
        assembly = cli if cli.suffix == ".dll" else cli.with_name("ArcticC.dll")
        if not (assembly.is_file() and shutil.which("dotnet")):
            self.skipTest("Direct kernel probe needs ArcticC.dll and .NET 10 SDK")
        (project / "probe.csproj").write_text(PROJECT)
        (project / "Program.cs").write_text(PROBE)
        shutil.copyfile(assembly, project / "ArcticC.dll")
        build = subprocess.run(["dotnet", "build", "probe.csproj"], cwd=project, capture_output=True, timeout=90)
        self.assertEqual(0, build.returncode, build.stdout + build.stderr)
        (self.root / "data").write_text("inside")
        external = project / "external"
        external.write_text("outside")
        (self.root / "link").symlink_to(external)
        cases = [[], ["write"], ["network"]]
        if os.path.ismount("/dev/shm"):
            cases.append(["mount"])
        for flags in cases:
            with self.subTest(flags=flags):
                (self.root / "new").unlink(missing_ok=True)
                result = subprocess.run(["dotnet", "bin/Debug/net10.0/ArcticC.Tests.dll", *flags],
                                        cwd=project, capture_output=True, timeout=15)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertEqual("outside", external.read_text())
                self.assertEqual("write" in flags, (self.root / "new").exists())
                if "write" in flags:
                    self.assertEqual("allowedallowed", (self.root / "new").read_text())

    def test_io_and_workers(self):
        (self.root / "helper.arcticc").write_text('export func greet() { return "Živjo"; }')
        result = self.execute("""
            import "std:async" as tasks;
            import "std:fs" as fs;
            import "std:io" as io;
            import "helper.arcticc" as helper;
            func write(value) { return __fs_writeText("out/greeting.txt", value); }
            assert(fs.makeDirectory("out"));
            assert(!fs.makeDirectory("missing/child"));
            assert(fs.writeText("out/greeting.txt", "old").ok);
            assert(tasks.join(tasks.spawn("write", helper.greet())) == null);
            assert(fs.isDirectory("out"));
            assert(fs.isFile("out/greeting.txt"));
            assert(fs.readText("missing").missing);
            assert(len(fs.entries("out")) == 1);
            assert(fs.glob(".", "**/*.txt")[0] == "out/greeting.txt");
            print(fs.readText("out/greeting.txt").text);
            io.writeError("diagnostic");
            """, "--allow-write")
        self.assertEqual((0, "Živjo".encode()), (result.returncode, result.stdout), result.stderr)
        self.assertIn(b"diagnostic", result.stderr)
        self.assertEqual("Živjo", (self.root / "out" / "greeting.txt").read_text())

    def test_project_identity_is_pinned_before_execution(self):
        # A deterministic rename between statements tests the directory
        # descriptor without relying on winning a race or mounting anything.
        original = self.root.with_name("original")
        (self.root / "data").write_text("inside")
        self.main.write_text("""
            import "std:fs" as fs;
            import "std:io" as io;
            io.writeLine("ready");
            io.flush();
            readLine();
            print(fs.readText("data").text);
            assert(fs.makeDirectory("out"));
            assert(fs.writeText("out/log", "ok").ok);
            assert(len(fs.entries("out")) == 1);
            """)
        with subprocess.Popen(self.command + ["--allow-write"], stdin=subprocess.PIPE,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE) as proc:
            self.assertEqual(b"ready\n", proc.stdout.readline())
            self.root.rename(original)
            self.root.mkdir()
            (self.root / "data").write_text("outside")
            output, error = proc.communicate(b"go\n", timeout=15)
        self.assertEqual((0, b"inside"), (proc.returncode, output), error)
        self.assertEqual("ok", (original / "out/log").read_text())
        self.assertFalse((self.root / "out").exists())

    def test_kernel_thread_filters(self):
        self.main.write_text('import "std:io" as io; io.writeLine("ready"); io.flush(); readLine();')
        with subprocess.Popen(self.command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE) as proc:
            self.assertEqual(b"ready\n", proc.stdout.readline())
            threads = Path(f"/proc/{proc.pid}/task")
            children = {pid for path in threads.glob("*/children") for pid in path.read_text().split()}
            self.assertEqual(1, len(children))
            parent = Path(f"/proc/{proc.pid}/status").read_text()
            baseline = re.search(r"Seccomp_filters:\s+(\d+)", parent)
            tasks = Path(f"/proc/{children.pop()}/task")
            statuses = []
            for path in tasks.glob("*/status"):
                try:
                    statuses.append(path.read_text())
                except FileNotFoundError:
                    pass  # short-lived CLR helper thread
            output, error = proc.communicate(b"go\n", timeout=15)
        self.assertEqual((0, b""), (proc.returncode, output), error)
        self.assertTrue(statuses)
        for status in statuses:
            self.assertRegex(status, r"NoNewPrivs:\s+1\b")
            self.assertRegex(status, r"Seccomp:\s+2\b")
            if baseline:
                current = re.search(r"Seccomp_filters:\s+(\d+)", status)
                self.assertGreater(int(current[1]), int(baseline[1]))

    def test_link_and_special_file_rejected(self):
        external = self.root.with_name("external")
        external.write_text("outside")
        (self.root / "sym").symlink_to(external)
        (self.root / "hard").hardlink_to(external)
        os.mkfifo(self.root / "pipe")
        for name in ["sym", "hard", "pipe"]:
            with self.subTest(name=name):
                result = self.execute('import "std:fs" as fs; print(fs.readText("' + name + '").text);')
                self.assertEqual((1, b""), (result.returncode, result.stdout), result.stderr)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--cli", type=Path, required=True)
    cli = parser.parse_args().cli.resolve()
    unittest.main(argv=[__file__])

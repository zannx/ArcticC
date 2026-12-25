"""Verify Windows restrictions independently of ArcticC's own file checks."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestoreSources>$(MSBuildProjectDirectory)</RestoreSources>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
</Project>"""

# The worker image-load policy is process-wide. Exercise it in a fresh executable
# and make ordinary .NET calls directly, without invoking SafeExecutionPolicy.
PROBE = r"""
using ArcticC.Tooling;
using System.Runtime.InteropServices;
using System.Security.Principal;

[DllImport("kernel32.dll")]
static extern bool GetProcessMitigationPolicy(nint process, int policy, out uint flags, nuint length);

static void Denied(Action operation)
{
    try { operation(); }
    catch (UnauthorizedAccessException) { return; }
    throw new Exception("Windows granted write access.");
}

static void ReadOnly()
{
    using var identity = WindowsIdentity.GetCurrent();
    if (identity.ImpersonationLevel != TokenImpersonationLevel.Impersonation ||
        new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        throw new Exception("Expected a limited impersonation token.");
    if (File.ReadAllText("input") != "original") throw new Exception("Unexpected file contents.");
    Denied(() => File.WriteAllText("input", "changed"));
    Denied(() => File.WriteAllText("new", "created"));
    Denied(() => Directory.CreateDirectory("child"));
    Denied(() => File.Delete("input"));
}

File.WriteAllText("input", "original");
try
{
    WindowsRestrictions.Run<int>(false, () =>
    {
        const int imageLoadPolicy = 10;
        if (!GetProcessMitigationPolicy(new nint(-1), imageLoadPolicy, out uint flags, sizeof(uint)) ||
            (flags & 7) != 7)
            throw new Exception("Worker image loading is unrestricted.");
        ReadOnly();
        Task.Run(ReadOnly).GetAwaiter().GetResult();
        throw new OperationCanceledException("test");
    });
    throw new Exception("Worker exception was lost.");
}
catch (OperationCanceledException ex) when (ex.Message == "test") { }

// The initial token must be restored on exceptions. Explicit write permission
// also needs to work, even though the token still has its privileges stripped.
File.WriteAllText("input", "restored");
WindowsRestrictions.Run(true, () =>
{
    File.WriteAllText("input", "allowed");
    return 0;
});
if (File.ReadAllText("input") != "allowed") throw new Exception("Explicit write failed.");
"""


@unittest.skipUnless(os.name == "nt", "Windows worker token")
class WindowsRestrictions(unittest.TestCase):
    def test_worker(self):
        source = Path(__file__).resolve().parents[2] / "ArcticC/Tooling/WindowsRestrictions.cs"
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp)
            shutil.copyfile(source, path / source.name)
            (path / "Probe.csproj").write_text(PROJECT, encoding="utf-8")
            (path / "Program.cs").write_text(PROBE, encoding="utf-8")
            result = subprocess.run(["dotnet", "run", "--project", "Probe.csproj"],
                                    cwd=path, capture_output=True, timeout=90)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main()

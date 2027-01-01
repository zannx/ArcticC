import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
import zipfile

from prepare import current_version, prepare


class PrepareTests(unittest.TestCase):
    """Exercise metadata generation without requiring a release or running a package."""

    def setUp(self):
        context = tempfile.TemporaryDirectory()
        self.addCleanup(context.cleanup)
        root = Path(context.name)
        self.assets = root / "assets"
        self.assets.mkdir()
        self.out = root / "submissions"
        self.version = current_version()
        self.tool = self.assets / f"ArcticC.{self.version}.nupkg"
        self.win = self.assets / f"ArcticC-{self.version}-win-x64.zip"
        self.write_tool()
        with zipfile.ZipFile(self.win, "w") as archive:
            for name in ("arcticc.exe", "ArcticC.dll", "ArcticC.runtimeconfig.json",
                         "ArcticC.Ide.exe", "ArcticC.Ide.dll", "ArcticC.Ide.runtimeconfig.json",
                         "LICENSE", "LICENSING.md"):
                archive.writestr(self.win.stem + "/" + name, b"example")
        self.sums = self.assets / "SHA256SUMS"
        self.write_sums()

    def write_tool(self, name="arcticc", version=None):
        with zipfile.ZipFile(self.tool, "w") as archive:
            archive.writestr("ArcticC.nuspec", f"""
                <package xmlns="urn:nuget"><metadata><id>ArcticC</id><version>{version or self.version}</version>
                <license type="file">LICENSING.md</license><readme>README.md</readme>
                <packageTypes><packageType name="DotnetTool"/></packageTypes></metadata></package>""")
            for path in ("README.md", "LICENSE", "LICENSING.md", "tools/net10.0/any/ArcticC.dll",
                         "tools/net10.0/any/ArcticC.deps.json", "tools/net10.0/any/ArcticC.runtimeconfig.json"):
                archive.writestr(path, b"example")
            archive.writestr("tools/net10.0/any/DotnetToolSettings.xml",
                             f'<DotNetCliTool><Commands><Command Name="{name}" EntryPoint="ArcticC.dll" '
                             'Runner="dotnet"/></Commands></DotNetCliTool>')

    def write_sums(self):
        self.sums.write_text("".join(f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}\n"
                                     for p in (self.win, self.tool)), encoding="ascii")

    def generate(self):
        return prepare(self.assets, self.out, self.version)

    def test_metadata(self):
        data = self.generate()
        self.assertEqual(json.loads((self.out / "distribution.json").read_text()), data)
        manifests = self.out / data["winget"]
        self.assertEqual(len(list(manifests.glob("*.yaml"))), 3)
        locale = (manifests / "zannx.ArcticC.locale.en-US.yaml").read_text(encoding="utf-8")
        self.assertIn("PrivacyUrl: https://zannx.github.io/ArcticC/privacy.html", locale.splitlines())
        installer = (manifests / "zannx.ArcticC.installer.yaml").read_text(encoding="utf-8")
        self.assertIn("InstallerSha256: " + hashlib.sha256(self.win.read_bytes()).hexdigest().upper(), installer)
        self.assertIn("/v" + self.version + "/" + self.win.name, installer)
        self.assertIn(self.win.stem + r"\arcticc.exe", installer)
        self.assertIn(self.win.stem + r"\ArcticC.Ide.exe", installer)
        self.assertIn("Microsoft.DotNet.DesktopRuntime.10", installer)
        formula = self.out / data["formula"]
        ruby = formula.read_text(encoding="utf-8")
        self.assertIn(hashlib.sha256(self.tool.read_bytes()).hexdigest(), ruby)
        self.assertIn("/v" + self.version + "/" + self.tool.name, ruby)
        self.assertIn('depends_on "unzip" => :build', ruby)
        self.assertIn('depends_on "dotnet@10"', ruby)
        self.assertIn('dotnet = Formula["dotnet@10"].opt_libexec', ruby)
        self.assertIn('write_env_script dotnet/"dotnet", %("#{libexec}/ArcticC.dll"), DOTNET_ROOT: dotnet', ruby)
        if shutil.which("ruby"):
            subprocess.run(["ruby", "-c", formula], timeout=15, check=True)
        if shutil.which("winget"):
            subprocess.run(["winget", "validate", "--manifest", manifests, "--disable-interactivity"],
                           timeout=60, check=True)

    @unittest.skipUnless(shutil.which("unzip"), "requires Info-ZIP unzip")
    def test_formula_unpacks_tool_even_when_staged_as_nupkg(self):
        data = self.generate()
        ruby = (self.out / data["formula"]).read_text(encoding="utf-8")
        # Exercise the actual formula arguments without evaluating Ruby or installing a tap.
        command = next(line.strip() for line in ruby.splitlines() if line.strip().startswith("system "))
        args = json.loads("[" + command.removeprefix("system ").replace("cached_download.to_s", "null") + "]")
        self.assertEqual(args[:3], ["unzip", "-q", None])
        args[2] = self.tool
        subprocess.run(args, cwd=self.out, check=True, timeout=15)
        self.assertIn('libexec.install Dir["package/tools/net10.0/any/*"]', ruby)
        files = self.out / "package/tools/net10.0/any"
        for name in ("ArcticC.dll", "ArcticC.deps.json", "ArcticC.runtimeconfig.json"):
            self.assertEqual((files / name).read_bytes(), b"example")
        self.assertFalse((self.out / "package/ArcticC.nuspec").exists())

    def test_refuse_to_overwrite_an_existing_submission(self):
        self.out.mkdir()
        with self.assertRaises(FileExistsError):
            self.generate()

    def test_missing_zip_entry(self):
        with zipfile.ZipFile(self.win, "w") as archive:
            archive.writestr("arcticc.exe", b"wrong folder")
        self.write_sums()
        with self.assertRaisesRegex(ValueError, "entries"):
            self.generate()
        self.assertFalse(self.out.exists())

    def test_wrong_version_or_alias(self):
        for args in ({"version": "0.0.1"}, {"name": "other"}):
            self.write_tool(**args)
            self.write_sums()
            with self.assertRaises(ValueError):
                self.generate()
        self.assertFalse(self.out.exists())

    def test_mismatched_hash(self):
        self.tool.write_bytes(b"tampered")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            self.generate()

    def test_unreliable_checksums(self):
        original = self.sums.read_text()
        for invalid in [original * 2, original.splitlines()[1], original + "unexpected\n"]:
            self.sums.write_text(invalid)
            with self.assertRaises(ValueError):
                self.generate()
        self.assertFalse(self.out.exists())

    def test_reject_unsafe_version(self):
        for version in ("../2.2.0", "2.2.0-rc", "2.2.0\n", "02.2.0", "2.2.0+build"):
            with self.assertRaisesRegex(ValueError, "stable"):
                prepare(self.assets, self.out, version)


if __name__ == "__main__":
    unittest.main()

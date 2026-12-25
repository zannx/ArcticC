# SPDX-License-Identifier: MIT
"""Verify that a CLI submission can be published by the reviewed static builder."""

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

if __package__:
    from . import registry
else:
    import registry


class CommunityCliTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        release = registry.HERE.parent / "ArcticC/bin/Release/net10.0/ArcticC.dll"
        cli = os.environ.get("ARCTICC_CLI") or (str(release) if release.exists() else shutil.which("arcticc"))
        if not cli:
            raise unittest.SkipTest("Set ARCTICC_CLI or build ArcticC in Release configuration")
        cls.cli = registry.compiler(cli)
        mirror = tempfile.TemporaryDirectory()
        cls.addClassCleanup(mirror.cleanup)
        cls.mirror = Path(mirror.name) / "registry"
        registry.publish_catalog(Path(mirror.name), cls.mirror, cls.cli)

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.output = self.root / "submissions"
        self.project = self.root / "library"
        self.src = self.project / "src"
        self.src.mkdir(parents=True)
        self.manifest = {"package": {"name": "weather", "version": "2.0.0"}, "packages": {"telemetry": "1.0.0"}}
        registry.write(self.project / "arcticc.json", self.manifest)
        notice = (registry.HERE / "LICENSE").read_text(encoding="utf-8").replace("ArcticC contributors", "Test Team")
        (self.project / "LICENSE").write_text(notice, encoding="utf-8", newline="\r\n")
        (self.src / "lib.arcticc").write_text(
            'import "./policy.arcticc" as policy;\n'
            'import "dep:telemetry" as telemetry;\n'
            'import "std:test" as test;\n'
            'test.require(false, "Do not execute the submission");\n'
            'export func make() { return telemetry.open(policy.high(), 21, 10); }\n',
            encoding="utf-8", newline="\r\n")
        (self.src / "policy.arcticc").write_text("export func high() { return 25; }\n", encoding="utf-8")
        (self.project / "private.txt").write_text("do not share", encoding="utf-8")
        self.options = ["pkg", "submit", "--repository", "https://github.com/example/weather",
                        "--revision", "abcd1234" * 5, "--summary", "Measure weather.", "--summary-sl", "Meri vreme.",
                        "--project", self.project, "--registry", self.mirror]

    def command(self, *args, error=False):
        result = subprocess.run([*self.cli, *args], capture_output=True, timeout=60, encoding="utf-8")
        self.assertEqual(2 if error else 0, result.returncode, result.stderr + result.stdout)
        return result.stderr if error else result.stdout

    def test_submit_build_and_install_round_trip(self):
        preview = self.command(*self.options, "--dry-run")
        self.assertFalse(self.output.exists())
        self.assertIn("policy.arcticc", preview)
        self.assertNotIn("private", preview)
        self.command(*self.options, "--output", self.output)
        folder = self.output / "weather/2.0.0"
        meta = registry.load(folder / "metadata.json")
        self.assertIn(meta["sha256"], preview)
        self.assertFalse((self.project / ".arcticc").exists())
        self.assertNotIn(b"\r", (folder / "src/lib.arcticc").read_bytes())
        self.assertEqual({"src", "LICENSE", "arcticc.json", "metadata.json"}, {f.name for f in folder.iterdir()})
        self.assertIn("already exists", self.command(*self.options, "--output", self.output, error=True))
        self.manifest["package"]["version"] = "2.0.1"
        registry.write(self.project / "arcticc.json", self.manifest)
        original = self.options[3]
        self.options[3] = "https://github.com/other/weather"
        self.assertIn("different repository", self.command(*self.options, "--output", self.output, error=True))
        self.assertFalse((folder.parent / "2.0.1").exists())
        self.options[3] = original
        self.manifest["package"]["version"] = "2.0.0"
        registry.write(self.project / "arcticc.json", self.manifest)

        published = self.root / "release"
        registry.publish_catalog(self.root, published, self.cli, self.output)
        mirror = ["--community", "--registry", published]
        self.assertIn("weather@2.0.0", self.command("pkg", "search", "vreme", *mirror))
        info = self.command("pkg", "info", "weather", *mirror)
        self.assertIn(meta["repository"] + "/tree/" + meta["revision"], info)
        self.assertIn(meta["sha256"], info)
        consumer = self.root / "app"
        self.command("install", "weather@2.0.0", "--sha256", meta["sha256"], "--project", consumer, *mirror)
        self.command("install", "--locked", "--project", consumer, *mirror)
        self.assertEqual(set(registry.load(consumer / "arcticc.lock.json")["packages"]),
                         {"series@1.0.0", "telemetry@1.0.0", "weather@2.0.0"})
        # Already published and owner takeover attempts must fail before staging.
        self.options[-1] = published
        self.assertIn("already exists", self.command(*self.options, "--dry-run", error=True))
        self.manifest["package"]["version"] = "2.0.1"
        registry.write(self.project / "arcticc.json", self.manifest)
        self.options[3] = "https://github.com/other/weather"
        self.assertIn("different repository", self.command(*self.options, "--dry-run", error=True))

    def test_reject_invalid_submissions_without_output(self):
        self.command(*self.options, "--output", self.src / "staging", error=True)
        self.assertFalse((self.src / "staging").exists())
        self.command(*self.options, "--output", self.output, "--dry-run", error=True)
        self.assertFalse(self.output.exists())
        for path, content in (
            (self.project / "LICENSE", "MIT"),
            (self.src / "lib.arcticc", "export func wrong() { return notDefined(); }"),
            (self.project / "arcticc.json", json.dumps(dict(self.manifest, packages={"unknown": "1.0.0"}))),
            (self.src / "unused.arcticc", "print(42);"),
        ):
            original = path.read_bytes() if path.exists() else None
            with self.subTest(path=path):
                path.write_text(content, encoding="utf-8")
                self.command(*self.options, "--output", self.output, error=True)
                self.assertFalse(self.output.exists())
            if original is not None:
                path.write_bytes(original)


if __name__ == "__main__":
    unittest.main()

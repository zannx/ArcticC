# SPDX-License-Identifier: MIT
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import registry
else:
    import registry


class IntakeTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.releases = self.root / "submissions"
        self.releases.mkdir()
        self.project = self.root / "library"
        (self.project / "src").mkdir(parents=True)
        self.manifest = {"package": {"name": "fixtures", "version": "2.0.0"}, "packages": {"telemetry": "1.0.0"}}
        registry.write(self.project / "arcticc.json", self.manifest)
        self.meta = dict(repository="https://github.com/example/fixtures", revision="1234abcd" * 5,
                         summary="Test library.", summary_sl="", license="MIT", sha256=None)
        license_text = (registry.HERE / "LICENSE").read_text(encoding="utf-8")
        (self.project / "LICENSE").write_text(license_text.replace("ArcticC contributors", "Example Team"))
        (self.project / "src/lib.arcticc").write_text(
            'import "./threshold.arcticc" as policy;\n'
            'import "dep:telemetry" as telemetry;\n'
            'import "std:test" as test;\n'
            'test.require(false, "Registry must never run submissions");\n'
            'export func make() {\n    return telemetry.open(policy.high(), 21, 10);\n}\n')
        (self.project / "src/threshold.arcticc").write_text("export func high() {\n    return 25;\n}\n")

    def cli(self):
        path = os.environ.get("ARCTICC_CLI")
        if not path:
            release = registry.HERE.parent / "ArcticC/bin/Release/net10.0/ArcticC.dll"
            path = str(release) if release.exists() else shutil.which("arcticc")
        if not path:
            self.skipTest("Set ARCTICC_CLI or build ArcticC in Release configuration")
        return registry.compiler(path)

    def test_submit_install_and_verify_locked_graph_without_execution(self):
        cli = self.cli()
        with patch.object(registry, "invoke", wraps=registry.invoke) as commands:
            release = registry.prepare(self.project, self.meta, cli, self.releases)
            self.assertEqual(self.releases / "fixtures/2.0.0", release)
            with self.assertRaisesRegex(ValueError, "already exists"):
                registry.prepare(self.project, self.meta, cli, self.releases)
            stage = self.root / "stage"
            output = stage / "registry"
            catalog = registry.publish_catalog(stage, output, cli, self.releases)
            for call in commands.call_args_list:
                self.assertIn(call.args[1], ("pkg", "check"))
                if call.args[1] == "pkg":
                    self.assertIn("--registry", call.args)
                    self.assertFalse(str(call.args[call.args.index("--registry") + 1]).startswith("http"))
        entry = catalog[-1]
        self.assertEqual(entry["author"], "example")
        self.assertEqual(entry["source"], self.meta["repository"] + "/tree/" + self.meta["revision"])
        self.assertEqual(entry["dependencies"], {"telemetry": "1.0.0"})
        self.assertFalse(entry["bundled"])
        archive = (output / "fixtures/2.0.0.json").read_bytes()
        self.assertEqual(hashlib.sha256(archive).hexdigest(), entry["sha256"])
        for text in json.loads(archive)["files"].values():
            self.assertEqual(text.count("Example Team"), 1)
        lock = registry.load(stage / "installed/fixtures/2.0.0/arcticc.lock.json")
        self.assertEqual(set(lock["packages"]), {"series@1.0.0", "telemetry@1.0.0", "fixtures@2.0.0"})
        self.assertEqual(lock["packages"]["fixtures@2.0.0"]["sha256"], entry["sha256"])
        (release / "src/threshold.arcticc").write_text("export func high() {\n    return 55;\n}\n")
        with self.assertRaisesRegex(ValueError, "digest mismatch"):
            registry.publish_catalog(self.root / "new", self.root / "reg", cli, self.releases)

    def test_missing_dependency_rejected_before_publication(self):
        self.manifest["packages"]["telemetry"] = "9.0.1"
        registry.write(self.project / "arcticc.json", self.manifest)
        with self.assertRaisesRegex(ValueError, "telemetry"):
            registry.prepare(self.project, self.meta, self.cli(), self.releases)
        self.assertFalse(list(self.releases.iterdir()))

    def test_trusted_units_example(self):
        # Exercise only this exact, reviewed first-party fixture.
        cli = self.cli()
        library = registry.RELEASES / "sensor-units/1.0.0"
        output = self.root / "registry"
        registry.snapshot(library, self.root / "units", embed_notice=True)
        registry.invoke(cli, "pkg", "publish", "--project", self.root / "units", "--registry", output)
        archive = (output / "sensor-units/1.0.0.json").read_bytes()
        self.assertEqual(hashlib.sha256(archive).hexdigest(),
                         "51da93f855f24cf5a941b7ad0877fef7a5ead66c2a0e9e2e9e0e8d4a1efbb48f")
        consumer = self.root / "consumer"
        registry.invoke(cli, "pkg", "add", "sensor-units@1.0.0", "--project", consumer, "--registry", output)
        check = consumer / "main.arcticc"
        check.write_text('import "dep:sensor-units" as u;\nimport "std:test" as test;\n'
                         'test.equal(u.toCelsius(32), 0);\ntest.equal(u.toFahrenheit(-40), -40);\n'
                         'test.equal(u.toKelvin(0), 273.15);\ntest.equal(u.toMps(u.toKmh(10)), 10);\n'
                         'test.equal(u.calibrate(50, 0, 20, 100, 40), 30);\n'
                         'test.equal(u.calibrate(5, 0, 20, 0, 40), null);\n')
        registry.invoke(cli, "run", check)

    def test_bad_metadata_or_takeover_rejected(self):
        with self.assertRaisesRegex(ValueError, "own public repository"):
            registry.metadata(dict(self.meta, repository=registry.UPSTREAM, revision=None), "fixtures", "2.0.0", {})
        with self.assertRaisesRegex(ValueError, "Reserved"):
            registry.metadata(self.meta, "sensor-units", "1.1.0", {})
        owners = {}
        registry.metadata(self.meta, "fixtures", "2.0.0", owners)
        for override in ({"repository": "https://github.com/other/repo"},
                         {"repository": "https://github.com/foo/../repo"},
                         {"repository": "https://example.com/a/b"},
                         {"revision": "main"}, {"summary": "bad\ntext"}, {"license": "unknown"}):
            with self.subTest(override=override), self.assertRaises(ValueError):
                registry.metadata(dict(self.meta, **override), "fixtures", "2.1.0", owners)

    def test_invalid_input_never_reaches_packager(self):
        for name in ("series", "telemetry", "../escape", "con"):
            self.manifest["package"]["name"] = name
            registry.write(self.project / "arcticc.json", self.manifest)
            with self.subTest(name=name), self.assertRaises(ValueError):
                registry.identity(self.project)
        (self.project / "arcticc.json").write_text('{"package": {}, "package": {}}')
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            registry.identity(self.project)
        (self.project / "LICENSE").write_text("MIT")
        with self.assertRaisesRegex(ValueError, "copyright"):
            registry.snapshot(self.project, self.root / "out")

    def test_source_links_rejected(self):
        if os.name == "nt":
            # Junctions exercise the reparse-point check without symlink privileges.
            import _winapi
            outside = self.root / "outside"
            outside.mkdir()
            _winapi.CreateJunction(str(outside), str(self.project / "src/link"))
        else:
            (self.project / "src/link.arcticc").symlink_to(self.project / "LICENSE")
        with self.assertRaisesRegex(ValueError, "ordinary"):
            registry.snapshot(self.project, self.root / "out")

    def test_release_history(self):
        def git(*args):
            return subprocess.check_output(["git", "-c", "user.name=Test", "-c", "user.email=a@example.invalid",
                                            "-c", "commit.gpgsign=false", *args], cwd=self.root, text=True).strip()

        git("init", "--quiet")
        library = self.root / "community/registry/test"
        for version in ("1.0.0", "1.1.0"):
            (library / version).mkdir(parents=True)
            (library / version / "metadata.json").write_text("{}")
            git("add", "community")
            git("commit", "-qm", version)
            if version == "1.0.0":
                base = git("rev-parse", "HEAD")
        registry.check_history(base, self.root)
        (library / "1.0.0/extra.json").write_text("{}")
        git("add", "community")
        git("commit", "-qm", "extra file in old release")
        with self.assertRaisesRegex(ValueError, "cannot change"):
            registry.check_history(base, self.root)


if __name__ == "__main__":
    unittest.main()

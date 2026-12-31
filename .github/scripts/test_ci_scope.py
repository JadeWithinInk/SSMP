import subprocess
import unittest
from pathlib import Path
from unittest.mock import patch
from xml.etree import ElementTree as ET

import ci_scope


ROOT = Path(__file__).resolve().parents[2]


class CacheTests(unittest.TestCase):
    def test_linked_files_do_not_change_dependency_inputs(self):
        project = ET.parse(ROOT / "ProtocolCheck/ProtocolCheck.csproj")
        self.assertIsNone(project.find(".//Compile"))
        self.assertIsNotNone(project.find("Import[@Project='LinkedSources.props']"))
        sources = ET.parse(ROOT / "ProtocolCheck/LinkedSources.props")
        self.assertTrue(sources.findall("ItemGroup/Compile"))
        self.assertEqual({node.tag for node in sources.iter()}, {"Project", "ItemGroup", "Compile"})
        for path in ["ProtocolCheck/LinkedSources.props", "ProtocolCheck/ProtocolCheck.csproj"]:
            self.assertEqual(ci_scope.checks([path]), {"protocol", "rules"})

    def test_main_warms_the_same_dependency_inputs(self):
        workflow = (ROOT / ".github/workflows/build.yml").read_text(encoding="utf-8")
        paths = workflow.split("    paths:\n", 1)[1].split("\n\n", 1)[0]
        cache = workflow.split("cache-dependency-path: |\n", 1)[1].split("\n\n", 1)[0]
        inputs = {line.strip() for line in cache.splitlines()}
        self.assertEqual(inputs, {"SSMP/packages.lock.json", "SSMP/nuget.config", "ProtocolCheck/ProtocolCheck.csproj"})
        self.assertEqual({line.strip().removeprefix("- ") for line in paths.splitlines()},
                         inputs | {".github/workflows/build.yml"})


class ScopeTests(unittest.TestCase):
    def test_docs_only(self):
        self.assertEqual(ci_scope.checks(["README.md", "docs/silk-combos.md", "installer/INSTALL.txt",
                                          "installer/README.md", "feedback/README.md", "CLAUDE.md"]), set())

    def test_embedded_changelog(self):
        before = b"# Log\n\n## [Unreleased]\n\n- Draft\n\n## [1.0.0] - 2026-12-01\n\n- Published\n"
        after = before.replace(b"- Draft", b"### New\n\n- Other")
        with patch("subprocess.check_output", side_effect=[before, after]):
            self.assertEqual(ci_scope.checks(["CHANGELOG.md"]), {"protocol"})
        with patch("subprocess.check_output", side_effect=[before, after]):
            self.assertEqual(ci_scope.checks(["installer/CHANGES.txt", "CHANGELOG.md"]), {"protocol", "changelog"})

        for changed in [after.replace(b"Published", b"Edited"), after.replace(b"# Log", b"# Notes"),
                        after.replace(b"Unreleased", b"Next"), after.replace(b"### New", b"## [1.0.1] - 2026-12-02"),
                        after.replace(b"### New", b"## [Unreleased]"), b""]:
            with self.subTest(changed=changed), patch("subprocess.check_output", side_effect=[before, changed]):
                self.assertEqual(ci_scope.checks(["CHANGELOG.md"]), {"protocol", "changelog"})

    @patch("subprocess.check_output", side_effect=subprocess.CalledProcessError(1, "git"))
    def test_missing_changelog_blob_keeps_checks(self, read):
        self.assertEqual(ci_scope.checks(["CHANGELOG.md"]), {"protocol", "changelog"})

    def test_independent_checks(self):
        for path, check in [
            ("SSMP/Resource/data.json", "protocol"),
            ("ProtocolCheck/Program.cs", "protocol"),
            ("MMS/Program.cs", "mms"),
            ("tools/test_example.py", "tools"),
            ("feedback/server.py", "feedback"),
            ("feedback/test_server.py", "feedback"),
            (".github/scripts/nexus_package.py", "nexus"),
            (".github/scripts/nexus_sync.py", "nexus"),
            (".github/scripts/test_nexus.py", "nexus"),
            (".github/workflows/nexus.yml", "nexus"),
            ("installer/CHANGES.txt", "changelog"),
            ("installer/github-release-notes.md", "changelog"),
            ("installer/release-changelog.ps1", "changelog"),
            ("installer/test-release-changelog.ps1", "changelog"),
            ("installer/test-release-zip.ps1", "zip"),
            ("installer/upload-nexus.ps1", "changelog"),
        ]:
            with self.subTest(path=path):
                self.assertEqual(ci_scope.checks([path, "README.en.md"]), {check})

    def test_mixed_changes(self):
        self.assertEqual(ci_scope.checks(["installer/upload-github.ps1"]), {"zip", "changelog"})
        self.assertEqual(ci_scope.checks(["SSMP/a.cs", "MMS/b.cs", "tools/c.py"]), {"protocol", "mms", "tools"})
        self.assertEqual(ci_scope.checks(["feedback/server.py", ".github/scripts/nexus_sync.py", "SSMP/a.cs",
                                          "installer/CHANGES.txt"]),
                         {"feedback", "nexus", "protocol", "changelog"})

    def test_shared_or_unknown_changes(self):
        full = {"solution", "rules", "protocol", "tools", "feedback", "nexus", "changelog", "zip"}
        for path in ["SSMP.sln", ".github/workflows/build.yml", "Directory.Build.props", "new/file",
                     ".github/workflows/publish.yml", ".github/scripts/ci_scope.py"]:
            with self.subTest(path=path):
                self.assertEqual(ci_scope.checks(["MMS/b.cs", path]), full)
                self.assertEqual(ci_scope.checks([path, "MMS/b.cs"]), full)

    @patch("subprocess.check_output", return_value=b"SSMP/old\nname.cs\0feedback/new name.py\0MMS/deleted.cs\0")
    def test_rename_and_deletion(self, diff):
        self.assertEqual(ci_scope.checks(ci_scope.changed_paths()), {"protocol", "mms", "feedback"})
        diff.assert_called_once_with(["git", "diff", "--no-renames", "--name-only", "-z", "HEAD^1", "HEAD"])

    @patch("subprocess.check_output", side_effect=subprocess.CalledProcessError(1, "git"))
    def test_failed_diff_stops_checks(self, diff):
        with self.assertRaises(subprocess.CalledProcessError):
            ci_scope.changed_paths()

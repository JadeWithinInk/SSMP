import subprocess
import unittest
from unittest.mock import patch

import ci_scope


class ScopeTests(unittest.TestCase):
    def test_docs_only(self):
        self.assertEqual(ci_scope.checks(["README.md", "docs/silk-combos.md", "installer/INSTALL.txt"]), set())

    def test_embedded_changelog(self):
        self.assertEqual(ci_scope.checks(["CHANGELOG.md"]), {"protocol"})

    def test_independent_checks(self):
        for path, check in [
            ("SSMP/Resource/data.json", "protocol"),
            ("ProtocolCheck/Program.cs", "protocol"),
            ("MMS/Program.cs", "mms"),
            ("tools/test_example.py", "tools"),
        ]:
            with self.subTest(path=path):
                self.assertEqual(ci_scope.checks([path, "README.en.md"]), {check})

    def test_mixed_changes(self):
        self.assertEqual(ci_scope.checks(["SSMP/a.cs", "MMS/b.cs", "tools/c.py"]), {"protocol", "mms", "tools"})

    def test_shared_or_unknown_changes(self):
        for path in ["SSMP.sln", ".github/workflows/build.yml", "Directory.Build.props", "new/file"]:
            with self.subTest(path=path):
                self.assertEqual(ci_scope.checks(["MMS/b.cs", path]), {"solution", "protocol", "tools"})

    @patch("subprocess.check_output", return_value=b"SSMP/old\nname.cs\0docs/new name.cs\0MMS/deleted.cs\0")
    def test_rename_and_deletion(self, diff):
        self.assertEqual(ci_scope.checks(ci_scope.changed_paths()), {"protocol", "mms"})
        diff.assert_called_once_with(["git", "diff", "--no-renames", "--name-only", "-z", "HEAD^1", "HEAD"])

    @patch("subprocess.check_output", side_effect=subprocess.CalledProcessError(1, "git"))
    def test_failed_diff_stops_checks(self, diff):
        with self.assertRaises(subprocess.CalledProcessError):
            ci_scope.changed_paths()

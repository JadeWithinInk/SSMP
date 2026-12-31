import io
import os
import unittest
from datetime import date
from unittest.mock import Mock, patch
from zipfile import ZipFile

import nexus_package as pkg
import nexus_sync as nx


class PackageTests(unittest.TestCase):
    def setUp(self):
        self.sha = "a" * 40
        self.files = {
            "SSMP/SSMP.dll": b"MZ0.7.1.0+" + self.sha.encode(),
            "SSMP/BouncyCastle.Cryptography.dll": b"MZdependency",
            "LICENSE": b"GNU LESSER GENERAL PUBLIC LICENSE",
            "LICENSE-BouncyCastle.md": b"Permission granted",
            "BepInEx_win_x64_5.4.23.6/winhttp.dll": b"loader",
            "INSTALL.bat": b"installer",
        }

    def build(self, sha=None, digest=None):
        stream = io.BytesIO()
        with ZipFile(stream, "w") as archive:
            for path, data in self.files.items():
                archive.writestr("silksong-coop-mod-0.7.1/" + path, data)
        raw = stream.getvalue()
        return pkg.package("0.7.1", sha or self.sha, date(2026, 12, 12), raw,
                           {"size": len(raw), "digest": digest or "sha256:" + pkg.digest(raw)})

    def test_plugin_layout(self):
        with ZipFile(io.BytesIO(self.build())) as archive:
            self.assertEqual(set(archive.namelist()), {pkg.BASE + name for name in
                             ["SSMP.dll", "BouncyCastle.Cryptography.dll", "LICENSE", "LICENSE-BouncyCastle.md",
                              "README.txt"]})
            readme = archive.read(pkg.BASE + "README.txt")
            self.assertIn(b"https://github.com/JadeWithinInk/Silksong-Multiplayer/tree/" + self.sha.encode(), readme)

    def test_legacy_cosmetics_stay_out_of_plugin_zip(self):
        current = self.build()
        self.files["PlayerColor/game/BepInEx/plugins/silksong_PlayerColor.dll"] = b"old plugin"
        self.files["PlayerColor/game/Hollow Knight Silksong_Data/Mods/Mask/Knight/atlas0.png"] = b"old mask"
        self.assertEqual(current, self.build())

    def test_mismatch(self):
        with self.assertRaisesRegex(SystemExit, "SHA-256"):
            self.build(digest="incorrect")
        with self.assertRaisesRegex(SystemExit, "stamp"):
            self.build(sha="b" * 40)
        self.files["SSMP/Extra.dll"] = b"new dependency"
        with self.assertRaisesRegex(SystemExit, "dependencies"):
            self.build()

    @patch.dict(os.environ, GITHUB_EVENT_NAME="workflow_run", RELEASE_TAG="v0.7.1", RELEASE_SHA="b" * 40)
    @patch("nexus_package.gh")
    def test_unrelated_release_cannot_trigger_upload(self, gh):
        gh.side_effect = ['{"tag_name":"v0.7.1","prerelease":false,"draft":false}', '{"sha":"' + self.sha + '"}']
        with self.assertRaisesRegex(SystemExit, "Trigger"):
            pkg.prepare()


@patch("nexus_sync.time.sleep")
@patch("nexus_sync.HTTPSConnection")
class RequestTests(unittest.TestCase):
    def test_read_recovers_after_disconnect_and_gateway_error(self, connection, sleep):
        unavailable = Mock(status=503)
        unavailable.getheader.return_value = None
        ok = Mock(status=200)
        ok.read.return_value = b"ready"
        ok.getheader.return_value = "etag"
        connection.return_value.getresponse.side_effect = [ConnectionResetError(), unavailable, ok]
        self.assertEqual(nx.request("GET", nx.API, None, {}), (b"ready", "etag"))
        self.assertEqual([call.args[0] for call in sleep.call_args_list], [1, 2])
        self.assertEqual(connection.return_value.close.call_count, 3)

    def test_read_stops_after_three_timeouts(self, connection, sleep):
        connection.return_value.request.side_effect = TimeoutError()
        with self.assertRaisesRegex(SystemExit, "TimeoutError"):
            nx.request("GET", nx.API, None, {})
        self.assertEqual(connection.return_value.request.call_count, 3)
        self.assertEqual(sleep.call_count, 2)

    def test_no_replay_for_writes_permanent_errors_or_retry_after(self, connection, sleep):
        busy = Mock(status=503)
        busy.getheader.return_value = "120"
        gateway = Mock(status=502)
        gateway.getheader.return_value = None
        for method, failure in [("POST", TimeoutError()), ("PUT", gateway), ("GET", busy),
                                ("PATCH", ConnectionResetError()), ("GET", Mock(status=403))]:
            with self.subTest(method=method):
                connection.reset_mock()
                connection.return_value.getresponse.side_effect = [failure]
                with self.assertRaises(SystemExit):
                    nx.request(method, nx.API, None, {})
                connection.return_value.request.assert_called_once()
                sleep.assert_not_called()


class SyncTests(unittest.TestCase):
    def setUp(self):
        self.previous = {"id": "100", "version": "0.7.0", "category": "main", "name": "SSMP",
                         "file": {"id": nx.FILE}, "security_scan_status": "cleared", "size_in_bytes": 3}
        self.mod = {"id": nx.MOD, "game_id": "8136", "game_scoped_id": "1482", "status": "published",
                    "main_file_version": self.previous, "version": "0.7.0", "uploader": {"id": "59782771"},
                    "description": "[b]SSMP 0.7.0 – Shared Save[/b]\r\n<br />Other 0.7.0 text"}
        self.files = [{"id": nx.FILE, "is_active": True}]
        self.team = [{"mod": {"id": nx.MOD}, "affiliation": "owner"}]
        self.upload_state = "available"
        self.writes = []
        self.api = patch("nexus_sync.api", side_effect=self.call)
        self.api.start()
        self.addCleanup(self.api.stop)

    def call(self, path, method="GET", data=None):
        if method == "GET":
            return {"/team-mods?game_id=8136&page_size=100": {"mods": self.team},
                    nx.PAGE: self.mod, f"/mods/{nx.MOD}/files": {"mod_files": self.files},
                    nx.VERSIONS: {"versions": [self.mod["main_file_version"]]},
                    "/uploads/session": {"state": self.upload_state}}[path]
        self.writes.append((path, method, data))
        if path == "/uploads/multipart":
            return {"id": "session", "user": self.mod["uploader"], "part_size_bytes": 2,
                    "part_presigned_urls": ["first", "last"], "complete_presigned_url": "finish"}
        if path == "/uploads/session/finalise":
            return {}
        if path == nx.VERSIONS:
            self.mod["version"] = data["version"]
            self.mod["main_file_version"] = dict(self.previous, version=data["version"], id="101")
            return {}
        if path == f"/mods/{nx.MOD}" and method == "PATCH":
            self.mod.update(data)
            return {}
        self.fail(path)

    def test_description_only_touches_release_references(self):
        body = ("[url=https://github.com/JadeWithinInk/SSMP/tree/v0.7.0]Version 0.7.0 source and build scripts[/url] "
                "https://github.com/JadeWithinInk/SSMP/commits/v0.7.0/ 同一分支的 0.7.0 正式版")
        migrated = body.replace("JadeWithinInk/SSMP", "JadeWithinInk/Silksong-Multiplayer")
        for source in (body, migrated):
            self.assertEqual(nx.description_for(source, "0.7.10"), migrated.replace("0.7.0", "0.7.10"))
        custom = "BepInEx 5.4.23.6 / changelog 0.7.0 / https://github.com/Candy-649/SSMP/tree/v0.7.0"
        self.assertEqual(nx.description_for(custom, "0.7.10"), custom)

    def test_no_write(self):
        self.assertEqual(nx.sync("0.7.0", b"abc", True), "Existing version verified")
        self.assertEqual(nx.sync("0.7.10", b"abc", False), "Would upload a new version")
        with self.assertRaisesRegex(SystemExit, "downgrade"):
            nx.sync("0.6.99", b"abc", True)
        with self.assertRaisesRegex(SystemExit, "size"):
            nx.sync("0.7.0", b"changed", True)
        self.assertFalse(self.writes)

    def test_wrong_target(self):
        for obj, field in [(self.team[0], "affiliation"), (self.mod, "id"), (self.files[0], "id"),
                           (self.mod, "status"), (self.previous, "security_scan_status")]:
            with patch.dict(obj, {field: "unexpected"}), self.assertRaises(SystemExit):
                nx.sync("0.7.1", b"abc", True)
        self.assertFalse(self.writes)

    def test_read_only_checks_scan_before_proposing_upload(self):
        for state in ("pending", "quarantined"):
            with self.subTest(state=state), patch.dict(self.previous, security_scan_status=state):
                with self.assertRaisesRegex(SystemExit, "scanning"):
                    nx.sync("0.7.1", b"abc", False)
        self.assertFalse(self.writes)

    @patch("nexus_sync.time.sleep")
    def test_pending_scan_waits_only_between_polls(self, sleep):
        self.previous["security_scan_status"] = "pending"
        with self.assertRaisesRegex(SystemExit, "not cleared yet"):
            nx.sync("0.7.0", b"abc", True)
        self.assertEqual(sleep.call_count, 47)
        self.assertFalse(self.writes)

    @patch("nexus_sync.time.sleep")
    @patch("nexus_sync.storage")
    def test_upload_timeout_does_not_register_a_version(self, storage, sleep):
        storage.side_effect = [(b"", '"a"'), (b"", '"b"'), (b"<CompleteMultipartUploadResult/>", None)]
        self.upload_state = "pending"
        with self.assertRaisesRegex(SystemExit, "still processing"):
            nx.sync("0.7.1", b"abc", True)
        self.assertEqual(sleep.call_count, 35)
        self.assertEqual([w[0] for w in self.writes], ["/uploads/multipart", "/uploads/session/finalise"])

    @patch("nexus_sync.storage")
    def test_multipart_update_and_rerun(self, storage):
        storage.side_effect = [(b"", '"a"'), (b"", '"b"'), (b"<CompleteMultipartUploadResult/>", None)]
        self.assertEqual(nx.sync("0.7.1", b"abc", True), "Uploaded and verified, description updated")
        self.assertEqual(nx.sync("0.7.1", b"abc", True), "Existing version verified")
        self.assertEqual([c.args[2] for c in storage.call_args_list[:2]], [b"ab", b"c"])
        self.assertIn(b'<ETag>"b"</ETag>', storage.call_args_list[2].args[2])
        self.assertEqual([w[0] for w in self.writes],
                         ["/uploads/multipart", "/uploads/session/finalise", nx.VERSIONS, f"/mods/{nx.MOD}"])
        fields = self.writes[2][2]
        self.assertEqual(fields["previous_version_id"], "100")
        self.assertTrue(fields["update_mod_version"] and fields["show_requirements_pop_up"])
        self.assertFalse(fields["allow_mod_manager_download"])
        self.assertEqual(self.mod["description"], "[b]SSMP 0.7.1 – Shared Save[/b]\nOther 0.7.0 text")

    @patch("nexus_sync.storage", return_value=(b"<Error/>", '"a"'))
    def test_failed_transfer_never_registers_version(self, storage):
        with self.assertRaisesRegex(SystemExit, "incomplete"):
            nx.sync("0.7.1", b"abc", True)
        self.assertEqual(len(self.writes), 1)

    @patch("nexus_sync.upload")
    def test_concurrent_change(self, upload):
        upload.side_effect = lambda *args: self.previous.update(id="another")
        with self.assertRaisesRegex(SystemExit, "changed"):
            nx.sync("0.7.1", b"abc", True)
        self.assertFalse(self.writes)

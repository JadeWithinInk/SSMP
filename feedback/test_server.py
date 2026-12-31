import http.client
import io
import json
import os
import subprocess
import sys
import tempfile
import threading
import unittest
import zipfile
from pathlib import Path
from unittest.mock import Mock, patch

import notifications
import server


def packet(**changes):
    fields = dict(id="a" * 32, description="被抓住了", diagnostics="Scene: Aqueduct_03", session="", upload="")
    fields.update(changes)
    return json.dumps(fields).encode()


def legacy_packet(data=b"", **changes):
    fields = dict(id="a" * 32, description="被抓住了", diagnostics="", session="", logs=0)
    fields.update(changes)
    meta = json.dumps(fields).encode()
    return len(meta).to_bytes(4, "big") + meta + data


class FakeGitHub:
    def __init__(self):
        self.issues = []
        self.request = Mock(return_value=[])

    def create(self, payload):
        self.issues.append(payload)
        return len(self.issues)

    def find(self, receipt, created):
        return next((i for i, item in enumerate(self.issues, 1) if receipt in item["body"]), None)


class TestGists(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name)
        self.store = server.Reports(self.path, FakeGitHub())
        self.addCleanup(self.store.db.close)
        self.service = server.Service(("127.0.0.1", 0), server.Handler)
        self.addCleanup(self.service.server_close)
        self.service.reports = self.store
        self.service.timeout = 3
        self.enterContext(patch.dict(os.environ, SSMP_GIST_TOKEN="test-gist", SSMP_GITHUB_TOKEN="test-issue"))
        self.https = self.enterContext(patch("http.client.HTTPSConnection")).return_value
        self.gist = {"id": "ab" * 16, "public": False}
        self.response(201, self.gist)
        self.log = {"name": "ssmp-2026-12-25_12-45-23.log", "content": "合成日志 🐛\r\n尾行"}
        self.data = {"id": "c" * 32, "consent": True, "files": [self.log]}

    def response(self, status, result):
        response = self.https.getresponse.return_value
        response.status = status
        response.read.return_value = json.dumps(result).encode()

    def post(self, body=None, path="/v1/gists", **headers):
        raw = body if body is not None else json.dumps(self.data, ensure_ascii=False).encode()
        result = []

        def upload():
            conn = http.client.HTTPConnection(*self.service.server_address, timeout=3)
            try:
                conn.request("POST", path, raw, {"Content-Type": "application/json; charset=utf-8", **headers})
                response = conn.getresponse()
                result.append((response.status, json.loads(response.read())))
            finally:
                conn.close()

        thread = threading.Thread(target=upload)
        thread.start()
        self.service.handle_request()
        thread.join()
        return result[0]

    def test_legacy_http(self):
        headers = {"Content-Type": "application/octet-stream"}
        stream = io.BytesIO()
        with zipfile.ZipFile(stream, "w") as out:
            out.writestr("ssmp-2026-12-25_12-45-23.log", "private trace")
        for raw in (legacy_packet(stream.getvalue(), logs=1), legacy_packet(logs=1),
                    legacy_packet(stream.getvalue()), legacy_packet(logs=False), legacy_packet(session="f" * 32)):
            self.assertEqual(self.post(raw, path="/v1/reports", **headers)[0], 400)
        self.assertFalse(list(self.path.glob("*.zip")))
        self.assertFalse(self.store.github.issues)
        self.assertEqual(self.post(legacy_packet(), path="/v1/reports", **headers),
                         (200, {"issue": 1}))
        self.assertIn("未附日志", self.store.github.issues[0]["body"])

    def test_quick_report_with_gist(self):
        self.assertEqual(self.post()[0], 200)

        def report(**changes):
            fields = dict(id="d" * 32, description="卡住", diagnostics="", session="f" * 32,
                          upload=self.data["id"], email="test@example.org")
            fields.update(changes)
            return self.post(json.dumps(fields).encode(), path="/v1/reports")

        for upload in ("", None, "../", self.gist["id"], "a" * 32):
            self.assertEqual(report(upload=upload)[0], 400)
        self.assertEqual(report(logs=1)[0], 400)
        self.assertEqual(report(gist="https://example.org")[0], 400)
        self.assertFalse(self.store.github.issues)
        self.assertEqual(report(), (200, {"issue": 1, "email": False}))
        self.assertEqual(report(), (200, {"issue": 1, "email": False}))
        self.assertEqual(len(self.store.github.issues), 1)
        body = self.store.github.issues[0]["body"]
        self.assertIn("https://gist.github.com/" + self.gist["id"], body)
        for private in (self.data["id"], "f" * 32, "test@example.org", "合成日志", "私有日志"):
            self.assertNotIn(private, body)
        self.assertEqual(self.store.related(1)[0]["gist"], self.gist["id"])
        self.assertEqual(report(id="b" * 32, upload="", session="")[0], 200)
        self.assertIn("未附日志", self.store.github.issues[1]["body"])
        self.assertEqual(len(self.store.related(1)), 1)
        self.assertFalse(list(self.path.glob("*.zip")))
        with patch("time.time", return_value=server.time.time() + server.RETENTION):
            self.assertEqual(report(id="e" * 32)[0], 400)

    def test_queued_report_reuses_gist_after_restart(self):
        self.assertEqual(self.post()[0], 200)
        data = packet(upload=self.data["id"])
        github = self.store.github
        with patch.object(github, "create", side_effect=TimeoutError):
            queued = self.store.submit(data)
        self.assertEqual(queued["issue"], 0)
        self.store.db.close()
        self.store = self.service.reports = server.Reports(self.path, github)
        self.addCleanup(self.store.db.close)
        self.assertEqual(self.store.submit(data), queued)
        with patch("time.time", return_value=server.time.time() + 180):
            self.store.maintain()
        self.assertEqual(self.store.submit(data), {"issue": 1})
        self.assertEqual(len(github.issues), 1)
        self.assertIn("https://gist.github.com/" + self.gist["id"], github.issues[0]["body"])
        self.assertEqual(self.store.related(queued["receipt"])[0]["gist"], self.gist["id"])
        self.https.request.assert_called_once()
        self.assertFalse(list(self.path.glob("*.zip")))

    def test_forward_only_and_deduplicate(self):
        self.data["files"] += [dict(self.log, name=f"ssmp-2026-12-25_12-45-23-{n}.log") for n in (2, 21)]
        for _ in range(2):
            self.assertEqual(self.post(), (200, {"id": self.gist["id"]}))
        self.https.request.assert_called_once()
        method, path, body, headers = self.https.request.call_args.args
        self.assertEqual((method, path, headers["Authorization"]), ("POST", "/gists", "Bearer test-gist"))
        payload = json.loads(body)
        self.assertIs(payload["public"], False)
        self.assertNotIn(self.data["id"], payload["description"])
        self.assertEqual(payload["files"], {file["name"]: {"content": file["content"]} for file in self.data["files"]})
        self.assertFalse(self.store.github.issues)
        self.assertFalse(list(self.path.glob("*.zip")))
        self.assertNotIn("合成日志", str(list(self.store.db.iterdump())))

    def test_full_size_json(self):
        self.log["content"] = '\\\\""\\\"🐛\r\n'
        remaining = 8 * 1024 * 1024 - len(json.dumps(self.data, ensure_ascii=False).encode())
        self.log["content"] += "z" * remaining
        self.assertEqual(self.post(), (200, {"id": self.gist["id"]}))
        payload = json.loads(self.https.request.call_args.args[2])
        self.assertEqual(payload["files"][self.log["name"]]["content"], self.log["content"])

    def test_invalid_and_disabled(self):
        for changes in (dict(consent=False), dict(consent=1), dict(id=""), dict(email="x@example.org"),
                        dict(files=[]), dict(files=[self.log] * 4), dict(files=[self.log] * 2),
                        dict(files=[dict(self.log, name="../" + self.log["name"])]),
                        dict(files=[dict(self.log, name="ssmp-2026-02-30_12-45-23.log")]),
                        dict(files=[dict(self.log, name="ssmp-2026-12-25_12-45-23-22.log")]),
                        dict(files=[dict(self.log, content="\0")]), dict(files=[dict(self.log, content=42)]),
                        dict(files=[dict(self.log, content="\ud800")]), dict(files=[dict(self.log, extra=True)])):
            with self.subTest(changes=changes):
                self.assertEqual(self.post(json.dumps({**self.data, **changes}).encode())[0], 400)
        for raw in (b"\xff", b"[" * 1000, b'{"consent":false,' + json.dumps(self.data).encode()[1:], b"[0," * 1000):
            self.assertEqual(self.post(raw)[0], 400)
        for name, value in (("Content-Type", "text/plain"), ("Content-Type", "application/json;charset=utf-16"),
                            ("Content-Encoding", "gzip"), ("Transfer-Encoding", "chunked")):
            self.assertEqual(self.post(**{name: value})[0], 400)
        self.assertEqual(self.post(**{"Content-Length": str(8 * 1024 * 1024 + 1)})[0], 413)
        os.environ.pop("SSMP_GIST_TOKEN")
        self.assertEqual(self.post()[0], 503)
        self.assertEqual(self.store.submit(packet()), {"issue": 1})
        self.https.request.assert_not_called()

    def test_timeout_recover_and_expire(self):
        with patch.object(self.https, "getresponse", side_effect=TimeoutError):
            self.assertEqual(self.post()[0], 503)
            self.assertEqual(self.post()[0], 503)
            self.https.request.assert_called_once()
        description = json.loads(self.https.request.call_args.args[2])["description"]
        self.response(200, [dict(self.gist, description=description)])
        self.store.db.close()
        self.store = self.service.reports = server.Reports(self.path, FakeGitHub())
        self.addCleanup(self.store.db.close)
        now = int(server.time.time())
        with patch("time.time", return_value=now + 180):
            self.store.maintain()
            self.assertEqual(self.post(), (200, {"id": self.gist["id"]}))
        self.assertEqual([call.args[0] for call in self.https.request.call_args_list], ["POST", "GET"])
        with patch("time.time", return_value=now + server.RETENTION):
            with patch.dict(os.environ, SSMP_GIST_TOKEN=""):
                self.store.maintain()
                self.assertEqual(self.https.request.call_count, 2)
            self.response(503, {})
            self.store.maintain()
            self.assertEqual(self.https.request.call_args.args[:2], ("DELETE", "/gists/" + self.gist["id"]))
            self.assertEqual(self.store.db.execute("SELECT count(*) FROM gists").fetchone()[0], 1)
        with patch("time.time", return_value=now + server.RETENTION + 3600):
            self.response(204, {})
            self.store.maintain()
            self.assertEqual(self.store.db.execute("SELECT count(*) FROM gists").fetchone()[0], 0)

    def test_only_retry_after_confirmed_absence(self):
        self.response(503, {})
        self.assertEqual(self.post()[0], 503)
        now = int(server.time.time())
        with patch("time.time", return_value=now + 180):
            self.store.maintain()
            self.assertEqual(self.post()[0], 503)
        with patch("time.time", return_value=now + 3780):
            self.response(200, [])
            self.store.maintain()
            self.response(201, self.gist)
            self.assertEqual(self.post(), (200, {"id": self.gist["id"]}))
        self.assertEqual([call.args[0] for call in self.https.request.call_args_list], ["POST", "GET", "GET", "POST"])

    def test_rate_limit_and_invalid_response(self):
        for n in range(6):
            self.data["id"] = f"{n:032x}"
            self.assertEqual(self.post()[0], 200)
        self.data["id"] = "a" * 32
        self.assertEqual(self.post()[0], 429)
        self.response(201, {"id": "../../", "public": False})
        self.assertEqual(self.post(**{"X-Real-IP": "127.0.0.2"})[0], 503)
        self.assertEqual(self.store.submit(packet(), "127.0.0.1"), {"issue": 1})


class TestFeedback(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name)
        self.github = FakeGitHub()
        self.store = server.Reports(self.path, self.github)
        self.addCleanup(self.store.db.close)

    def test_privacy_and_related(self):
        def attached(key, session="b" * 32, **fields):
            ref = key * 32
            with self.store.db:
                self.store.db.execute("INSERT INTO gists(id,created,gist) VALUES (?,?,?)",
                                      (ref, int(server.time.time()), key * 31 + "9"))
            return packet(id=key * 32, upload=ref, session=session, **fields)

        first = attached("a", description="@team <img src='a'> ![x](url) ~~~ closes #22", diagnostics="\n```\n@someone")
        self.assertEqual(self.store.submit(first), {"issue": 1})
        self.assertEqual(self.store.submit(first), {"issue": 1})
        self.assertEqual(self.store.submit(attached("c")), {"issue": 2})
        self.store.submit(attached("d", session="e" * 32))
        for private in ("private trace", "a" * 32, "b" * 32, "@team", "@someone", "<img", "#22", "~~~", "!["):
            self.assertNotIn(private, str(self.github.issues[0]))
        self.assertEqual([row["issue"] for row in self.store.related(1)], [1, 2])
        self.assertFalse(list(self.path.glob("*.zip")))
        self.assertEqual([row["gist"] for row in self.store.related(1)], ["a" * 31 + "9", "c" * 31 + "9"])

    def test_opt_out(self):
        for key in ("1", "2"):
            self.store.submit(packet(id=key * 32, diagnostics=""))
        self.assertNotIn("Aqueduct", str(self.github.issues))
        self.assertFalse(list(self.path.glob("*.zip")))
        self.assertEqual(len(self.store.related(1)), 1)
        self.assertIn("未附日志", self.github.issues[0]["body"])

    def test_email_optional(self):
        raw = packet(email="player+ssmp@example.org")
        self.assertEqual(self.store.submit(raw), {"issue": 1, "email": False})
        self.assertNotIn("example.org", str(self.github.issues))

    def test_email_private(self):
        self.store.mail_enabled = True
        address = "player+ssmp@example.org"
        raw = packet(email=address, description="帮助 " + address, diagnostics=address.upper())
        self.assertEqual(self.store.submit(raw), {"issue": 1})
        self.assertEqual(self.store.submit(raw), {"issue": 1})
        self.assertNotIn("example.org", str(self.github.issues).lower())
        rows = self.store.db.execute("SELECT * FROM subscriptions").fetchall()
        self.assertEqual(len(rows), 1)
        self.assertEqual(rows[0]["email"], address)
        for key in ("token", "unsubscribe"):
            self.assertRegex(rows[0][key], "^[a-f0-9]{64}$")
            self.assertNotIn(rows[0][key], str(self.github.issues))
        self.assertNotEqual(rows[0]["token"], rows[0]["unsubscribe"])
        self.assertNotIn(address, str([dict(row) for row in self.store.related(1)]))

    def test_mail_validation_and_limits(self):
        self.store.mail_enabled = True
        for invalid in (None, 5, "", "a@", "a@b", "a b@example.org", "x@example.org\r\nBcc: y@example.org",
                        "a@-example.org", "x@a-.com", "x@x..org", "ü@example.org", "x@a.1", "a..b@a.org",
                        "x" * 65 + "@example.org", "x@" + "a" * 64 + ".org", "x@" + "a." * 125 + "org"):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                self.store.submit(packet(email=invalid))
        for i in range(4):
            answer = self.store.submit(packet(id=f"{i:032x}", email="x@Example.org" if i else "X@example.org"))
            self.assertEqual(answer, {"issue": i + 1} if i < 3 else {"issue": 4, "email": False})
        self.assertEqual(self.store.db.execute("SELECT count(*) FROM subscriptions").fetchone()[0], 3)
        self.assertEqual(self.store.submit(packet(id="0" * 32, email="new@example.org")), {"issue": 1, "email": False})

    def invite(self):
        self.store.mail_enabled = True
        self.store.submit(packet(email="x@example.org"))
        self.now = int(server.time.time())
        self.send = Mock()
        self.assertTrue(self.work())
        self.assertEqual(self.send.call_count, 1)
        self.github.request.assert_not_called()
        row = self.store.db.execute("SELECT * FROM subscriptions").fetchone()
        address, subject, body = self.send.call_args.args
        self.assertEqual(address, "x@example.org")
        self.assertIn("#1", subject)
        self.assertIn("/confirm/" + row["token"], body)
        self.assertIn("/unsubscribe/" + row["unsubscribe"], body)
        for private in ("被抓住了", "Aqueduct", "private trace", row["receipt"]):
            self.assertNotIn(private, body)
        self.send.reset_mock()
        return row

    def work(self, seconds=0):
        return notifications.work(self.store.db, self.github, self.send, self.now + seconds)

    def test_mail_confirm_and_unsubscribe_http(self):
        row = self.invite()
        self.assertFalse(self.work(600))
        self.assertFalse(self.store.mail_action("confirm", row["receipt"]))
        self.assertFalse(self.store.mail_action("confirm", row["unsubscribe"]))
        with server.Service(("127.0.0.1", 0), server.Handler) as service:
            service.reports = self.store
            service.timeout = 3

            def request(action, key, data=None):
                response = []

                def browser():
                    conn = http.client.HTTPConnection(*service.server_address, timeout=3)
                    try:
                        conn.request("GET" if data is None else "POST", f"/v1/mail/{action}/{key}", data,
                                     {"Content-Type": "application/x-www-form-urlencoded"})
                        result = conn.getresponse()
                        response.append((result.status, result.read().decode()))
                    finally:
                        conn.close()

                thread = threading.Thread(target=browser)
                thread.start()
                service.handle_request()
                thread.join()
                status, html = response[0]
                self.assertNotIn(row["email"], html)
                self.assertNotIn(key, html)
                return status

            self.assertEqual(request("confirm", row["token"]), 200)
            self.assertEqual(request("confirm", row["token"], "action=unsubscribe"), 400)
            self.assertFalse(self.work(300))
            self.assertEqual(request("confirm", row["token"], "action=confirm"), 200)
            self.assertEqual(request("confirm", row["token"], "action=confirm"), 410)
            self.assertEqual(request("unsubscribe", row["unsubscribe"]), 200)
            self.assertTrue(self.work(300))
            self.assertEqual(request("unsubscribe", row["unsubscribe"], "action=unsubscribe"), 200)
            self.assertFalse(self.work(1200))
            self.send.assert_not_called()
            self.assertIsNone(self.store.db.execute("SELECT * FROM subscriptions").fetchone())
            self.assertEqual(len(self.store.related(1)), 1)

    def test_mail_timeline(self):
        row = self.invite()
        self.assertTrue(self.store.mail_action("confirm", row["token"]))
        comment = dict(event="commented", id=1, user={"login": "JadeWithinInk"}, body="请关闭另一个插件",
                       created_at=server.datetime.fromtimestamp(self.now, server.timezone.utc).isoformat())
        other = dict(comment, id=2, user={"login": "someone"}, body="无关内容", author_association="NONE")
        events = [comment, other]
        self.github.request.return_value = events
        self.assertTrue(self.work())
        self.send.assert_not_called()
        events.append(dict(event="closed", id=1))
        self.assertTrue(self.work(61))
        self.assertEqual(self.send.call_count, 1)
        address, subject, body = self.send.call_args.args
        self.assertIn("已关闭", subject)
        self.assertIn(comment["body"], body)
        self.assertNotIn(other["body"], body)
        self.assertIn("/unsubscribe/" + row["unsubscribe"], body)
        self.assertNotIn(row["token"], body)
        self.store.db.close()
        self.store = server.Reports(self.path, self.github, True)
        self.addCleanup(self.store.db.close)
        self.assertTrue(self.work(400))
        self.assertEqual(self.send.call_count, 1)
        self.github.request.side_effect = [[other] * 100, [comment, dict(event="reopened", id=3)]]
        self.assertTrue(self.work(800))
        self.assertEqual(self.send.call_count, 2)
        self.assertIn("重新打开", self.send.call_args.args[1])
        self.assertNotIn(comment["body"], self.send.call_args.args[2])

    def test_mail_deferred_issue_and_failures(self):
        self.store.mail_enabled = True
        self.now = int(server.time.time()) + 150
        self.send = Mock(side_effect=OSError)
        with patch.object(self.github, "create", side_effect=TimeoutError):
            answer = self.store.submit(packet(email="x@example.org"))
        self.assertEqual(answer["issue"], 0)
        self.assertFalse(self.work())
        with patch("time.time", return_value=self.now):
            self.store.maintain()
        self.assertTrue(self.work())
        self.assertFalse(self.work(30))
        self.send.side_effect = None
        self.assertTrue(self.work(61))
        row = self.store.db.execute("SELECT * FROM subscriptions").fetchone()
        self.assertEqual(row["invited"], self.now + 61)
        self.assertTrue(self.store.mail_action("confirm", row["token"]))
        self.github.request.side_effect = TimeoutError
        self.assertTrue(self.work(90))
        self.github.request.side_effect = None
        self.github.request.return_value = [dict(event="closed", id=23)]
        self.send.side_effect = OSError
        self.assertTrue(self.work(160))
        self.send.side_effect = None
        self.assertTrue(self.work(300))
        self.assertIn("关闭", self.send.call_args.args[1])
        self.assertEqual(self.send.call_count, 4)
        self.assertTrue(self.work(700))
        self.assertEqual(self.send.call_count, 4)

    def test_mail_expiry(self):
        row = self.invite()
        with patch("time.time", return_value=self.now + 48 * 3600):
            self.assertFalse(self.store.mail_action("confirm", row["token"]))
            self.store.maintain()
        self.assertIsNone(self.store.db.execute("SELECT * FROM subscriptions").fetchone())
        self.store.submit(packet(id="b" * 32, email="x@example.org"))
        with patch("time.time", return_value=self.now + 31 * 86400):
            self.store.maintain()
        self.assertIsNone(self.store.db.execute("SELECT * FROM subscriptions").fetchone())

    def test_mail_transport(self):
        with patch.dict(os.environ, {}, clear=True), patch("smtplib.SMTP_SSL") as smtp:
            self.assertFalse(server.mail_configured())
            os.environ.update(SSMP_SMTP_HOST="smtp.example.org", SSMP_SMTP_USER="notice@example.org",
                              SSMP_SMTP_PASSWORD="test")
            self.assertTrue(server.mail_configured())
            notifications.smtp_send("player@example.org", "SSMP 反馈 #1", "收到回复")
            self.assertEqual(smtp.call_args.args, ("smtp.example.org", 465))
            client = smtp.return_value.__enter__.return_value
            client.login.assert_called_once_with("notice@example.org", "test")
            self.assertEqual(client.send_message.call_args.kwargs["to_addrs"], ["player@example.org"])
            self.assertIn("收到回复", client.send_message.call_args.args[0].get_content())
            os.environ["SSMP_SMTP_PORT"] = "65536"
            self.assertFalse(server.mail_configured())

    def test_worker_and_concurrent_unsubscribe(self):
        self.store.mail_enabled = True
        self.store.submit(packet(email="x@example.org"))
        stop = Mock()
        stop.wait.side_effect = [False, True]
        with patch.object(notifications, "smtp_send") as send:
            server.deliver_mail(self.path, self.github, stop)
            send.assert_called_once()
            row = self.store.db.execute("SELECT * FROM subscriptions").fetchone()
            self.assertTrue(self.store.mail_action("confirm", row["token"]))

            def while_checking(path):
                self.assertTrue(self.store.mail_action("unsubscribe", row["unsubscribe"]))
                return [dict(event="closed", id=1)]

            stop.wait.side_effect = [False, True]
            self.github.request.side_effect = while_checking
            server.deliver_mail(self.path, self.github, stop)
            self.github.request.assert_called_once_with("/repos/JadeWithinInk/Silksong-Multiplayer/issues/1/timeline?per_page=100&page=1")
            send.assert_called_once()

    def test_isolated_service_import_and_gist_lookup(self):
        row = self.invite()
        upload = "2" * 32
        gist = "3" * 32
        with self.store.db:
            self.store.db.execute("INSERT INTO gists(id,created,gist) VALUES (?,?,?)", (upload, self.now, gist))
        self.store.submit(packet(id="b" * 32, upload=upload))
        result = subprocess.run([sys.executable, "-I", "-B", server.__file__, "related", "1"],
                                cwd=self.path, env={**os.environ, "STATE_DIRECTORY": str(self.path)},
                                capture_output=True, check=True, timeout=10)
        self.assertTrue(result.stdout.startswith(b"1 "))
        self.assertTrue(result.stdout.strip().endswith(b" -"))
        related = subprocess.run([sys.executable, "-I", "-B", server.__file__, "related", "2"],
                                 cwd=self.path, env={**os.environ, "STATE_DIRECTORY": str(self.path)},
                                 capture_output=True, check=True, timeout=10)
        self.assertIn(("https://gist.github.com/" + gist).encode(), related.stdout)
        self.assertNotIn(upload.encode(), related.stdout)
        for key in ("email", "token", "unsubscribe"):
            self.assertNotIn(row[key].encode(), result.stdout + result.stderr)

    def test_historical_zip_expires_without_upload(self):
        now = int(server.time.time())
        receipt = "1" * 16
        old = self.path / (receipt + ".zip")
        old.write_bytes(b"historical private data")
        with self.store.db:
            self.store.db.execute("""INSERT INTO reports(id,receipt,created,session,bytes,issue)
                                     VALUES (?,?,?,'',?,1)""", ("a" * 32, receipt, now, old.stat().st_size))
        with patch("time.time", return_value=now + server.RETENTION - 3600):
            self.store.maintain()
            self.assertTrue(old.exists())
            self.assertIsNone(self.store.related(1)[0]["gist"])
        with patch("time.time", return_value=now + server.RETENTION):
            self.store.maintain()
        self.assertFalse(old.exists())
        self.assertFalse(self.github.issues)

    def test_reject_invalid(self):
        for raw in (b"", b"\xff" * 4, packet(description=" "), packet(description="x" * 501),
                    packet(logs=True), packet(logs=0), packet(upload=1), packet(id="../bad"), packet(extra="x"),
                    packet(session="b" * 32), packet(upload="0" * 32), packet() + b"extra",
                    packet().replace(b'"upload":', b'"upload":"", "upload":')):
            with self.assertRaises(ValueError):
                self.store.submit(raw)
        self.assertFalse(self.github.issues)
        self.assertFalse(list(self.path.glob("*.zip")))

    def test_timeout_after_publish(self):
        original = self.github.create

        def delayed_response(payload):
            original(payload)
            raise TimeoutError

        with patch.object(self.github, "create", delayed_response):
            queued = self.store.submit(packet())
        self.assertRegex(queued["receipt"], "^[a-f0-9]{16}$")
        self.assertEqual(self.store.related(queued["receipt"])[0]["issue"], 0)
        self.assertEqual(queued, self.store.submit(packet()))
        self.store.db.close()
        self.store = server.Reports(self.path, self.github)
        self.addCleanup(self.store.db.close)
        with patch("time.time", return_value=server.time.time() + 3600):
            self.store.maintain()
        self.assertEqual(self.store.submit(packet()), {"issue": 1})
        self.assertEqual(len(self.github.issues), 1)
        self.assertEqual(self.store.related(queued["receipt"])[0]["issue"], 1)

    def test_retry_and_rate_limit(self):
        with patch.object(self.github, "create", side_effect=OSError):
            pending = self.store.submit(packet(), "1")
        self.assertEqual(pending["issue"], 0)
        with patch("time.time", return_value=server.time.time() + 3600):
            self.store.maintain()
            self.assertEqual(self.store.submit(packet(), "1"), {"issue": 1})
            for n in range(6):
                self.store.submit(packet(id=f"{n:032x}"), "1")
            with self.assertRaises(server.Busy):
                self.store.submit(packet(id="f" * 32), "1")
            self.assertEqual(self.store.submit(packet(id="f" * 32), "2"), {"issue": 8})

    def test_ambiguous_response_check(self):
        receipt = "b" * 16
        github = server.GitHub()
        first_page = [{"number": i, "body": None} for i in range(100)]
        found = {"number": 101, "body": f"<!-- ssmp-report:{receipt} -->"}
        with patch.object(github, "request", side_effect=[first_page, [found]]):
            self.assertEqual(github.find(receipt, 0), 101)

    def test_quota_and_cleanup(self):
        with patch.object(server, "MAX_HOURLY", 1):
            self.store.submit(packet())
            with self.assertRaises(server.Busy):
                self.store.submit(packet(id="c" * 32))
        with patch("time.time", return_value=server.time.time() + 31 * 86400):
            self.store.maintain()
        self.assertFalse(list(self.path.glob("*.zip")))
        self.assertEqual(self.store.related(1), [])


if __name__ == "__main__":
    if sys.argv[1:2] == ["smoke"]:
        os.environ.pop("SSMP_GIST_TOKEN", None)
        with tempfile.TemporaryDirectory() as root:
            server.serve(server.Reports(Path(root), FakeGitHub()), int(sys.argv[2]) if len(sys.argv) > 2 else 18737)
    else:
        unittest.main()

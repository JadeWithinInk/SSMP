import io
import json
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

import server


def archive(names=("ssmp-2026-12-25_12-45-23.log",), content=b"private trace"):
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, "w", zipfile.ZIP_DEFLATED) as out:
        for name in names:
            out.writestr(name, content)
    return stream.getvalue()


def packet(data=None, **changes):
    fields = dict(id="a" * 32, description="被抓住了", diagnostics="Scene: Aqueduct_03", session="b" * 32, logs=1)
    fields.update(changes)
    meta = json.dumps(fields).encode()
    return len(meta).to_bytes(4, "big") + meta + (archive() if data is None else data)


class FakeGitHub:
    def __init__(self):
        self.issues = []

    def create(self, payload):
        self.issues.append(payload)
        return len(self.issues)

    def find(self, receipt, created):
        return next((i for i, item in enumerate(self.issues, 1) if receipt in item["body"]), None)


class TestFeedback(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name)
        self.github = FakeGitHub()
        self.store = server.Reports(self.path, self.github)
        self.addCleanup(self.store.db.close)

    def test_privacy_and_related(self):
        first = packet(description="@team <img src='a'> ![x](url) ~~~ closes #22", diagnostics="\n```\n@someone")
        self.assertEqual(self.store.submit(first), {"issue": 1})
        self.assertEqual(self.store.submit(first), {"issue": 1})
        self.assertEqual(self.store.submit(packet(id="c" * 32)), {"issue": 2})
        self.store.submit(packet(id="d" * 32, session="e" * 32))
        for private in ("private trace", "a" * 32, "b" * 32, "@team", "@someone", "<img", "#22", "~~~", "!["):
            self.assertNotIn(private, str(self.github.issues[0]))
        self.assertEqual([row["issue"] for row in self.store.related(1)], [1, 2])
        self.assertEqual(len(list(self.path.glob("*.zip"))), 3)

    def test_opt_out(self):
        for key in ("1", "2"):
            self.store.submit(packet(b"", id=key * 32, diagnostics="", logs=0, session=""))
        self.assertNotIn("Aqueduct", str(self.github.issues))
        self.assertFalse(list(self.path.glob("*.zip")))
        self.assertEqual(len(self.store.related(1)), 1)
        self.assertIn("未附日志", self.github.issues[0]["body"])

    def test_original_logs_remain_private(self):
        data = archive([f"ssmp-2026-12-25_12-45-2{i}.log" for i in range(3)],
                       b"Username: SyntheticPlayer\r\nchat: test\n" + b"x" * 70000)
        self.store.submit(packet(data, logs=3, diagnostics=""))
        self.assertEqual(next(self.path.glob("*.zip")).read_bytes(), data)
        body = self.github.issues[0]["body"]
        self.assertIn("已收到 3 份私有日志", body)
        for private in ("SyntheticPlayer", ".log", "chat:", "SSMP 诊断", "b" * 32):
            self.assertNotIn(private, body)

    def test_reject_invalid(self):
        for raw in (b"", b"\xff" * 4, packet(description=" "), packet(description="x" * 501),
                    packet(logs=True), packet(logs=0), packet(logs=4), packet(id="../bad"), packet(extra="x"),
                    packet(b"", logs=0), packet(b"corrupt"), packet(archive(["../ssmp-2026-12-25_12-45-23.log"])),
                    packet(archive(["secret.txt"])), packet(archive(content=b"\x00")), packet(archive()[:-1])):
            with self.assertRaises(ValueError):
                self.store.submit(raw)
        with patch.object(server, "MAX_EXPANDED", 5), self.assertRaises(ValueError):
            self.store.submit(packet())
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
        with tempfile.TemporaryDirectory() as root:
            server.serve(server.Reports(Path(root), FakeGitHub()), int(sys.argv[2]) if len(sys.argv) > 2 else 18737)
    else:
        unittest.main()

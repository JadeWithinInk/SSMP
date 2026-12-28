import http.client
import io
import json
import os
import re
import secrets
import shutil
import sqlite3
import struct
import sys
import time
import zipfile
import zlib
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path


MAX_META = 16384
MAX_ZIP = 24_000_000
MAX_EXPANDED = 256 * 1024 * 1024
MAX_HOURLY = 30
RETENTION = 30 * 86400
ISSUES = "/repos/JadeWithinInk/SSMP/issues"
STATE = Path(os.environ.get("STATE_DIRECTORY", "/var/lib/ssmp-feedback"))


class Busy(Exception):
    pass


def validate_zip(data, count):
    if not count and not data:
        return
    if not count or not 22 <= len(data) <= MAX_ZIP:
        raise ValueError
    signature, disk, start, entries, total, size, offset, comment = struct.unpack_from("<4s4H2IH", data, len(data) - 22)
    if (signature != b"PK\x05\x06" or disk or start or entries != count or total != count or comment
            or size > 1024 * count or offset + size + 22 != len(data)):
        raise ValueError
    try:
        with zipfile.ZipFile(io.BytesIO(data)) as logs:
            if (len(logs.infolist()) != count or len(set(logs.namelist())) != count
                    or sum(item.file_size for item in logs.infolist()) > MAX_EXPANDED):
                raise ValueError
            for item in logs.infolist():
                if (not re.fullmatch(r"ssmp-[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}(?:-[0-9]+)?\.log",
                                     item.orig_filename)
                        or item.flag_bits & 1 or item.external_attr >> 28 not in (0, 8)
                        or item.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED)):
                    raise ValueError
                with logs.open(item) as stream, io.TextIOWrapper(stream, encoding="utf-8") as text:
                    while chunk := text.read(65536):
                        if "\0" in chunk:
                            raise ValueError
    except (zipfile.BadZipFile, RuntimeError, OSError, EOFError, struct.error, zlib.error, LookupError) as error:
        raise ValueError from error


def unpack(raw):
    size = int.from_bytes(raw[:4], "big")
    if not 0 < size <= MAX_META or len(raw) < size + 4:
        raise ValueError
    try:
        meta = json.loads(raw[4:4 + size].decode("utf-8"))
    except RecursionError as error:
        raise ValueError from error
    if (type(meta) is not dict or set(meta) != {"id", "description", "diagnostics", "session", "logs"}
            or type(meta["logs"]) is not int or not 0 <= meta["logs"] <= 3):
        raise ValueError
    for key in ("id", "description", "diagnostics", "session"):
        if not isinstance(meta[key], str) or "\0" in meta[key]:
            raise ValueError
        meta[key].encode("utf-8")
    if (not re.fullmatch("[a-f0-9]{32}", meta["id"]) or not meta["description"].strip()
            or len(meta["description"]) > 500 or len(meta["diagnostics"]) > 8192
            or meta["session"] and (not meta["logs"] or not re.fullmatch("[a-f0-9]{32}", meta["session"]))):
        raise ValueError
    return meta, raw[4 + size:]


def issue_payload(meta, receipt):
    def plain(text):
        text = re.sub(r"[\x00-\x09\x0b-\x1f\u202a-\u202e\u2066-\u2069]", " ", text)
        text = re.sub(r"(?i)[a-f0-9]{32,}|(?:github_pat_|gh[pousr]_)\w+", "[redacted]", text)
        return text.translate(str.maketrans("@#<>\x60~!", "＠＃＜＞｀～！")).strip()

    description = plain(meta["description"])
    title = re.sub(r"[^\w ,，。！？、()（）-]", " ", description)[:80].strip() or "游戏内反馈"
    body = "来自游戏内的玩家反馈\n\n\x60\x60\x60text\n" + description + "\n\x60\x60\x60"
    if meta["diagnostics"]:
        body += "\n\n### SSMP 诊断\n\n\x60\x60\x60text\n" + plain(meta["diagnostics"]) + "\n\x60\x60\x60"
    body += f"\n\n已收到 {meta['logs']} 份私有日志，仅维护者可查看。" if meta["logs"] else "\n\n未附日志。"
    return {"title": "[Bug] " + title, "body": body + f"\n\n<!-- ssmp-report:{receipt} -->"}


class GitHub:
    def request(self, path, payload=None):
        token = os.environ.get("SSMP_GITHUB_TOKEN", "").strip()
        if not token:
            raise OSError("GitHub unavailable")
        connection = http.client.HTTPSConnection("api.github.com", timeout=8)
        try:
            headers = {"Authorization": "Bearer " + token, "User-Agent": "SSMP-Feedback",
                       "Content-Type": "application/json", "Accept": "application/vnd.github+json"}
            connection.request("POST" if payload else "GET", path, json.dumps(payload) if payload else None, headers)
            response = connection.getresponse()
            if response.status != (201 if payload else 200):
                print("GitHub HTTP", response.status, file=sys.stderr)
                raise OSError("GitHub unavailable")
            return json.loads(response.read(8 * 1024 * 1024))
        finally:
            connection.close()

    def create(self, payload):
        return self.request(ISSUES, payload)["number"]

    def find(self, receipt, created):
        since = datetime.fromtimestamp(created - 60, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        for page in range(1, 6):
            items = self.request(f"{ISSUES}?state=all&per_page=100&since={since}&page={page}")
            for item in items:
                if f"<!-- ssmp-report:{receipt} -->" in (item.get("body") or "") and "pull_request" not in item:
                    return item["number"]
            if len(items) < 100:
                return None
        raise OSError("Incomplete GitHub response")


class Reports:
    def __init__(self, root, github):
        self.root = root
        self.github = github
        self.db = sqlite3.connect(root / "feedback.sqlite3")
        self.db.row_factory = sqlite3.Row
        self.db.execute("PRAGMA secure_delete=ON")
        self.db.execute("""CREATE TABLE IF NOT EXISTS reports (
            id TEXT PRIMARY KEY, receipt TEXT UNIQUE, created INTEGER, session TEXT, bytes INTEGER,
            payload TEXT, issue INTEGER DEFAULT 0, retry INTEGER DEFAULT 0, attempts INTEGER DEFAULT 0)""")
        self.cleanup = 0
        self.accepted = {}

    def submit(self, raw, address=None):
        meta, data = unpack(raw)
        old = self.db.execute("SELECT * FROM reports WHERE id=?", (meta["id"],)).fetchone()
        if old:
            return {"issue": old["issue"]} if old["issue"] else {"issue": 0, "receipt": old["receipt"]}
        now = int(time.time())
        recent = [t for t in self.accepted.get(address, ()) if t > now - 3600]
        hourly, daily, used = self.db.execute(
            "SELECT sum(created>?), sum(created>?), sum(bytes) FROM reports", (now - 3600, now - 86400)
        ).fetchone()
        if (len(recent) >= 6 or (hourly or 0) >= MAX_HOURLY or (daily or 0) >= 120 or (used or 0) + len(data) > 2_000_000_000
                or shutil.disk_usage(self.root).free < 1024 ** 3):
            raise Busy
        validate_zip(data, meta["logs"])
        receipt = secrets.token_hex(8)
        if data:
            with (self.root / (receipt + ".zip")).open("xb") as stream:
                stream.write(data)
                stream.flush()
                os.fsync(stream.fileno())
        with self.db:
            self.db.execute("INSERT INTO reports(id, receipt, created, session, bytes, payload) VALUES (?, ?, ?, ?, ?, ?)",
                            (meta["id"], receipt, now, meta["session"], len(data), json.dumps(issue_payload(meta, receipt))))
        self.accepted[address] = recent + [now]
        issue = self.publish(receipt)
        return {"issue": issue} if issue else {"issue": 0, "receipt": receipt}

    def publish(self, receipt):
        row = self.db.execute("SELECT * FROM reports WHERE receipt=?", (receipt,)).fetchone()
        with self.db:
            retry = int(time.time()) + min(3600, 120 * 2 ** min(row["attempts"], 5))
            self.db.execute("UPDATE reports SET attempts=attempts+1, retry=? WHERE receipt=?", (retry, receipt))
        try:
            issue = self.github.find(receipt, row["created"]) if row["attempts"] else None
            if not issue:
                issue = self.github.create(json.loads(row["payload"]))
            if type(issue) is not int or issue <= 0:
                return 0
        except (OSError, http.client.HTTPException, ValueError, KeyError, TypeError):
            return 0
        with self.db:
            self.db.execute("UPDATE reports SET issue=?, payload=NULL WHERE receipt=?", (issue, receipt))
        return issue

    def maintain(self):
        now = int(time.time())
        if now >= self.cleanup:
            with self.db:
                self.db.execute("DELETE FROM reports WHERE created <= ?", (now - RETENTION,))
            keep = {row[0] for row in self.db.execute("SELECT receipt FROM reports WHERE bytes>0")}
            for path in self.root.glob("*.zip"):
                if path.stem not in keep and re.fullmatch("[a-f0-9]{16}", path.stem):
                    path.unlink(missing_ok=True)
            self.accepted = {key: times for key, times in self.accepted.items() if times[-1] > now - 3600}
            self.cleanup = now + 600
        pending = self.db.execute(
            "SELECT receipt FROM reports WHERE issue=0 AND retry<=? ORDER BY retry LIMIT 1", (now,)
        ).fetchone()
        if pending:
            self.publish(pending[0])

    def related(self, reference):
        reference = str(reference)
        row = self.db.execute("SELECT receipt, session FROM reports WHERE receipt=?", (reference,)).fetchone()
        if not row and re.fullmatch("[1-9][0-9]{0,9}", reference):
            row = self.db.execute("SELECT receipt, session FROM reports WHERE issue=?", (int(reference),)).fetchone()
        if not row:
            return []
        return self.db.execute("""SELECT issue, receipt, created, bytes FROM reports
            WHERE receipt=? OR (session<>'' AND session=?) ORDER BY created, rowid""", tuple(row)).fetchall()


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, status, result=None):
        data = json.dumps(result or {}).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.path == "/healthz":
            return self.reply(200, {"ok": True})
        self.reply(404)

    def do_POST(self):
        if self.path != "/v1/reports":
            return self.reply(404)
        try:
            size = int(self.headers.get("Content-Length", "0"))
            if (not 4 < size <= 4 + MAX_META + MAX_ZIP or "Transfer-Encoding" in self.headers
                    or self.headers.get_content_type() != "application/octet-stream"):
                return self.reply(400)
            self.connection.settimeout(15)
            raw = self.rfile.read(size)
            if len(raw) != size:
                return self.reply(400)
            result = self.server.reports.submit(raw, self.headers.get("X-Real-IP", self.client_address[0]))
        except ValueError:
            return self.reply(400)
        except Busy:
            return self.reply(429)
        except (OSError, sqlite3.Error):
            return self.reply(503)
        self.reply(200 if result["issue"] else 202, result)


class Service(HTTPServer):
    def service_actions(self):
        self.reports.maintain()


def serve(reports, port=18736):
    with Service(("127.0.0.1", port), Handler) as service:
        service.reports = reports
        service.serve_forever(1)


if __name__ == "__main__":
    os.umask(0o077)
    store = Reports(STATE, GitHub())
    if len(sys.argv) == 1:
        serve(store)
    elif len(sys.argv) == 3 and sys.argv[1] == "related":
        for row in store.related(sys.argv[2]):
            print(row["issue"] or row["receipt"], datetime.fromtimestamp(row["created"], timezone.utc).isoformat(),
                  STATE / (row["receipt"] + ".zip") if row["bytes"] else "-")
    else:
        sys.exit("Usage: server.py [related ISSUE_OR_RECEIPT]")

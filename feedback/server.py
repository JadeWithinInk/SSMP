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
import threading
import time
import zipfile
import zlib
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

if sys.flags.isolated:
    sys.path.insert(0, str(Path(__file__).resolve().parent))
import gists
import notifications


MAX_META = 16384
MAX_ZIP = 24_000_000
MAX_EXPANDED = 256 * 1024 * 1024
MAX_HOURLY = 30
RETENTION = 30 * 86400
ISSUES = "/repos/JadeWithinInk/SSMP/issues"
STATE = Path(os.environ.get("STATE_DIRECTORY", "/var/lib/ssmp-feedback"))
MAIL_PATH = re.compile(r"/v1/mail/(confirm|unsubscribe)/([0-9a-f]{64})")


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


def valid_email(value):
    if not isinstance(value, str) or not value.isascii() or len(value) > 254:
        return False
    local, _, domain = value.partition("@")
    labels = domain.split(".")
    return (len(local) <= 64 and all(re.fullmatch(r"[a-zA-Z0-9!#$%&'*+/=?^_`{|}~-]+", part)
                                     for part in local.split("."))
            and len(labels) >= 2
            and all(re.fullmatch(r"[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?", part) for part in labels)
            and (labels[-1].lower().startswith("xn--") or len(labels[-1]) >= 2 and labels[-1].isalpha()))


def unpack(raw, legacy):
    size = int.from_bytes(raw[:4], "big") if legacy else len(raw)
    offset = 4 if legacy else 0
    if not 0 < size <= MAX_META or len(raw) < size + offset:
        raise ValueError
    try:
        meta = json.loads(raw[offset:offset + size].decode("utf-8"), object_pairs_hook=gists.unique_object)
    except RecursionError as error:
        raise ValueError from error
    fields = {"id", "description", "diagnostics", "session", "logs" if legacy else "upload"}
    if (type(meta) is not dict or set(meta) - {"email"} != fields
            or "email" in meta and not valid_email(meta["email"])):
        raise ValueError
    if legacy:
        if type(meta["logs"]) is not int or not 0 <= meta["logs"] <= 3:
            raise ValueError
        meta["upload"] = ""
    elif not isinstance(meta["upload"], str) or not re.fullmatch("(?:[0-9a-f]{32})?", meta["upload"]):
        raise ValueError
    for key in ("id", "description", "diagnostics", "session"):
        if not isinstance(meta[key], str) or "\0" in meta[key]:
            raise ValueError
        meta[key].encode("utf-8")
    if (not re.fullmatch("[a-f0-9]{32}", meta["id"]) or not meta["description"].strip()
            or len(meta["description"]) > 500 or len(meta["diagnostics"]) > 8192
            or meta["session"] and (not (meta["upload"] or meta.get("logs")) or not re.fullmatch("[a-f0-9]{32}", meta["session"]))):
        raise ValueError
    return meta, raw[offset + size:]


def issue_payload(meta, receipt, gist):
    def plain(text):
        if "email" in meta:
            text = re.sub(re.escape(meta["email"]), "[邮箱已隐藏]", text, flags=re.IGNORECASE)
        text = re.sub(r"[\x00-\x09\x0b-\x1f\u202a-\u202e\u2066-\u2069]", " ", text)
        text = re.sub(r"(?i)[a-f0-9]{32,}|(?:github_pat_|gh[pousr]_)\w+", "[redacted]", text)
        return text.translate(str.maketrans("@#<>\x60~!", "＠＃＜＞｀～！")).strip()

    description = plain(meta["description"])
    title = re.sub(r"[^\w ,，。！？、()（）-]", " ", description)[:80].strip() or "游戏内反馈"
    body = "来自游戏内的玩家反馈\n\n\x60\x60\x60text\n" + description + "\n\x60\x60\x60"
    if meta["diagnostics"]:
        body += "\n\n### SSMP 诊断\n\n\x60\x60\x60text\n" + plain(meta["diagnostics"]) + "\n\x60\x60\x60"
    if gist:
        body += f"\n\n[SSMP 原始日志](https://gist.github.com/{gist})（上传 30 天后计划删除）"
    elif meta.get("logs"):
        body += f"\n\n已收到 {meta['logs']} 份私有日志，仅维护者可查看。"
    else:
        body += "\n\n未附日志。"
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
    def __init__(self, root, github, mail_enabled=False):
        self.root = root
        self.github = github
        self.mail_enabled = mail_enabled
        self.db = sqlite3.connect(root / "feedback.sqlite3")
        self.db.row_factory = sqlite3.Row
        self.db.execute("PRAGMA secure_delete=ON")
        self.db.execute("PRAGMA foreign_keys=ON")
        self.db.execute("""CREATE TABLE IF NOT EXISTS reports (
            id TEXT PRIMARY KEY, receipt TEXT UNIQUE, created INTEGER, session TEXT, bytes INTEGER,
            payload TEXT, issue INTEGER DEFAULT 0, retry INTEGER DEFAULT 0, attempts INTEGER DEFAULT 0)""")
        self.db.execute("""CREATE TABLE IF NOT EXISTS subscriptions (
            receipt TEXT PRIMARY KEY REFERENCES reports(receipt) ON DELETE CASCADE,
            email TEXT NOT NULL COLLATE NOCASE, token TEXT UNIQUE, unsubscribe TEXT UNIQUE NOT NULL,
            confirmed INTEGER DEFAULT 0, invited INTEGER DEFAULT 0, cursor TEXT NOT NULL DEFAULT '[]',
            due INTEGER DEFAULT 0, failures INTEGER DEFAULT 0)""")
        self.cleanup = 0
        self.accepted = {}
        self.gists = gists.Gists(self.db, RETENTION)
        self.db.execute("""CREATE TABLE IF NOT EXISTS report_gists (
            receipt TEXT PRIMARY KEY REFERENCES reports(receipt) ON DELETE CASCADE,
            upload TEXT NOT NULL REFERENCES gists(id) ON DELETE CASCADE)""")
        self.db.execute("CREATE INDEX IF NOT EXISTS report_upload ON report_gists(upload)")

    def result(self, receipt, issue, email):
        result = {"issue": issue} if issue else {"issue": 0, "receipt": receipt}
        if email and not self.db.execute("SELECT 1 FROM subscriptions WHERE receipt=? AND email=?",
                                         (receipt, email)).fetchone():
            result["email"] = False
        return result

    def submit(self, raw, address=None, *, legacy=True):
        meta, data = unpack(raw, legacy)
        email = meta.get("email")
        old = self.db.execute("SELECT * FROM reports WHERE id=?", (meta["id"],)).fetchone()
        if old:
            return self.result(old["receipt"], old["issue"], email)
        now = int(time.time())
        recent = [t for t in self.accepted.get(address, ()) if t > now - 3600]
        hourly, daily, used = self.db.execute(
            "SELECT sum(created>?), sum(created>?), sum(bytes) FROM reports", (now - 3600, now - 86400)
        ).fetchone()
        if (len(recent) >= 6 or (hourly or 0) >= MAX_HOURLY or (daily or 0) >= 120 or (used or 0) + len(data) > 2_000_000_000
                or shutil.disk_usage(self.root).free < 1024 ** 3):
            raise Busy
        if legacy:
            validate_zip(data, meta["logs"])
        gist = self.gists.resolve(meta["upload"], now) if meta["upload"] else None
        receipt = secrets.token_hex(8)
        if data:
            with (self.root / (receipt + ".zip")).open("xb") as stream:
                stream.write(data)
                stream.flush()
                os.fsync(stream.fileno())
        with self.db:
            self.db.execute("INSERT INTO reports(id, receipt, created, session, bytes, payload) VALUES (?, ?, ?, ?, ?, ?)",
                            (meta["id"], receipt, now, meta["session"], len(data), json.dumps(issue_payload(meta, receipt, gist))))
            if gist:
                self.db.execute("INSERT INTO report_gists(receipt,upload) VALUES (?,?)", (receipt, meta["upload"]))
            if email and self.mail_enabled:
                count = self.db.execute("""SELECT count(*) FROM subscriptions JOIN reports USING(receipt)
                    WHERE email=? AND created>?""", (email, now - 3600)).fetchone()[0]
                if count < 3:
                    self.db.execute("INSERT INTO subscriptions(receipt,email,token,unsubscribe) VALUES (?,?,?,?)",
                                    (receipt, email, secrets.token_hex(32), secrets.token_hex(32)))
        self.accepted[address] = recent + [now]
        issue = self.publish(receipt)
        return self.result(receipt, issue, email)

    def mail_action(self, action, token):
        now = int(time.time())
        with self.db:
            if action == "unsubscribe":
                return self.db.execute("DELETE FROM subscriptions WHERE unsubscribe=?", (token,)).rowcount == 1
            if action == "confirm":
                return self.db.execute("""UPDATE subscriptions SET confirmed=1, token=NULL, due=0, failures=0
                    WHERE token=? AND invited>0 AND invited>? AND confirmed=0 AND receipt IN
                    (SELECT receipt FROM reports WHERE created>?)""", (token, now - 48 * 3600, now - RETENTION)).rowcount == 1
            return False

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
                self.db.execute("DELETE FROM subscriptions WHERE confirmed=0 AND invited>0 AND invited<=?",
                                (now - 48 * 3600,))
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
        self.gists.maintain(now)

    def related(self, reference):
        reference = str(reference)
        row = self.db.execute("SELECT receipt, session FROM reports WHERE receipt=?", (reference,)).fetchone()
        if not row and re.fullmatch("[1-9][0-9]{0,9}", reference):
            row = self.db.execute("SELECT receipt, session FROM reports WHERE issue=?", (int(reference),)).fetchone()
        if not row:
            return []
        return self.db.execute("""SELECT r.issue, r.receipt, r.created, r.bytes, g.gist FROM reports r
            LEFT JOIN report_gists rg ON rg.receipt=r.receipt LEFT JOIN gists g ON g.id=rg.upload
            WHERE r.receipt=? OR (r.session<>'' AND r.session=?) ORDER BY r.created, r.rowid""", tuple(row)).fetchall()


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
        if match := MAIL_PATH.fullmatch(self.path):
            return self.mail_page(match[1])
        self.reply(404)

    def mail_page(self, action, result=None):
        label = "确认订阅" if action == "confirm" else "取消订阅"
        if result is None:
            body = ("<p>仅管理本次 SSMP 反馈的邮件通知。订阅最长保留至提交后 30 天。</p>"
                    f'<form method="post"><button name="action" value="{action}">{label}</button></form>')
        elif result:
            body = "订阅已确认，后续回复和状态变化将通过邮件通知。" if action == "confirm" else "已取消本次反馈的邮件通知。"
        else:
            body = "链接已使用或已失效。"
        page = ('<!doctype html><html lang="zh-CN"><meta charset="utf-8">'
                '<meta name="viewport" content="width=device-width, initial-scale=1">'
                '<title>SSMP 反馈通知</title><h1>SSMP 反馈通知</h1>' + body + '</html>').encode()
        self.send_response(200 if result is not False else 410)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(page)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("Content-Security-Policy", "default-src 'none'; form-action 'self'; frame-ancestors 'none'")
        self.end_headers()
        self.wfile.write(page)

    def do_POST(self):
        mail = MAIL_PATH.fullmatch(self.path)
        if not mail and self.path not in ("/v1/reports", "/v1/gists"):
            return self.reply(404)
        try:
            size = int(self.headers.get("Content-Length", "0"))
            self.connection.settimeout(15)
            address = self.headers.get("X-Real-IP", self.client_address[0])
            if self.path == "/v1/gists":
                if size > gists.MAX_BODY:
                    return self.reply(413)
                if (size <= 0 or len(self.headers.get_all("Content-Length", [])) != 1
                        or "Transfer-Encoding" in self.headers or "Content-Encoding" in self.headers
                        or self.headers.get_content_type() != "application/json"
                        or self.headers.get_content_charset("utf-8") != "utf-8"):
                    return self.reply(400)
                if not gists.configured():
                    return self.reply(503)
                raw = self.rfile.read(size)
                if len(raw) != size:
                    return self.reply(400)
                return self.reply(200, {"id": self.server.reports.gists.submit(raw, address)})
            if mail:
                expected = ("action=" + mail[1]).encode()
                if (size != len(expected) or "Transfer-Encoding" in self.headers
                        or self.headers.get_content_type() != "application/x-www-form-urlencoded"
                        or self.rfile.read(size) != expected):
                    return self.reply(400)
                return self.mail_page(mail[1], self.server.reports.mail_action(*mail.groups()))
            kind = self.headers.get_content_type()
            legacy = kind == "application/octet-stream"
            if (kind not in ("application/json", "application/octet-stream")
                    or not 0 < size <= (4 + MAX_META + MAX_ZIP if legacy else MAX_META)
                    or "Transfer-Encoding" in self.headers or "Content-Encoding" in self.headers
                    or len(self.headers.get_all("Content-Length", [])) != 1
                    or self.headers.get_content_charset("utf-8") != "utf-8"):
                return self.reply(400)
            raw = self.rfile.read(size)
            if len(raw) != size:
                return self.reply(400)
            result = self.server.reports.submit(raw, address, legacy=legacy)
        except ValueError:
            return self.reply(400)
        except (Busy, gists.Limited):
            return self.reply(429)
        except (OSError, sqlite3.Error):
            return self.reply(503)
        self.reply(200 if result["issue"] else 202, result)


class Service(HTTPServer):
    def service_actions(self):
        self.reports.maintain()


def mail_configured():
    port = os.environ.get("SSMP_SMTP_PORT", "465")
    return (all(os.environ.get("SSMP_SMTP_" + key, "").strip() for key in ("HOST", "USER", "PASSWORD"))
            and valid_email(os.environ.get("SSMP_SMTP_FROM") or os.environ.get("SSMP_SMTP_USER"))
            and bool(re.fullmatch("[0-9]{1,5}", port)) and 0 < int(port) <= 65535)


def deliver_mail(root, github, stop):
    db = sqlite3.connect(root / "feedback.sqlite3")
    db.row_factory = sqlite3.Row
    try:
        while not stop.wait(2):
            try:
                notifications.work(db, github, notifications.smtp_send, int(time.time()))
            except Exception as error:
                db.rollback()
                print("Mail worker:", type(error).__name__, file=sys.stderr)
                stop.wait(60)
    finally:
        db.close()


def serve(reports, port=18736):
    with Service(("127.0.0.1", port), Handler) as service:
        service.reports = reports
        stop = threading.Event()
        if reports.mail_enabled:
            threading.Thread(target=deliver_mail, args=(reports.root, reports.github, stop), daemon=True).start()
        try:
            service.serve_forever(1)
        finally:
            stop.set()


if __name__ == "__main__":
    os.umask(0o077)
    store = Reports(STATE, GitHub(), mail_configured())
    if len(sys.argv) == 1:
        serve(store)
    elif len(sys.argv) == 3 and sys.argv[1] == "related":
        for row in store.related(sys.argv[2]):
            print(row["issue"] or row["receipt"], datetime.fromtimestamp(row["created"], timezone.utc).isoformat(),
                  "https://gist.github.com/" + row["gist"] if row["gist"] else
                  STATE / (row["receipt"] + ".zip") if row["bytes"] else "-")
    else:
        sys.exit("Usage: server.py [related ISSUE_OR_RECEIPT]")

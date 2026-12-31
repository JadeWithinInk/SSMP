import http.client
import json
import os
import re
import secrets
import time
from datetime import datetime, timezone


MAX_BODY = 8 * 1024 * 1024
LOG_NAME = re.compile(r"ssmp-([0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2})(?:-(?:[2-9]|1[0-9]|2[01]))?\.log")


class Limited(Exception):
    pass


def unique_object(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError
    return result


def unpack(raw):
    # 三份日志最多含 16 个 JSON 字符串，预先限制结构，防止小请求展开成大量容器。
    parts = raw.replace(b"\\\\", b"").replace(b'\\"', b"").split(b'"', 33)
    if len(parts) > 33 or sum(map(len, parts[::2])) > 1024:
        raise ValueError
    try:
        data = json.loads(raw.decode("utf-8"), object_pairs_hook=unique_object)
    except RecursionError as error:
        raise ValueError from error
    if (not isinstance(data, dict) or set(data) != {"id", "consent", "files"} or data["consent"] is not True
            or not isinstance(data["id"], str) or not re.fullmatch("[0-9a-f]{32}", data["id"])
            or not isinstance(data["files"], list) or not 1 <= len(data["files"]) <= 3):
        raise ValueError
    files = {}
    for item in data["files"]:
        if not isinstance(item, dict) or set(item) != {"name", "content"}:
            raise ValueError
        name, text = item["name"], item["content"]
        match = isinstance(name, str) and LOG_NAME.fullmatch(name)
        if not match or name in files or not isinstance(text, str) or not text.strip() or "\0" in text:
            raise ValueError
        datetime.strptime(match[1], "%Y-%m-%d_%H-%M-%S")
        text.encode("utf-8")
        files[name] = {"content": text}
    return data["id"], files


def configured():
    return bool(os.environ.get("SSMP_GIST_TOKEN", "").strip())


def request(method, path, payload=None):
    token = os.environ.get("SSMP_GIST_TOKEN", "").strip()
    if not token:
        raise OSError
    connection = http.client.HTTPSConnection("api.github.com", timeout=8)
    try:
        headers = {"Authorization": "Bearer " + token, "User-Agent": "SSMP-Feedback",
                   "Content-Type": "application/json", "Accept": "application/vnd.github+json"}
        body = json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode() if payload else None
        connection.request(method, path, body, headers)
        response = connection.getresponse()
        if method == "DELETE" and response.status in (204, 404):
            return
        if response.status != {"POST": 201, "GET": 200}.get(method):
            raise OSError
        return json.loads(response.read(MAX_BODY))
    except (http.client.HTTPException, ValueError, RecursionError) as error:
        raise OSError from error
    finally:
        connection.close()


def gist_id(item):
    if (not isinstance(item, dict) or item.get("public") is not False
            or not isinstance(item.get("id"), str) or not re.fullmatch("[0-9a-f]{32}", item["id"])):
        raise OSError
    return item["id"]


def find(marker, created):
    since = datetime.fromtimestamp(created - 60, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    for page in range(1, 41):
        items = request("GET", f"/gists?since={since}&per_page=100&page={page}")
        if not isinstance(items, list):
            raise OSError
        for item in items:
            if not isinstance(item, dict) or "description" not in item:
                raise OSError
            if item.get("description") == marker:
                return gist_id(item)
        if len(items) < 100:
            return ""
    raise OSError


class Gists:
    def __init__(self, db, retention):
        self.db = db
        self.retention = retention
        self.accepted = {}
        # gist 为 NULL 时等待查重，空串表示 GitHub 已确认没有创建。
        db.execute("""CREATE TABLE IF NOT EXISTS gists (
            id TEXT PRIMARY KEY, marker TEXT UNIQUE, created INTEGER, gist TEXT, due INTEGER)""")

    def resolve(self, key, now):
        row = self.db.execute("SELECT gist FROM gists WHERE id=? AND created>?", (key, now - self.retention)).fetchone()
        if not row or not row[0] or not re.fullmatch("[0-9a-f]{32}", row[0]):
            raise ValueError
        return row[0]

    def submit(self, raw, address):
        key, files = unpack(raw)
        now = int(time.time())
        old = self.db.execute("SELECT * FROM gists WHERE id=?", (key,)).fetchone()
        if old:
            if old["gist"] is None or old["created"] <= now - self.retention:
                raise OSError
            if old["gist"]:
                return old["gist"]
        self.accepted = {ip: times for ip, times in self.accepted.items() if times[-1] > now - 3600}
        recent = [t for t in self.accepted.get(address, ()) if t > now - 3600]
        hourly, daily = self.db.execute("SELECT sum(created>?), count(*) FROM gists WHERE created>?",
                                        (now - 3600, now - 86400)).fetchone()
        if len(recent) >= 6 or (hourly or 0) >= 30 or daily >= 120:
            raise Limited
        self.accepted[address] = recent + [now]
        marker = "SSMP logs " + secrets.token_hex(16)
        with self.db:
            self.db.execute("INSERT OR REPLACE INTO gists(id, marker, created, due) VALUES (?, ?, ?, ?)",
                            (key, marker, now, now + 120))
        result = gist_id(request("POST", "/gists", {"description": marker, "public": False, "files": files}))
        with self.db:
            self.db.execute("UPDATE gists SET gist=?, due=? WHERE id=?", (result, now + self.retention, key))
        return result

    def maintain(self, now):
        if not configured():
            return
        row = self.db.execute("SELECT * FROM gists WHERE due<=? ORDER BY due LIMIT 1", (now,)).fetchone()
        if not row:
            return
        try:
            value = row["gist"]
            if value is None:
                value = find(row["marker"], row["created"])
            expiry = row["created"] + self.retention
            if expiry <= now and value:
                request("DELETE", "/gists/" + value)
            with self.db:
                if expiry <= now:
                    self.db.execute("DELETE FROM gists WHERE id=?", (row["id"],))
                else:
                    self.db.execute("UPDATE gists SET gist=?, due=? WHERE id=?", (value, expiry, row["id"]))
        except OSError:
            with self.db:
                self.db.execute("UPDATE gists SET due=? WHERE id=?", (now + 3600, row["id"]))

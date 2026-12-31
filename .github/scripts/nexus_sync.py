import json
import os
import re
import time
from http.client import HTTPSConnection, HTTPException, IncompleteRead
from urllib.parse import urlsplit
from xml.etree import ElementTree as ET

from nexus_package import OUT, REPO, check

MOD = "34943853921738"
FILE = "8580039"
PAGE = "/games/hollowknightsilksong/mods/1482"
VERSIONS = f"/mod-files/{FILE}/versions"
API = "https://api.nexusmods.com/v3"
VERSION = r"\d+\.\d+\.\d+"


def request(method, url, data, headers):
    parts = urlsplit(url)
    check(parts.scheme == "https" and parts.hostname, "Expected HTTPS")
    path = parts.path + ("?" + parts.query if parts.query else "")
    attempts = 3 if method == "GET" else 1
    for attempt in range(1, attempts + 1):
        conn = HTTPSConnection(parts.hostname, timeout=60)
        try:
            conn.request(method, path, data, headers)
            response = conn.getresponse()
            if 200 <= response.status < 300:
                return response.read(), response.getheader("ETag")
            error = f"{method} {parts.hostname} returned HTTP {response.status}"
            if response.status not in (502, 503, 504) or response.getheader("Retry-After"):
                raise SystemExit(error)
        except (OSError, HTTPException) as exc:
            error = f"{method} {parts.hostname} failed ({type(exc).__name__})"
            if not isinstance(exc, (ConnectionError, TimeoutError, IncompleteRead)):
                raise SystemExit(error) from None
        finally:
            conn.close()
        if attempt == attempts:
            raise SystemExit(f"{error}. Check before retrying.")
        print(f"{error}. Retrying in {attempt}s.")
        time.sleep(attempt)


def api(path, method="GET", data=None):
    key = os.environ.get("NEXUSMODS_API_KEY", "").strip()
    check(key, "Missing Nexus environment secret")
    headers = {"apikey": key, "User-Agent": "JadeWithinInk-SSMP/1", "Content-Type": "application/json"}
    body = json.dumps(data).encode() if data is not None else None
    raw, _ = request(method, API + path, body, headers)
    return json.loads(raw)["data"] if raw else None


def storage(method, url, data, content_type):
    host = urlsplit(url).hostname or ""
    check(host.endswith((".r2.cloudflarestorage.com", ".amazonaws.com", ".nexusmods.com")),
          "Unexpected upload provider")
    return request(method, url, data, {"Content-Type": content_type})


def upload(version, payload, owner):
    session = api("/uploads/multipart", "POST", {
        "filename": f"SSMP-JadeWithinInk-{version}-BepInEx5.zip", "size_bytes": len(payload)
    })
    size, urls = session["part_size_bytes"], session["part_presigned_urls"]
    check(session["user"]["id"] == owner and size > 0 and (len(urls)-1)*size < len(payload) <= len(urls)*size,
          "Unexpected upload session")
    xml = ET.Element("CompleteMultipartUpload")
    for i, url in enumerate(urls):
        _, etag = storage("PUT", url, payload[i*size:(i+1)*size], "application/octet-stream")
        check(etag, "Missing ETag")
        part = ET.SubElement(xml, "Part")
        ET.SubElement(part, "PartNumber").text = str(i+1)
        ET.SubElement(part, "ETag").text = etag
    result, _ = storage("POST", session["complete_presigned_url"], ET.tostring(xml), "application/xml")
    check(ET.fromstring(result).tag.split("}")[-1] == "CompleteMultipartUploadResult", "Upload incomplete")
    path = "/uploads/" + session["id"]
    api(path + "/finalise", "POST")
    for poll in range(36):
        if poll:
            time.sleep(5)
        if api(path)["state"] == "available":
            return session["id"]
    raise SystemExit("Upload still processing. No file version created.")


def number(value):
    check(re.fullmatch(VERSION, value), "Unrecognised version on Nexus")
    return tuple(map(int, value.split(".")))


def target():
    mod = api(PAGE)
    check(mod["id"] == MOD and mod["game_id"] == "8136" and mod["game_scoped_id"] == "1482"
          and mod["status"] == "published" and mod["uploader"]["id"] == "59782771", "Unexpected Nexus page")
    files = api(f"/mods/{MOD}/files")["mod_files"]
    check(any(f["id"] == FILE and f["is_active"] for f in files), "Expected active file 8580039")
    versions = api(VERSIONS)["versions"]
    main = [v for v in versions if v["category"] == "main"]
    check(len(main) == 1 and main[0]["file"]["id"] == FILE, "Expected a single active main version")
    current = main[0]
    check(current["id"] == mod["main_file_version"]["id"] and current["version"] == mod["version"],
          "Nexus page and file disagree")
    check(all(number(v["version"]) <= number(current["version"]) for v in versions),
          "A newer version already exists in this file's history")
    return mod, current


def description_for(text, version):
    url = "https://github.com/" + REPO
    text = re.sub(rf"https://github\.com/JadeWithinInk/SSMP(?=/(?:tree|commits)/v{VERSION}(?:/|\]))", url, text)
    prefix = re.escape(url)
    pattern = rf"(\[b\]SSMP |{prefix}/(?:tree|commits)/v|]Version |同一分支的 ){VERSION}(?= – Shared Save|/|\]| source and build scripts| 正式版)"
    return re.sub(pattern, lambda match: match[1] + version, text)


def sync(version, payload, publish):
    number(version)
    team = api("/team-mods?game_id=8136&page_size=100")["mods"]
    check(any(t["affiliation"] == "owner" and t["mod"]["id"] == MOD for t in team), "Missing owner access")
    mod, current = target()
    print(f"Nexus 1482 / {FILE}: {current['version']} -> {version}")
    previous = current["id"]
    if number(version) < number(current["version"]):
        raise SystemExit("Refusing to downgrade Nexus")
    if number(version) == number(current["version"]):
        check(version == current["version"], "Inconsistent numeric version formatting")
        print("Version already present. Skipping upload.")
        result = "Existing version verified"
    else:
        check(current["security_scan_status"] == "cleared", "Existing file has not cleared scanning")
        if not publish:
            return "Would upload a new version"
        upload_id = upload(version, payload, mod["uploader"]["id"])
        check(target()[1]["id"] == previous, "Nexus changed during upload. Check before retrying.")
        api(VERSIONS, "POST", {
            "upload_id": upload_id, "previous_version_id": previous, "name": current["name"],
            "version": version, "file_category": "main", "update_mod_version": True,
            "archive_existing_file": True, "primary_mod_manager_download": False,
            "allow_mod_manager_download": False, "show_requirements_pop_up": True,
            "description": f"Windows x64. Requires BepInEx 5. Back up saves and extract into the game folder. "
                           f"All players must use the JadeWithinInk fork at {version}. DLC supported.",
        })
        print("Submitted one version. Checking Nexus.")
        result = "Uploaded and verified"
    for poll in range(48 if publish else 1):
        if poll:
            time.sleep(10)
        updated = next((v for v in api(VERSIONS)["versions"] if v["version"] == version
                        and v["category"] == "main"), None)
        if updated:
            check(updated["size_in_bytes"] == len(payload), "Same version with a different size. Review manually.")
            state = updated["security_scan_status"]
            check(state != "quarantined", "Nexus quarantined the file")
            if state == "cleared":
                break
    else:
        raise SystemExit("Nexus file is not cleared yet. Check the page before retrying.")
    mod, current = target()
    check(current["id"] == updated["id"], "New version is not the page's main file")
    original = mod["description"].replace("\r\n", "\n").replace("\n<br />", "\n")
    revised = description_for(original, version)
    if revised != original:
        if publish:
            api(f"/mods/{MOD}", "PATCH", {"description": revised})
            saved = api(PAGE)["description"].replace("\r\n", "\n").replace("\n<br />", "\n")
            check(saved == revised, "Review Nexus description after update")
            result += ", description updated"
        else:
            result += ", would refresh version references"
    print(f"Nexus {version} verified, {len(payload)} bytes, scan cleared.")
    return result


if __name__ == "__main__":
    version = (OUT / "version.txt").read_text(encoding="ascii")
    result = sync(version, (OUT / "plugin.zip").read_bytes(), os.getenv("PUBLISH") == "true")
    print(f"Nexus {version}: {result}")
    if os.getenv("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print(f"result={version} - {result}", file=output)

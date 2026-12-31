import hashlib
import io
import json
import os
import re
import subprocess
from datetime import date
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

REPO = "JadeWithinInk/Silksong-Multiplayer"
BASE = "BepInEx/plugins/SSMP/"
DLLS = ["SSMP.dll", "BouncyCastle.Cryptography.dll"]
NOTICES = ["LICENSE", "LICENSE-BouncyCastle.md"]
OUT = Path("dist-nexus")


def check(ok, message):
    if not ok:
        raise SystemExit(message)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def package(version, sha, published, raw, asset):
    stem = f"silksong-coop-mod-{version}"
    check(asset["size"] == len(raw) and asset.get("digest") == "sha256:" + digest(raw),
          "Release size or SHA-256 mismatch")
    with ZipFile(io.BytesIO(raw)) as z:
        check(z.testzip() is None, "Release ZIP integrity failed")
        names = z.namelist()
        check(len(names) == len(set(n.casefold() for n in names)), "Duplicate release paths")
        prefix = stem + "/SSMP/"
        check({n[len(prefix):] for n in names if n.startswith(prefix) and not n.endswith("/")} == set(DLLS),
              "Plugin payload changed. Review new dependencies before packaging.")
        check(any(n.startswith(stem + "/BepInEx_win_x64_5.") for n in names), "Review loader version")
        files = {n: z.read(prefix + n) for n in DLLS}
        files.update({n: z.read(stem + "/" + n) for n in NOTICES})
    check(all(files[n].startswith(b"MZ") for n in DLLS), "Expected managed libraries")
    check(f"{version}.0+{sha}".encode() in files["SSMP.dll"], "DLL build stamp differs from tag")
    check(b"LESSER GENERAL PUBLIC LICENSE" in files["LICENSE"] and b"ermission" in files["LICENSE-BouncyCastle.md"],
          "Check upstream licences")
    instructions = f"""SSMP {version} | JadeWithinInk shared-save fork | {published}

Close Silksong and back up your saves before installing.
Install BepInEx 5 for Windows x64 first. Extract this archive into the folder
containing Hollow Knight Silksong.exe. Check BepInEx/plugins/SSMP/SSMP.dll.
Keep one copy of SSMP. Every player needs this fork at version {version}.
Launch via Steam. Start Multiplayer > Steam > Create Lobby > Invite Friend.
Ready up together. Guests should start with an empty save slot. Existing slots
will align with the host's world progress. Do not mix builds.
To uninstall, close the game and remove only this package's files.
This archive does not include the loader, updater or third-party mods.

退出游戏并先备份存档。先安装 Windows x64 版 BepInEx 5，再把此 ZIP 解压到游戏根目录。
不要重复安装 SSMP。所有玩家请使用 JadeWithinInk 分支 {version}。
从 Steam 启动，在「开始联机 → Steam → 创建房间」邀请好友。全员准备后选档。
加入者建议用空槽。已有存档会按房主的世界进度对齐。卸载时退出游戏，仅移除本包文件。
此包不含加载器、更新器和第三方模组。

Original SSMP | Copyright (C) 2026 Extremelyd1 | https://github.com/Extremelyd1/SSMP
Shared saves | Candy-649 | https://github.com/Candy-649/SSMP
https://www.nexusmods.com/hollowknightsilksong/mods/1368
Modified by JadeWithinInk | Shared saves, room settings, network and co-op changes
GNU LGPL 2.1 or later. See LICENSE. Distributed without warranty.
Corresponding source and build scripts | https://github.com/{REPO}/tree/{sha}
Bouncy Castle is distributed under its own licence. See LICENSE-BouncyCastle.md.
Report fork issues at https://github.com/{REPO}/issues
"""
    files["README.txt"] = instructions.replace("\n", "\r\n").encode("utf-8-sig")
    buf = io.BytesIO()
    with ZipFile(buf, "w") as z:
        for name, data in files.items():
            entry = ZipInfo(BASE + name, (*published.timetuple()[:3], 0, 0, 0))
            entry.create_system = 0
            z.writestr(entry, data, compress_type=ZIP_DEFLATED, compresslevel=9)
    payload = buf.getvalue()
    with ZipFile(io.BytesIO(payload)) as z:
        check(z.testzip() is None and z.namelist() == [BASE + n for n in files], "Output ZIP mismatch")
        check(all(z.read(BASE + n) == data for n, data in files.items()), "File verification failed")
    return payload


def gh(*args):
    return subprocess.check_output(["gh", *args])


def prepare():
    release = json.loads(gh("api", f"repos/{REPO}/releases/latest"))
    tag = release["tag_name"]
    check(not release["draft"] and not release["prerelease"] and re.fullmatch(r"v\d+\.\d+\.\d+", tag),
          "Expected a stable vX.Y.Z GitHub release")
    sha = json.loads(gh("api", f"repos/{REPO}/commits/{tag}"))["sha"]
    check(re.fullmatch("[0-9a-f]{40}", sha), "Invalid release commit")
    if os.getenv("GITHUB_EVENT_NAME") == "workflow_run":
        check(tag == os.environ["RELEASE_TAG"] and sha == os.environ["RELEASE_SHA"],
              "Trigger does not match the latest stable release. Check the release before retrying.")
    version = tag[1:]
    filename = f"silksong-coop-mod-{version}.zip"
    assets = [a for a in release["assets"] if a["name"] == filename and a["state"] == "uploaded"]
    check(len(assets) == 1, f"Missing unique asset: {filename}")
    raw = gh("release", "download", tag, "--repo", REPO, "--pattern", filename, "--output", "-")
    payload = package(version, sha, date.fromisoformat(release["published_at"][:10]), raw, assets[0])
    OUT.mkdir(exist_ok=True)
    (OUT / "plugin.zip").write_bytes(payload)
    (OUT / "version.txt").write_text(version, encoding="ascii")
    print(f"{tag} @ {sha} | GitHub SHA-256 {digest(raw)}")
    print(f"Plugin {len(payload)} bytes | SHA-256 {digest(payload)}")


if __name__ == "__main__":
    prepare()

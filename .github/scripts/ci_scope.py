import os
import subprocess


def changed_paths():
    diff = subprocess.check_output(["git", "diff", "--no-renames", "--name-only", "-z", "HEAD^1", "HEAD"])
    return os.fsdecode(diff).split("\0")[:-1]


def checks(paths):
    selected = set()
    for path in paths:
        if path.startswith(("SSMP/", "ProtocolCheck/")) or path == "CHANGELOG.md":
            selected.add("protocol")
        elif path.startswith("MMS/"):
            selected.add("mms")
        elif path.startswith("tools/"):
            selected.add("tools")
        elif path.startswith("docs/") or path in {
            "README.md", "README.en.md", "AGENTS.md", "CONTRIBUTING.md", "installer/INSTALL.txt",
        }:
            continue
        else:
            return {"solution", "protocol", "tools"}
    return selected


if __name__ == "__main__":
    for check in sorted(checks(changed_paths())):
        print(f"{check}=true")

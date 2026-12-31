import os
import re
import subprocess


def changed_paths():
    diff = subprocess.check_output(["git", "diff", "--no-renames", "--name-only", "-z", "HEAD^1", "HEAD"])
    return os.fsdecode(diff).split("\0")[:-1]


def published_sections(revision):
    content = subprocess.check_output(["git", "cat-file", "blob", f"{revision}:CHANGELOG.md"])
    sections = re.split(rb"^## ", content, maxsplit=2, flags=re.MULTILINE)
    if len(sections) != 3 or not sections[1].startswith(b"[Unreleased]\n"):
        return None
    if not re.match(rb"\[\d+\.\d+\.\d+\] - \d{4}-\d{2}-\d{2}\n", sections[2]):
        return None
    return sections[0], sections[2]


def only_unreleased_changed():
    try:
        before = published_sections("HEAD^1")
        return before is not None and before == published_sections("HEAD")
    except subprocess.CalledProcessError:
        return False


def checks(paths):
    selected = set()
    for path in paths:
        if path == "CHANGELOG.md":
            selected.add("protocol")
            if not only_unreleased_changed():
                selected.add("changelog")
        elif path in {"ProtocolCheck/ProtocolCheck.csproj", "ProtocolCheck/LinkedSources.props"}:
            selected.update(("protocol", "rules"))
        elif path.startswith(("SSMP/", "ProtocolCheck/")):
            selected.add("protocol")
        elif path.startswith("MMS/"):
            selected.add("mms")
        elif path.startswith("tools/"):
            selected.add("tools")
        elif path.startswith("feedback/") and path.endswith(".py"):
            selected.add("feedback")
        elif path in {
            ".github/scripts/nexus_package.py", ".github/scripts/nexus_sync.py",
            ".github/scripts/test_nexus.py", ".github/workflows/nexus.yml",
        }:
            selected.add("nexus")
        elif path == "installer/upload-github.ps1":
            selected.update(("changelog", "zip"))
        elif path == "installer/test-release-zip.ps1":
            selected.add("zip")
        elif path in {
            "installer/CHANGES.txt", "installer/github-release-notes.md",
            "installer/release-changelog.ps1", "installer/test-release-changelog.ps1",
            "installer/upload-nexus.ps1",
        }:
            selected.add("changelog")
        elif path.startswith("docs/") or path in {
            "README.md", "README.en.md", "AGENTS.md", "CLAUDE.md", "CONTRIBUTING.md",
            "installer/INSTALL.txt", "installer/README.md", "feedback/README.md",
        }:
            continue
        else:
            return {"solution", "rules", "protocol", "tools", "feedback", "nexus", "changelog", "zip"}
    return selected


if __name__ == "__main__":
    for check in sorted(checks(changed_paths())):
        print(f"{check}=true")

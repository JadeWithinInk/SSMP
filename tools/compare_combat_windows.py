"""Compare locally measured warning-to-damage intervals from paired combat recordings."""

import argparse
import json
import math
from collections import Counter, defaultdict
from pathlib import Path

from summarize_combat import distribution, rows


def compare(path):
    keys = ("topology", "object", "action", "attempt")
    fields = (*keys, "role", "warning_ms", "first_damageable_ms", "damage_evidence")
    pairs = defaultdict(dict)
    for row in rows(path, fields):
        key = tuple(row[field].strip() for field in keys)
        role = row["role"].strip()
        if not all(key) or role not in ("host", "guest") or role in pairs[key]:
            raise ValueError(f"Missing identity, invalid role or duplicate observation for {key}, {role!r}")
        interval = None
        if row["warning_ms"] and row["first_damageable_ms"] and row["damage_evidence"].strip():
            warning, damage = float(row["warning_ms"]), float(row["first_damageable_ms"])
            if not (math.isfinite(warning) and math.isfinite(damage) and min(warning, damage) >= 0):
                raise ValueError(f"Invalid local time for {key}, {role!r}")
            interval = damage - warning
        pairs[key][role] = interval

    groups = defaultdict(lambda: {"differences": Counter(), "undetermined": 0})
    attempts = []
    for key, pair in sorted(pairs.items()):
        host, guest = pair.get("host"), pair.get("guest")
        delta = None if host is None or guest is None else guest - host
        group = groups[key[:3]]
        if delta is None:
            group["undetermined"] += 1
        else:
            group["differences"][delta] += 1
        attempts.append({**dict(zip(keys, key)), "host_ms": host, "guest_ms": guest, "guest_minus_host_ms": delta})
    return {
        "attempts": attempts,
        "groups": [
            {**dict(zip(keys, key)), "undetermined_pairs": group["undetermined"],
             "guest_minus_host_ms": distribution(group["differences"])}
            for key, group in sorted(groups.items())
        ],
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("markers", type=Path)
    try:
        print(json.dumps(compare(parser.parse_args().markers), indent=2, ensure_ascii=False, allow_nan=False))
    except (OSError, ValueError) as error:
        parser.exit(1, f"{parser.prog}: {error}\n")

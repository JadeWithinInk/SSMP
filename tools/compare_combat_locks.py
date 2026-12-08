"""Bound the distance between a host lock point and the guest's position at lock time."""

import argparse
import json
import math
from collections import Counter, defaultdict
from pathlib import Path

from summarize_combat import distribution


IDENTITY = ("scene", "object", "action", "attempt", "topology", "motion")
GROUP = ("scene", "object", "action", "topology", "motion", "unit")


def label(record, field):
    value = record.get(field)
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"missing {field}")
    return value.strip()


def number(record, field, *, signed=False):
    value = record.get(field)
    if type(value) not in (int, float) or not math.isfinite(value) or (not signed and value < 0):
        raise ValueError(f"invalid {field}")
    return float(value)


def entries(sample, field):
    values = sample.get(field)
    if not isinstance(values, list) or not values or not all(isinstance(v, dict) for v in values):
        raise ValueError(f"missing or invalid {field}")
    return values


def clock_range(anchor, host_ms, error, drift):
    host, guest, host_error, guest_error = anchor
    delta = host_ms - host
    width = error + host_error
    early, late = delta - width, delta + width
    return (guest - guest_error + early - abs(early) * drift,
            guest + guest_error + late + abs(late) * drift)


def align(sample, lock):
    drift = number(sample, "clock_drift_ppm") / 1_000_000
    if drift >= 1:
        raise ValueError("clock drift must preserve the order of frames")
    time, error = number(lock, "host_ms"), number(lock, "time_error_ms")
    anchors = {}
    for row in entries(sample, "anchors"):
        key = label(row, "id")
        label(row, "evidence")
        if key in anchors:
            raise ValueError(f"duplicate anchor {key!r}")
        anchor = tuple(number(row, f) for f in ("host_ms", "guest_ms", "host_error_ms", "guest_error_ms"))
        host, guest, he, ge = anchor
        for previous in anchors.values():
            lo, hi = clock_range(previous, host, he, drift)
            if lo > guest + ge or hi < guest - ge:
                raise ValueError("anchors disagree with their time and drift bounds")
        anchors[key] = anchor
    ranges = [clock_range(a, time, error, drift) for a in anchors.values()]
    lo, hi = max(r[0] for r in ranges), min(r[1] for r in ranges)
    if lo > hi or not all(map(math.isfinite, (lo, hi))):
        raise ValueError("no bounded guest lock interval shared by the anchors")
    return lo, hi


def segment_bounds(first, last, start, end, speed):
    t0, d0, e0 = first
    t1, d1, e1 = last
    span = speed * (t1 - t0)
    left, right = speed * (start - t0), speed * (end - t0)
    # The distance can change by at most speed * elapsed time from either observation.
    # Each envelope reaches its extremum where the two bounds meet, or at an interval end.
    low0, low1 = d0 - e0, d1 - e1
    cross = min(right, max(left, (low0 - low1 + span) / 2))
    lower = max(0, low0 - cross, low1 - (span - cross))
    high0, high1 = d0 + e0, d1 + e1
    cross = min(right, max(left, (high1 - high0 + span) / 2))
    upper = min(high0 + cross, high1 + (span - cross))
    return lower, upper


def measure(sample):
    label(sample, "unit")
    label(sample, "coordinate_evidence")
    label(sample, "speed_evidence")
    speed = number(sample, "speed_limit_per_s") / 1000
    jitter = number(sample, "track_time_error_ms")
    lock = sample.get("lock")
    if not isinstance(lock, dict):
        raise ValueError("missing lock")
    label(lock, "evidence")
    lx, ly = number(lock, "x", signed=True), number(lock, "y", signed=True)
    lock_error = number(lock, "position_error")
    early, late = align(sample, lock)

    track = []
    observations = []
    for row in entries(sample, "trajectory"):
        t = number(row, "guest_ms")
        x, y = number(row, "x", signed=True), number(row, "y", signed=True)
        error = number(row, "position_error") + speed * jitter
        if observations and t <= observations[-1][0]:
            raise ValueError("trajectory times must strictly increase")
        for pt, px, py, pe in observations:
            if math.hypot(x - px, y - py) > speed * (t - pt) + error + pe:
                raise ValueError("trajectory exceeds speed and position error bounds")
        observations.append((t, x, y, error))
        track.append((t, math.hypot(x - lx, y - ly), error + lock_error))
    if track[0][0] + jitter > early or track[-1][0] - jitter < late:
        raise ValueError("trajectory does not cover the entire guest lock interval")

    bounds = []
    if len(track) == 1:
        _, distance, error = track[0]
        bounds.append((max(0, distance - error), distance + error))
    for first, last in zip(track, track[1:]):
        start, end = max(early, first[0]), min(late, last[0])
        if start <= end:
            bounds.append(segment_bounds(first, last, start, end, speed))
    if not all(math.isfinite(lo) and math.isfinite(hi) and lo <= hi for lo, hi in bounds):
        raise ValueError("inconsistent or unbounded distance")
    return [early, late], [min(lo for lo, _ in bounds), max(hi for _, hi in bounds)]


def compare(path):
    with Path(path).open(encoding="utf-8-sig") as stream:
        data = json.load(stream)
    if not isinstance(data, dict) or not isinstance(data.get("samples"), list):
        raise ValueError("expected a JSON object containing a samples array")
    attempts = []
    seen = set()
    groups = defaultdict(list)
    for sample in data["samples"]:
        if not isinstance(sample, dict):
            raise ValueError("expected a sample object")
        result = {k: label(sample, k) for k in IDENTITY}
        key = tuple(result.values())
        if key in seen:
            raise ValueError(f"duplicate sample {key}")
        seen.add(key)
        unit = sample.get("unit")
        result["unit"] = unit.strip() if isinstance(unit, str) else ""
        try:
            if result["motion"] not in ("steady", "stop", "reverse"):
                raise ValueError("unknown motion")
            time, distance = measure(sample)
            result.update(status="bounded", reason=None, guest_time_ms=time, distance=distance)
        except (ValueError, OverflowError) as error:
            result.update(status="undetermined", reason=str(error), guest_time_ms=None, distance=None)
        groups[tuple(result[k] for k in GROUP)].append(result)
        attempts.append(result)

    summaries = []
    for key, group in sorted(groups.items()):
        measured = [item["distance"] for item in group if item["status"] == "bounded"]
        summaries.append({**dict(zip(GROUP, key)), "bounded": len(measured), "undetermined": len(group) - len(measured),
                          "distance_lower": distribution(Counter(d[0] for d in measured)),
                          "distance_upper": distribution(Counter(d[1] for d in measured))})
    return {"attempts": attempts, "groups": summaries}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("markers", type=Path)
    try:
        print(json.dumps(compare(parser.parse_args().markers), indent=2, ensure_ascii=False, allow_nan=False))
    except (OSError, ValueError) as error:
        parser.exit(1, f"{parser.prog}: {error}\n")

"""Summarize one SSMP combat survey run from its batched CSV files."""

import argparse
import csv
import json
import math
from collections import Counter, defaultdict
from pathlib import Path


def rows(path, required):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        if missing := set(required).difference(reader.fieldnames or ()):
            raise ValueError(f"{path.name}: missing columns {sorted(missing)}")
        for row in reader:
            if None in row or any(row[k] is None for k in required):
                raise ValueError(f"{path.name}:{reader.line_num}: incomplete CSV row")
            yield row


def count(row):
    value = int(row["count"])
    if value <= 0:
        raise ValueError(f"Invalid count: {value}")
    return value


def distribution(histogram):
    total = sum(histogram.values())
    result = {"samples": total, "p50": None, "p95": None, "max": None}
    if total:
        seen = 0
        for value, n in sorted(histogram.items()):
            seen += n
            for pct in (50, 95):
                key = f"p{pct}"
                if result[key] is None and seen * 100 >= total * pct:
                    result[key] = value
        result["max"] = max(histogram)
    return result


def summarize(directory):
    key = ("scene", "instance", "object_path", "fsm")
    templates = {}
    for row in rows(directory / "templates.csv", (*key, "state", "status")):
        templates[tuple(row[k] for k in key) + (row["state"],)] = row["status"]
    entered = set()
    outcomes = Counter()
    for row in rows(directory / "transitions.csv", (*key, "to_state", "outcome", "count")):
        outcomes[row["outcome"]] += count(row)
        if row["outcome"] == "entered":
            entered.add(tuple(row[k] for k in key) + (row["to_state"],))

    metrics = defaultdict(Counter)
    aborted_by = Counter()
    corrections = defaultdict(Counter)
    action_evidence = defaultdict(Counter)
    metrics_file = directory / "metrics.csv"
    if metrics_file.exists():
        for row in rows(metrics_file, ("metric", "detail", "value", "count")):
            name, value, n = row["metric"], float(row["value"]), count(row)
            if not math.isfinite(value) or value < 0:
                raise ValueError(f"{name}: invalid sample {value}")
            metrics[name][value] += n
            if name == "wait_aborted_ms":
                aborted_by[row["detail"]] += n
            elif name == "position_correction_units":
                corrections[row["detail"]][value] += n
            elif name in ("target_action_enter", "player_position_read"):
                action_evidence[name][row["detail"]] += n

    candidates = sum(metrics["wait_candidate"].values())
    started = sum(metrics["wait_started"].values())
    finished = distribution(metrics["wait_ended_ms"])
    aborted = distribution(metrics["wait_aborted_ms"])
    observed_ms = sum(ms * n for ms, n in metrics["capture_interval_ms"].items())
    payload = {direction: int(sum(value * n for value, n in metrics[f"steam_direct_{direction}_bytes"].items()))
               for direction in ("sent", "received")}
    return {
        "run": directory.name,
        "coverage": {
            "observed_instance_states": len(templates),
            "readable": sum(s in ("initialized", "partial", "uninitialized") for s in templates.values()),
            "initialized": sum(s == "initialized" for s in templates.values()),
            "entered": len(entered),
            "status_counts": dict(Counter(templates.values())),
            "all_game_template_states": None,
        },
        "transition_counts": dict(outcomes),
        "action_evidence": {kind: dict(by_detail) for kind, by_detail in action_evidence.items()},
        "b_wait": {
            "candidates": candidates, "started": started, "without_wait": candidates - started,
            "start_rate": started / candidates if candidates else None,
            "completed_ms": finished, "aborted_ms": aborted, "aborted_by_reason": dict(aborted_by),
            "open_at_last_flush": started - finished["samples"] - aborted["samples"],
        },
        "position_correction_units": distribution(metrics["position_correction_units"]),
        "position_correction_by_source": {k: distribution(v) for k, v in corrections.items()},
        "scene_host_frame_interval_ms": distribution(metrics["host_frame_interval_ms"]),
        "capture_interval_ms": observed_ms,
        "steam_direct_payload_bytes": payload,
        "steam_direct_payload_bytes_per_second": {
            direction: size * 1000 / observed_ms if observed_ms > 0 else None for direction, size in payload.items()
        },
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runs", type=Path, nargs="+", metavar="SURVEY_DIRECTORY")
    args = parser.parse_args()
    try:
        result = [summarize(directory) for directory in args.runs]
    except (OSError, ValueError, csv.Error) as error:
        parser.exit(1, f"{parser.prog}: {error}\n")
    print(json.dumps(result, indent=2, ensure_ascii=False, allow_nan=False))


if __name__ == "__main__":
    main()

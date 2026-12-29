"""Match fixture sequence numbers. Write only aggregate test results to stdout."""

import csv
import math
import sys
from collections import Counter
from itertools import pairwise
from pathlib import Path


def percentile(rows, pct):
    if not rows:
        return ""
    return round(sorted(rows)[math.ceil(len(rows) * pct / 100) - 1], 3)


def read(path):
    with path.open(newline="", encoding="utf-8-sig") as f:
        for row in csv.DictReader(f):
            if None not in row and None not in row.values():
                yield {k: int(v) if v.lstrip("-").isdigit() else v for k, v in row.items()}


def report(folder):
    frequency = 0
    moves, pings, raw = {}, {}, []
    duplicated = Counter()
    for r in read(folder / "recv.csv"):
        event, key, t = r["event"], r["value"], r["tick"]
        if event == "freq":
            frequency = key
        elif event == "raw":
            raw.append((t, key))
        elif event in ("move", "ping"):
            result = moves if event == "move" else pings
            if key in result:
                duplicated[key] += 1
            else:
                result[key] = t
    if not frequency:
        raise ValueError("missing QPC clock")
    samples = list(read(folder / "input.csv"))
    cursors = list(read(folder / "cursor.csv"))
    pace = list(read(folder / "pace.csv"))
    for fn in sorted(folder.glob("*-blocks.csv"), key=lambda p: p.stat().st_mtime):
        phase = fn.name.split("-")[0]
        sent = list(read(folder / (phase + "-sent.csv")))
        for d in read(fn):
            lo, hi = d["start_ms"], d["end_ms"]
            rows = [r for r in sent if d["base"] <= r["token"] < d["base"] + 10000]
            if (
                len(rows) != d["n"]
                or len({r["token"] for r in rows}) != len(rows)
                or any(r["before"] > r["after"] or r["ping"] > r["before"] for r in rows)
            ):
                raise ValueError("inconsistent sequence")
            start, end = d["start"], d["end"]
            inside = [
                r
                for r in samples
                if lo + 3 <= r["epoch_ms"] - r["span_ms"] and r["epoch_ms"] <= hi - 3
            ]
            images = [r for r in cursors if lo + 3 <= r["epoch_ms"] < hi - 3]
            dwm = [
                r["gap_us"] for r in pace if lo + 10 <= r["epoch_ms"] < hi - 3 and r["hresult"] == 0
            ]
            if not inside or not images:
                raise ValueError("empty observation")
            cores = [
                r
                for r in inside
                if r["thread_cpu_ms"] != "" and r["helper_windows"] == r["overlays"] == 2
            ]
            total = sum(r["span_ms"] for r in cores)
            cpu = round(100 * sum(r["thread_cpu_ms"] for r in cores) / total, 1) if total else ""
            us = 1e6 / frequency
            duration = [(r["after"] - r["before"]) * us for r in rows]
            lag = [(moves[r["token"]] - r["before"]) * us for r in rows if r["token"] in moves]
            ping = [(pings[r["token"]] - r["ping"]) * us for r in rows if r["token"] in pings]
            ts = [moves[r["token"]] for r in rows if r["token"] in moves]
            gaps = [(t - s) * us for s, t in pairwise(ts)]
            if any(x < 0 for x in lag + ping + gaps):
                raise ValueError("invalid sequence or clock")
            # Compare integer ticks before rounding. A missing tag has no delivery time.
            late = [
                r
                for r in rows
                if r["token"] in moves and (moves[r["token"]] - r["before"]) * d["rate"] > frequency
            ]
            devices = [v for t, v in raw if start <= t < end]
            yield {
                "phase": phase,
                "rate": d["rate"],
                "target": d["rate"] * d["seconds"],
                "sent": len(rows),
                "matched": sum(r["matched"] == 1 for r in rows),
                "received": len(lag),
                "duplicates": sum(duplicated[r["token"]] for r in rows),
                "ping": len(ping),
                "raw": len(devices),
                "device_present": sum(devices),
                "bins": len(inside),
                "foreground": sum(r["foreground"] for r in inside),
                "overlays": sum(r["helper_windows"] == 2 for r in inside),
                "overlay_cpu_pct": cpu,
                "cursors": len(images),
                "showing": sum(r["flags"] == 1 for r in images),
                "arrow_blank": sum(r["arrow"] == 0 for r in images),
                "current_blank": sum(r["current"] == 0 for r in images),
                "send_median_us": percentile(duration, 50),
                "send_p95_us": percentile(duration, 95),
                "send_p99_us": percentile(duration, 99),
                "send_max_us": percentile(duration, 100),
                "send_over_1ms": sum(v > 1000 for v in duration),
                "ping_p95_us": percentile(ping, 95),
                "delivery_p95_us": percentile(lag, 95),
                "delivery_p99_us": percentile(lag, 99),
                "move_gap_p99_us": percentile(gaps, 99),
                "move_gap_max_us": percentile(gaps, 100),
                "dwm_p99_us": percentile(dwm, 99),
                "over_period": len(late),
                "over_period_and_long_send": sum(
                    (r["after"] - r["before"]) * d["rate"] > frequency for r in late
                ),
            }


if __name__ == "__main__":
    writer = None
    for row in report(Path(sys.argv[1])):
        if writer is None:
            writer = csv.DictWriter(sys.stdout, fieldnames=row, lineterminator="\n")
            writer.writeheader()
        writer.writerow(row)

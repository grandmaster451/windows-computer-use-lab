"""Recompute December 29 results from the exported, relative measurements."""

from collections import Counter, defaultdict
from itertools import pairwise

from .delivery import percentile, read


def require(ok, label):
    if not ok:
        raise ValueError(label)


def summarize(folder):
    blocks = {(r["run"], r["block"]): r for r in read(folder / "delivery.csv")}
    samples = defaultdict(list)
    for r in read(folder / "latency.csv"):
        samples[r["run"], r["block"]].append(r)
    require(samples.keys() == blocks.keys() and len(samples) == 36, "block set")
    groups = defaultdict(list)
    for key, rows in samples.items():
        b = blocks[key]
        label = (b["run"], b["phase"], b["rate"])
        slots = [r["slot"] for r in rows]
        require(slots == sorted(set(slots)) and 0 <= min(slots) <= max(slots) < b["target"], label)
        require(
            len(slots) == b["matched"] == b["ping"] == b["sent"] and b["duplicates"] == 0, label
        )
        require(b["target"] == b["rate"] * 2 and b["device_present"] == 0, label)
        require(b["foreground"] == b["bins"] and b["showing"] == b["cursors"], label)
        active = b["phase"] in ("active", "light", "extra", "repeat")
        require(b["overlays"] == (b["bins"] if active else 0), label)
        require(b["arrow_blank"] == (b["cursors"] if b["phase"] == "active" else 0), label)
        period = 10_000_000 // b["rate"]  # Relative intervals in 100 ns ticks.
        late = [r for r in rows if r["move_100ns"] != "" and r["move_100ns"] > period]
        require(len(late) == b["over_period"], (key, "over period"))
        require(
            sum(r["send_100ns"] > period for r in late) == b["over_period_and_long_send"],
            (key, "over period in both measurements"),
        )
        for column, prefix in [
            ("send_100ns", "send"),
            ("ping_100ns", "ping"),
            ("move_100ns", "delivery"),
        ]:
            us = [r[column] / 10 for r in rows if r[column] != ""]
            require(
                min(us) >= 0 and len(us) == (b["received"] if prefix == "delivery" else b["sent"]),
                label,
            )
            for p in (95, 99):
                field = f"{prefix}_p{p}_us"
                if field in b:
                    require(percentile(us, p) == float(b[field]), (key, field))
        if b["rate"] == 1000:
            groups[b["phase"]].extend(rows)
    summary = {}
    for phase, rows in groups.items():
        lag = [r["move_100ns"] / 10 for r in rows if r["move_100ns"] != ""]
        summary[phase] = (len(rows), len(lag), percentile(lag, 95), percentile(lag, 99))
    return summary


def check_periods(folder):
    totals = defaultdict(Counter)
    by_trial = Counter()
    for b in read(folder / "delivery.csv"):
        group = b["phase"], b["rate"]
        totals[group].update(
            target=b["target"],
            sent=b["sent"],
            received=b["received"],
            late=b["over_period"],
            both=b["over_period_and_long_send"],
        )
        if group == ("active", 1000):
            by_trial[b["run"]] += b["over_period"]
    require(by_trial == {"A": 357, "B": 188, "C": 269}, "late moves by trial")
    for group, expected in {
        ("active", 125): (500, 500, 500, 0, 0),
        ("active", 500): (2000, 2000, 1993, 0, 0),
        ("before", 1000): (12000, 11996, 11994, 2, 1),
        ("read", 1000): (4000, 3998, 3995, 1, 0),
        ("active", 1000): (12000, 11966, 11690, 814, 46),
        ("light", 1000): (8000, 7950, 7696, 645, 37),
        ("after", 1000): (12000, 11992, 11987, 5, 2),
    }.items():
        c = totals[group]
        values = tuple(c[k] for k in ("target", "sent", "received", "late", "both"))
        require(values == expected, group)
        print(
            f"{group[1]}/s {group[0]} | unsent {c['target'] - c['sent']} | "
            f"unmatched {c['sent'] - c['received']} | over period {c['late']}/{c['received']} | "
            f"also long send {c['both']}"
        )


def check_pointer(folder):
    for trial, expected in zip("ABC", [582, 156, 146]):
        probe = [r for r in read(folder / "pointer.csv") if r["run"] == trial]
        require(all(r["flags"] == 1 and r["clipped"] == 0 for r in probe), trial)
        require(all(0 < b["ms"] - a["ms"] <= 150 for a, b in pairwise(probe)), trial)
        roles = [(r["arrow"], r["ibeam"], r["hand"]) for r in probe]
        blank, normal = (0, 0, 0), (144, 26, 285)
        left = roles.index(blank)
        right = left + expected
        require(0 < left < right < len(probe), trial)
        require(
            roles == [normal] * left + [blank] * expected + [normal] * (len(probe) - right), trial
        )
        require(all((r["current"] == 0) == (left <= i < right) for i, r in enumerate(probe)), trial)
        windows = [r for r in read(folder / "overlays.csv") if r["run"] == trial]
        require(all(r["foreground"] == 1 and r["windows"] in (0, 2) for r in windows), trial)
        active = [r for r in windows if r["windows"] == 2]
        require(all(r["owners"] == 1 for r in active) and windows[-1]["windows"] == 0, trial)
        require(all(0 < b["ms"] - a["ms"] <= 180 for a, b in pairwise(active)), trial)
        recovered = probe[right]["ms"]
        overlap = active[-1]["ms"] - recovered
        actions = [r for r in read(folder / "actions.csv") if r["run"] == trial]
        clicks = [r for r in actions if r["event"] == "click"]
        require([r["result"] for r in clicks] == [1, 2] and actions[-1]["event"] == "closed", trial)
        if trial == "A":
            require(overlap < 0 and clicks[-1]["ms"] < recovered, trial)
        else:
            require(overlap > 17000 and recovered < clicks[-1]["ms"] < active[-1]["ms"], trial)
        if trial == "C":
            require(
                any(
                    r["event"] == "wheel"
                    and r["result"] == -2
                    and recovered < r["ms"] < active[-1]["ms"]
                    for r in actions
                ),
                trial,
            )
        print(
            f"{trial} | {expected} blank samples | first restored {recovered} ms | "
            f"overlays sampled for {max(0, overlap)} ms after restoration"
        )


def recheck(folder):
    for phase, (sent, delivered, p95, p99) in summarize(folder).items():
        print(f"1000/s {phase} | {delivered}/{sent} distinct moves | p95 {p95} us | p99 {p99} us")
    check_periods(folder)
    check_pointer(folder)
    idle = list(read(folder / "idle.csv"))
    windows = [r for r in idle if r["windows"] != ""]
    cpu = [r for r in idle if r["busier_cpu_ms"] != ""]
    require(
        len(windows) > 756
        and all(r["windows"] == 2 for r in windows[:756])
        and windows[755]["after_click_ms"] == 80668
        and all(r["windows"] == 0 for r in windows[756:]),
        "idle control coverage",
    )
    span = cpu[-1]["after_click_ms"] - cpu[0]["after_click_ms"]
    cost = float(cpu[-1]["busier_cpu_ms"]) - float(cpu[0]["busier_cpu_ms"])
    require(span == 57836 and cost == 17578.125, "idle CPU")
    print(f"Idle | 2 cursor windows through +80.668 s | {100 * cost / span:.1f}% of one CPU")
    polls = list(read(folder / "turn-end.csv"))
    require(polls[0]["helpers"] == 2 and polls[0]["cursor_windows"] == 2, "start")
    require(max(r["relative_ms"] for r in polls if r["cursor_windows"]) == -903, "last overlay")
    require(min(r["relative_ms"] for r in polls if not r["cursor_windows"]) == -702, "first clear")
    require(
        polls[-1]["relative_ms"] == 45072
        and all(r["helpers"] == 1 for r in polls if r["relative_ms"] >= 0),
        "surviving helper",
    )
    print("Turn end | overlays absent by -702 ms | one tracked helper alive at +45072 ms")
    runs = list(read(folder / "dispatch.csv"))
    order = ["pair", "guard", "frame", "split"]
    require(
        [(r["series"], r["round"], r["mode"]) for r in runs]
        == [(s, i, m) for s in (1, 2, 3) for i, m in enumerate(order + order[::-1], 1)],
        "dispatch order",
    )
    for mode in order:
        group = [r for r in runs if r["mode"] == mode]
        require(
            len(group) == 6 and all(r["controls"] == 59 and r["release"] == 1 for r in group), mode
        )
        require(all(0 < r["draws"] <= r["sent"] <= r["offered"] == 3000 for r in group), mode)
        require(
            all(r["order_calls"] == 4 + (2 * r["draws"] if mode == "pair" else 0) for r in group),
            mode,
        )
        require(all(r["p95_us"] <= r["p99_us"] <= r["max_us"] for r in group), mode)
        require(all((r["max_us"] >= 1000) == (r["wait_ge_1ms"] > 0) for r in group), mode)
        print(
            mode,
            f"p95 {min(r['p95_us'] for r in group)}-{max(r['p95_us'] for r in group)} us",
            {
                key: sum(r[key] for r in group)
                for key in (
                    "sent",
                    "draws",
                    "order_calls",
                    "cpu_ms",
                    "wait_ge_1ms",
                    "controls",
                    "release",
                )
            },
        )

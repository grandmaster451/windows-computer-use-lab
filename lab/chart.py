"""Optional Windows chart build. Run python -B -m lab.chart with Pillow installed."""

import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from .delivery import read
from .recheck import check_pointer, summarize

root = Path(__file__).resolve().parents[1]
fonts = Path(os.environ["WINDIR"]) / "Fonts"
data = root / "data"
stats = summarize(data)
check_pointer(data)
ink, muted, rule = "#f6f7fb", "#b7becb", "#343943"
mint, orange, blue = "#69e3c7", "#ff976d", "#adbcff"
scale = 2
canvas = Image.new("RGB", (1360 * scale, 1010 * scale), "#101216")
g = ImageDraw.Draw(canvas)


def label(x, y, text, size=22, color=ink, face="segoeui", anchor="lm"):
    font = ImageFont.truetype(str(fonts / (face + ".ttf")), size * scale)
    box = g.textbbox((x * scale, y * scale), text, font, anchor=anchor)
    if box[0] < 0 or box[2] > canvas.width or box[1] < 0 or box[3] > canvas.height:
        raise ValueError(text)
    g.text((x * scale, y * scale), text, color, font, anchor=anchor)


def line(x, y, xx, yy, color=rule, width=1):
    g.line([int(n * scale) for n in (x, y, xx, yy)], fill=color, width=width * scale)


label(55, 46, "WINDOWS COMPUTER USE LAB    /    DEC 29, 2026", 20, blue, "consolab")
label(1304, 46, "CODEX 26.1218.14179.0     SKY 0.8.8", 20, muted, "consola", "rm")
label(52, 112, "Restoring the pointer left the input delay in place", 47, ink, "segoeuib")
label(
    55,
    174,
    "Stock Windows client   /   1,000 synthetic moves per second requested   /   Three trials",
    25,
    muted,
)
line(55, 215, 1305, 215)
label(55, 248, "Test phase", 21, muted, "seguisb")
label(345, 248, "95th percentile of delivery time", 21, muted, "seguisb")
label(1304, 248, "Received / sent", 21, muted, "seguisb", "rm")
for i in range(6):
    x = 345 + i * 115
    line(x, 284, x, 571)
    label(x, 598, f"{i / 4:g}", 18, muted, "consola", "mm")
label(981, 598, "ms", 18, muted, "consola")
phases = [
    ("Before control", "before"),
    ("Read only¹", "read"),
    ("Control active", "active"),
    ("Pointer restored²", "light"),
    ("After release", "after"),
]
for i, (name, phase) in enumerate(phases):
    y = 310 + i * 59
    sent, received, p95, _ = stats[phase]
    end = 345 + p95 * 0.46
    color = orange if phase in ("active", "light") else mint
    label(55, y, name, 25, ink, "seguisb")
    line(345, y, end, y, color, 20)
    label(end + 18, y, f"{p95 / 1000:.3f} ms", 23, color, "consolab")
    label(1304, y, f"{received:,} / {sent:,}", 22, ink, "consola", "rm")
line(55, 633, 1305, 633)
label(55, 677, "The system arrow returned during control", 31, ink, "segoeuib")
label(1304, 677, "TRIAL C   /   FIRST CLICK AT 0 s", 19, blue, "consola", "rm")
probes = [p for p in read(data / "pointer.csv") if p["run"] == "C"]
states = [p for p in read(data / "overlays.csv") if p["run"] == "C"]
t0 = next(p["ms"] for p in probes if p["arrow"] == 0)
t1 = next(p["ms"] for p in probes if p["ms"] > t0 and p["arrow"] > 0)
t2 = next(p["ms"] for p in states if p["windows"] == 2)
t3 = next(p["ms"] for p in states if p["ms"] > t2 and p["windows"] == 0)


def at(ms):
    return 345 + 960 * (ms + 4000) / 34000


label(55, 761, "Arrow pixels", 24, muted, "seguisb")
label(55, 816, "Control overlays", 24, muted, "seguisb")
for ts, name in [(t2, "0 s"), (t1, f"+{t1 / 1000:.2f} s"), (t3, f"+{t3 / 1000:.2f} s")]:
    line(at(ts), 735, at(ts), 841, "#6d7788")
    label(at(ts), 717, name, 18, muted, "consola", "mm")
for a, b, color, text in [
    (-4000, t0, mint, "144"),
    (t0, t1, orange, "0 pixels"),
    (t1, 30000, mint, "144 pixels"),
]:
    line(at(a), 761, at(b), 761, color, 34)
    label((at(a) + at(b)) / 2, 761, text, 18, "#101216", "segoeuib", "mm")
line(at(-4000), 816, at(30000), 816, rule, 34)
line(at(t2), 816, at(t3), 816, blue, 34)
label(
    (at(t2) + at(t3)) / 2,
    816,
    "Both overlay windows remained visible",
    18,
    "#101216",
    "segoeuib",
    "mm",
)
label(
    55,
    881,
    "Windows reported CURSOR_SHOWING even when the arrow, I-beam and hand drew zero pixels.",
    23,
    ink,
    "seguisb",
)
label(
    55,
    928,
    "¹ One trial.   ² Two trials immediately after a scheme reload. Other rows pool three trials.",
    20,
    muted,
)
label(
    55,
    965,
    "Delivery runs from SendInput to each matching WM_MOUSEMOVE. USB and display latency are outside this test.",
    20,
    muted,
)
canvas.resize((1360, 1010), Image.Resampling.LANCZOS).save(
    root / "pointer-delivery.png", optimize=True
)

"""A bounded motion probe. Never generates clicks, wheels or keys."""

import argparse
import csv
import ctypes as c
import time
from ctypes import wintypes as w
from pathlib import Path

u = c.WinDLL("user32")
k = c.WinDLL("kernel32")
P = c.POINTER
H = w.HWND


def fn(dll, name, result, *args):
    f = getattr(dll, name)
    f.restype = result
    f.argtypes = args
    return f


fg = fn(u, "GetForegroundWindow", H)
pid = fn(u, "GetWindowThreadProcessId", w.DWORD, H, P(w.DWORD))
vis = fn(u, "IsWindowVisible", w.BOOL, H)
mini = fn(u, "IsIconic", w.BOOL, H)
proc = fn(k, "OpenProcess", H, w.DWORD, w.BOOL, w.DWORD)
query = fn(k, "QueryFullProcessImageNameW", w.BOOL, H, w.DWORD, w.LPWSTR, P(w.DWORD))
close = fn(k, "CloseHandle", w.BOOL, H)
button = fn(u, "GetAsyncKeyState", c.c_short, c.c_int)


class Mouse(c.Structure):
    _fields_ = [
        ("x", w.LONG),
        ("y", w.LONG),
        ("data", w.DWORD),
        ("flags", w.DWORD),
        ("time", w.DWORD),
        ("extra", c.c_size_t),
    ]


class Input(c.Structure):
    _fields_ = [("type", w.DWORD), ("mouse", Mouse)]


if not u.SetProcessDpiAwarenessContext(c.c_void_p(-4)):
    raise RuntimeError("DPI context")
position = fn(u, "GetPhysicalCursorPos", w.BOOL, P(w.POINT))
send = fn(u, "SendInput", w.UINT, w.UINT, P(Input), c.c_int)
post = fn(u, "PostMessageW", w.BOOL, H, w.UINT, w.WPARAM, w.LPARAM)
rect = fn(u, "GetWindowRect", w.BOOL, H, P(w.RECT))
title = fn(u, "GetWindowTextW", c.c_int, H, w.LPWSTR, c.c_int)
at = fn(u, "WindowFromPoint", H, w.POINT)
metric = fn(u, "GetSystemMetrics", c.c_int, c.c_int)
counter = fn(k, "QueryPerformanceCounter", w.BOOL, P(c.c_longlong))
hz = fn(k, "QueryPerformanceFrequency", w.BOOL, P(c.c_longlong))
tick = c.c_longlong()
if not hz(c.byref(tick)):
    raise RuntimeError("clock")
freq = tick.value


def qpc():
    counter(c.byref(tick))
    return tick.value


def owner(h):
    n = w.DWORD()
    pid(h, c.byref(n))
    return n.value


def target(folder, fixture):
    window = fg()
    label = c.create_unicode_buffer(128)
    if (
        not window
        or owner(window) != fixture
        or not vis(window)
        or mini(window)
        or not title(window, label, 128)
        or label.value != "DesktopLab - Native Test"
    ):
        raise RuntimeError("No foreground fixture")
    h = proc(0x1000, False, fixture)
    if not h:
        raise RuntimeError("No fixture handle")
    try:
        name = c.create_unicode_buffer(4096)
        n = w.DWORD(len(name))
        if (
            not query(h, 0, name, c.byref(n))
            or Path(name.value).resolve() != (folder / "DesktopLab.exe").resolve()
        ):
            raise RuntimeError("Wrong image")
    finally:
        close(h)
    return window


def block(folder, fixture, phase, base, rate, seconds):
    window = target(folder, fixture)
    r = w.RECT()
    if not rect(window, c.byref(r)):
        raise OSError("rectangle")
    x0 = (r.left + r.right) // 2
    y = (r.top + r.bottom) // 2 + 35
    sx, sy, width, height = [metric(i) for i in (76, 77, 78, 79)]
    if not (
        sx <= x0 < x0 + 63 < sx + width
        and sy <= y < sy + height
        and x0 + 63 < r.right - 10
        and y < r.bottom - 20
    ):
        raise RuntimeError("geometry")
    flags = 0xC001 | (
        0x2000 if phase == "extra" else 0
    )  # diagnostic non-coalesced synthetic variant
    path = [
        (
            w.POINT(x0 + i, y),
            Input(
                0,
                Mouse(
                    int((x0 + i - sx + 0.5) * 65536 / width),
                    int((y - sy + 0.5) * 65536 / height),
                    0,
                    flags,
                    0,
                    0,
                ),
            ),
        )
        for i in range(64)
    ]
    actual = w.POINT()
    data = []
    stamp = time.time_ns() // 1000000
    start = qpc()
    slot = 0
    while slot < seconds * rate:
        due = start + slot * freq // rate
        wait = (due - qpc()) / freq
        if wait > 0:
            time.sleep(wait)
        slot = max(slot, (qpc() - start) * rate // freq)
        if slot >= seconds * rate:
            break
        i = slot % 126
        point, packet = path[min(i, 126 - i)]
        if any(button(v) < 0 for v in (1, 2, 4, 5, 6)):
            raise RuntimeError("Mouse button down")
        if fg() != window or at(point) != window or not vis(window) or mini(window):
            raise RuntimeError("Lost foreground or covered fixture")
        token = base + slot
        packet.mouse.extra = 0x36000000 + token
        ping = qpc()
        if not post(window, 0x8009, packet.mouse.extra, 0):
            raise OSError("PostMessage")
        before = qpc()
        if send(1, c.byref(packet), c.sizeof(packet)) != 1:
            raise OSError("SendInput")
        after = qpc()
        matched = (
            int((actual.x, actual.y) == (point.x, point.y)) if position(c.byref(actual)) else -1
        )
        if matched != 1:
            raise RuntimeError("Position changed outside the requested move")
        data.append((token, start + slot * freq // rate, ping, before, after, matched))
        slot += 1
    return data, (stamp, time.time_ns() // 1000000, start, qpc(), rate, seconds, len(data), base)


if __name__ == "__main__":
    choices = ("before", "read", "active", "after", "repeat", "light", "extra", "test")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("fixture", type=int, help="PID of this trial’s DesktopLab.exe")
    parser.add_argument("phase", choices=choices)
    parser.add_argument("rates", nargs="+", type=int, choices=(125, 250, 500, 1000))
    parser.add_argument("--delay", type=int, default=0, choices=range(11))
    args = parser.parse_args()
    folder, fixture, phase, rates = args.folder.resolve(), args.fixture, args.phase, args.rates
    if len(rates) > 8 or not (folder / "recv.csv").is_file():
        parser.error("Use a tagged fixture and up to eight blocks")
    if args.delay:
        time.sleep(args.delay)
    target(folder, fixture)
    index = choices.index(phase)
    with (
        (folder / (phase + "-sent.csv")).open("x", newline="") as f,
        (folder / (phase + "-blocks.csv")).open("x", newline="") as b,
    ):
        writer = csv.writer(f)
        summary = csv.writer(b)
        writer.writerow(["token", "due", "ping", "before", "after", "matched"])
        summary.writerow(["start_ms", "end_ms", "start", "end", "rate", "seconds", "n", "base"])
        for i, rate in enumerate(rates):
            data, meta = block(folder, fixture, phase, index * 100000 + i * 10000, rate, 2)
            summary.writerow(meta)
            writer.writerows(data)
            f.flush()
            b.flush()
            print(
                phase,
                rate,
                len(data),
                round(sum(r[4] - r[3] for r in data) * 1e6 / (freq * len(data)), 1),
                "us mean",
                flush=True,
            )

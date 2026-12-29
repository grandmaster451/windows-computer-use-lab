"""Draw just the cursor resources into private memory. No screenshots or input hooks."""

import argparse
import csv
import ctypes as c
import os
import struct
import subprocess
import time
import winreg
from ctypes import wintypes as w
from pathlib import Path


def bind(dll, name, result, *args):
    f = getattr(dll, name)
    f.restype, f.argtypes = result, args
    return f


class Cursor(c.Structure):
    _fields_ = [("size", w.DWORD), ("flags", w.DWORD), ("handle", w.HANDLE), ("point", w.POINT)]


user = c.WinDLL("user32", use_last_error=True)
gdi = c.WinDLL("gdi32", use_last_error=True)
H, P, I, U, B = w.HANDLE, c.c_void_p, c.c_int, w.UINT, w.BOOL
info = bind(user, "GetCursorInfo", B, c.POINTER(Cursor))
load = bind(user, "LoadCursorW", H, H, P)
metric = bind(user, "GetSystemMetrics", I, I)
clip = bind(user, "GetClipCursor", B, c.POINTER(w.RECT))
params = bind(user, "SystemParametersInfoW", B, U, U, P, U)
draw = bind(user, "DrawIconEx", B, H, I, I, H, I, I, U, H, U)
dc = bind(gdi, "CreateCompatibleDC", H, H)
dib = bind(gdi, "CreateDIBSection", H, H, P, U, c.POINTER(P), H, w.DWORD)
select = bind(gdi, "SelectObject", H, H, H)
flush = bind(gdi, "GdiFlush", B)
delete = bind(gdi, "DeleteObject", B, H)
delete_dc = bind(gdi, "DeleteDC", B, H)
create = bind(user, "CreateCursor", H, H, I, I, I, I, P, P)
destroy = bind(user, "DestroyCursor", B, H)


def require(value):
    if not value:
        raise c.WinError(c.get_last_error())
    return value


def pixels(handle):
    """Count changed RGB pixels on either black or white. -1 means unknown."""
    if not handle:
        return -1
    size = 32
    header = struct.pack("<IiiHHIIiiII", 40, size, -size, 1, 32, 0, 0, 0, 0, 0, 0)
    bits, bitmap, previous = P(), None, None
    surface = require(dc(None))
    try:
        bitmap = require(dib(surface, header, 0, c.byref(bits), None, 0))
        previous = require(select(surface, bitmap))
        image = (w.DWORD * (size * size)).from_address(bits.value)
        mask = 0xFFFFFF
        changed = set()
        for value in (0, 255):
            c.memset(bits, value, c.sizeof(image))
            if not draw(surface, 0, 0, handle, size, size, 0, None, 3) or not flush():
                return -1
            changed.update(i for i, color in enumerate(image) if color & mask != value * 0x010101)
        return len(changed)
    finally:
        if previous:
            select(surface, previous)
        if bitmap:
            delete(bitmap)
        delete_dc(surface)


def sample():
    state, region, vanish = Cursor(c.sizeof(Cursor)), w.RECT(), B()
    known = info(c.byref(state))
    bounds = tuple(metric(i) for i in (76, 77, 78, 79))
    actual = None
    if clip(c.byref(region)):
        actual = (region.left, region.top, region.right - region.left, region.bottom - region.top)
    return {
        "epoch_ms": time.time_ns() // 1000000,
        "flags": state.flags if known else -1,
        "current": pixels(state.handle) if known else -1,
        "arrow": pixels(load(None, 32512)),
        "ibeam": pixels(load(None, 32513)),
        "hand": pixels(load(None, 32649)),
        "clipped": int(actual != bounds) if actual else -1,
        "hide_typing": vanish.value if params(0x1020, 0, c.byref(vanish), 0) else -1,
    }


def stock_scheme():
    """Do not reload a custom scheme, missing file or non-default pointer size."""
    base = Path(os.environ["SystemRoot"]) / "Cursors"
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Control Panel\Cursors") as key:
        settings = dict(winreg.EnumValue(key, i)[:2] for i in range(winreg.QueryInfoKey(key)[1]))
    if settings.get("CursorBaseSize") != 32 or settings.get("Scheme Source") != 2:
        return False
    files = {
        "Arrow": "arrow",
        "Hand": "link",
        "Help": "helpsel",
        "No": "unavail",
        "NWPen": "pen",
        "UpArrow": "up",
        "SizeAll": "move",
        "SizeNESW": "nesw",
        "SizeNWSE": "nwse",
        "SizeNS": "ns",
        "SizeWE": "ew",
        "AppStarting": "working",
        "Wait": "busy",
    }
    for role, name in files.items():
        ext = ".ani" if role in ("AppStarting", "Wait") else ".cur"
        expected = base / ("aero_" + name + ext)
        if Path(os.path.expandvars(settings.get(role, ""))) != expected or not expected.is_file():
            return False
    return all(not settings.get(k) for k in ("IBeam", "Crosshair", "Pin", "Person"))


def transparent(state):
    return (
        state["flags"] == 1
        and state["clipped"] == 0
        and all(state[k] == 0 for k in ("current", "arrow", "ibeam", "hand"))
    )


def scope_ok(target, foreground, overlays, helpers):
    if target is None:
        return not helpers and not overlays
    return (
        target > 0
        and target == foreground
        and len(overlays) == 2
        and len(helpers) <= 2
        and overlays[0] == overlays[1]
        and overlays[0] in helpers
        and target not in helpers
    )


def permitted(target):
    """Only a known foreground target with its two overlays, or a completed session."""
    # Fail closed on an enumeration error, a competing owner or a different overlay type.
    tool = Path(os.environ["SystemRoot"]) / "System32" / "tasklist.exe"
    name = "codex-computer-use.exe"
    lines = subprocess.check_output(
        [str(tool), "/FI", "IMAGENAME eq " + name, "/FO", "CSV", "/NH"],
        timeout=3,
        creationflags=subprocess.CREATE_NO_WINDOW,
    )
    helpers = {
        int(row[1])
        for row in csv.reader(lines.decode("ascii", errors="replace").splitlines())
        if len(row) >= 2 and row[0].lower() == name
    }
    front = bind(user, "GetForegroundWindow", H)
    thread = bind(user, "GetWindowThreadProcessId", w.DWORD, H, c.POINTER(w.DWORD))
    visible = bind(user, "IsWindowVisible", B, H)
    get_class = bind(user, "GetClassNameW", I, H, w.LPWSTR, I)
    visitor = c.WINFUNCTYPE(B, H, w.LPARAM)
    enum = bind(user, "EnumWindows", B, visitor, w.LPARAM)

    def owner(window):
        pid = w.DWORD()
        return pid.value if thread(window, c.byref(pid)) else 0

    overlays = []
    label = c.create_unicode_buffer(128)

    @visitor
    def visit(window, _):
        if visible(window) and get_class(window, label, len(label)):
            if label.value == "CodexComputerUseCursorOverlay":
                overlays.append(owner(window))
            elif label.value == "CodexComputerUseSwiftOverlay":
                overlays.append(0)
        return True

    return bool(enum(visit, 0)) and scope_ok(target, owner(front()), overlays, helpers)


def reload_if_blank(allowed, observe=sample, scheme=stock_scheme, spi=params):
    """A single in-memory reload with an explicit caller-owned lifecycle check."""
    if not transparent(observe()):
        return "unchanged"
    if not scheme() or not allowed():
        return "blocked"
    time.sleep(0.12)
    if not transparent(observe()) or not allowed():
        return "blocked"
    require(spi(0x57, 0, None, 0))  # SPI_SETCURSORS, no profile write or broadcast.
    time.sleep(0.12)
    state = observe()
    if state["flags"] != 1 or not all(state[k] > 0 for k in ("current", "arrow", "ibeam", "hand")):
        raise RuntimeError("The system cursor is still not fully visible after one reload")
    return "restored"


def check():
    # Only private monochrome cursors. No call to SetCursor or SetSystemCursor.
    width, height = metric(13), metric(14)
    n = ((width + 15) // 16) * 2 * height
    for keep, invert, expected in ((255, 0, 0), (0, 0, 1024), (0, 255, 1024), (255, 255, 1024)):
        h = require(create(None, 0, 0, width, height, bytes([keep]) * n, bytes([invert]) * n))
        try:
            count = pixels(h)
            if count != expected:
                raise ValueError((keep, invert, count, expected))
        finally:
            require(destroy(h))
    if pixels(None) != -1:
        raise ValueError("An absent handle is not a transparent resource")
    if (
        not scope_ok(None, 5, [], set())
        or not scope_ok(5, 5, [1, 1], {1, 2})
        or any(
            scope_ok(*case)
            for case in [
                (None, 5, [], {1}),
                (None, 5, [0], set()),
                (5, 6, [1, 1], {1}),
                (5, 5, [1, 2], {1, 2}),
                (5, 5, [1, 1], {2}),
                (5, 5, [0, 0], {1}),
                (5, 5, [1], {1}),
                (5, 5, [1, 1], {1, 2, 3}),
                (1, 1, [1, 1], {1}),
            ]
        )
    ):
        raise ValueError("ownership checks")
    empty = {"flags": 1, "clipped": 0, "current": 0, "arrow": 0, "ibeam": 0, "hand": 0}
    ok = dict(empty, current=144, arrow=144, ibeam=26, hand=285)
    calls = []

    def trial(states, permissions=(True, True), stock=True):
        return reload_if_blank(
            iter(permissions).__next__,
            iter(states).__next__,
            lambda: stock,
            lambda *args: calls.append(args) or True,
        )

    for state in (
        ok,
        dict(empty, flags=0),
        dict(empty, flags=2),
        dict(empty, clipped=1),
        dict(empty, current=-1),
        dict(empty, ibeam=1),
    ):
        if trial([state]) != "unchanged":
            raise ValueError("unsafe reload")
    if (
        trial([empty], stock=False) != "blocked"
        or trial([empty], (False,)) != "blocked"
        or trial([empty, empty], (True, False)) != "blocked"
        or trial([empty, ok]) != "blocked"
        or trial([empty, empty, ok]) != "restored"
        or calls != [(0x57, 0, None, 0)]
    ):
        raise ValueError("recovery checks")
    try:
        trial([empty, empty, empty])
    except RuntimeError:
        if len(calls) != 2:
            raise ValueError("unexpected retry")
    else:
        raise ValueError("unchanged blank cursor was accepted")
    print("Cursor controls passed: transparent, black, white, inverse, absent")
    print("Recovery decisions passed with simulated input and a mock reload")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true")
    mode.add_argument("--record", type=Path)
    mode.add_argument(
        "--restore-after",
        action="store_true",
        help="After release only, reload the standard 32 px Aero scheme if blank",
    )
    mode.add_argument(
        "--restore-for",
        type=int,
        metavar="FOREGROUND_APP_PID",
        help="Explicitly restore during control of this app. Both pointers may be visible.",
    )
    parser.add_argument("--seconds", type=int, default=60)
    args = parser.parse_args()
    # The system-aware virtual screen and GetClipCursor can disagree on mixed-DPI displays.
    require(user.SetProcessDpiAwarenessContext(P(-4)))
    if args.check:
        check()
    elif args.restore_after or args.restore_for is not None:
        outcome = reload_if_blank(lambda: permitted(args.restore_for))
        print(outcome, sample())
        if outcome == "blocked":
            raise SystemExit(2)
    elif args.record:
        if not 1 <= args.seconds <= 300:
            parser.error("Use 1 to 300 seconds")
        with args.record.open("x", newline="") as f:
            first = sample()
            log = csv.DictWriter(f, fieldnames=first)
            log.writeheader()
            log.writerow(first)
            end = time.monotonic() + args.seconds
            while time.monotonic() < end:
                f.flush()
                time.sleep(0.05)
                log.writerow(sample())
    else:
        print(sample())

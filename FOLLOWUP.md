# Windows Computer Use · pointer recovery and input delay

**December 29, 2026** · Windows 11 Home 26H2, 26300.10251 x64 · Codex Desktop 26.1218.14179.0 · Computer Use 26.1218.102019 · Sky 0.8.8 · Windows window client. The two displays ran at 180 and 144 Hz. The mouse stayed at its existing 1000 Hz setting.

**I could restore the ordinary pointer while Computer Use was still active. Input delivery remained slower until release.** The stock client also lacked an accessible `close()` method. These findings call for separate fixes to cursor ownership, motion processing and session cleanup.

![Pointer recovery and tagged delivery time](pointer-delivery.png)

The [release report](https://github.com/openai/codex/issues/46675) had been open for 101 days and the [1000 Hz report](https://github.com/openai/codex/issues/57722) for 62 days. This follow-up separates the [earlier physical mouse comparison](REPORT.md) from controlled synthetic motion on the newer package.

## What the live client did

Three foreground trials used the same WinForms fixture. The stock Computer Use plugin handled the app actions. I verified each result against the fixture log and a fresh window observation. Each trial kept one session through final readback, then reset only its owning kernel once. Both native helper processes exited in all three trials.

| Trial | First action | What changed | Subsequent receipt |
| --- | --- | --- | --- |
| A | Click Count by element | Calling `await sky.close()` threw `TypeError: sky.close is not a function`. Both original helpers and cursor windows remained. | The same JS marker survived. A coordinate click brought Total to 2. |
| B | Set Sample to A29 | A guarded Windows scheme reload restored the ordinary pointer during control. | Element and coordinate clicks each delivered A29 once. Total reached 2. |
| C | Read the window, then click Count | The installed recovery script refused the post-release mode and a foreign target, restored the correct target and skipped an immediate repeat. | Another click brought Total to 2. Scrolling moved the list by two rows. |

The [fixture log](data/actions.csv) records actions relative to the first received input. In A, the close attempt started 3.260 s after the first click. The second click landed at +25.612 s. In B and C, the pointer was back for 29.94 and 17.69 seconds of remaining observed control respectively. Two cursors could be visible at once.

### Closing the owner

The exported client reported `target === "windows"`. Both `typeof sky.close` and `typeof sky.release_control` returned `"undefined"`. The installed Windows client base defines `close` on its prototype. In this package the trusted service advertises functions from `Object.keys(client)` and dispatches through own property descriptors. The prototype method never reaches the window client. A similarly named method on the full-desktop target does not establish availability on this target.

To reproduce on this version, use the supported Sky session in a disposable test kernel. Select the unique visible fixture, confirm Total 0, click Count and verify Total 1. Run the following cell and check the original processes and overlays independently. If the client is still open, obtain a fresh observation before testing another click. End the test with the normal owner cleanup.

```js
globalThis.phaseMarker = Date.now()
try {
  await sky.close()
  nodeRepl.write("close returned")
} catch (error) {
  nodeRepl.write(String(error))
}
```

**An idle turn remained in control.** In an earlier [single-click run](data/idle.csv), all 756 post-click overlay samples through +80.668 s still found both windows. The busier helper accumulated 17.578 CPU seconds in 57.836 seconds of observation, about 30.4% of one logical CPU. I explicitly reset the owner after this interval. The observation sets a lower bound on duration during a turn. It gives no automatic timeout.

In a **separate natural turn end**, an independent sampler followed two original process handles across the recorded completion event, with no manual reset in that interval. The last positive overlay poll was −903 ms. The first clear poll was −702 ms. The child was gone by −502 ms. The other helper was still alive at +45.072 s. See the [relative polls](data/turn-end.csv). This tracks visible cursor windows by class. It cannot timestamp the text banner independently or show whether capture or subscriptions were still active.

For now, finish the entire UI phase, verify delivery, then close the owning kernel once and verify exit. Keep unrelated work in an independent kernel. In a separate two-click check a marker in a separate Node kernel survived closing the CUA kernel. Bindings inside the closed kernel are lost. A visible pointer or a missing indicator cannot confirm process exit.

**Proposed owner change.** Give the trusted owner an explicit release operation that awaits native acknowledgement, disposes the old client, clears its cached handles and creates a fresh client on the next phase. Keep Stop, cancellation, timeout and owner death independent of the rendering loop. Scope cleanup to the correct session.

The [example lifecycle](lab/windows-phase.mjs) requires a fresh, closable host client before the first action. It refuses a client shaped like the current public window session. Its [tests](lab/check-phase.mjs) exercise the installed JS base with an inert transport. They check two phases, stale-client rejection, cancellation before input, simultaneous Stop and action failure, and delayed or failed close. The caller waits for the transport. A stalled transport still needs a host deadline and a separate recovery path. These tests cannot establish native teardown.

## Pointer recovery

[GetCursorInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getcursorinfo) reported CURSOR_SHOWING throughout the three trials. During control, the current cursor and three shared roles drew zero changed RGB pixels on both black and white surfaces. The probe uses [DrawIconEx](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-drawiconex) on a private 32 × 32 bitmap. A missing handle is recorded as −1. The healthy counts on this scheme were 144 for the arrow, 26 for the I-beam and 285 for the hand.

The blank intervals contained 582, 156 and 146 consecutive samples. A recovered on scoped reset. B and C recovered during control after one [SPI_SETCURSORS](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow) call each. The control overlays remained visible. The evidence shows transparent resources during active control. I did not reproduce a cursor stuck blank after exit in these runs. See [post-session reports](https://github.com/openai/codex/issues/25200#issuecomment-8147773432) and [custom scheme regressions](https://github.com/openai/codex/issues/71074).

The [standalone probe](lab/cursor.py) uses the Python standard library on Windows. The following commands are read-only.

    python -IB lab/cursor.py --check
    python -IB lab/cursor.py
    python -IB lab/cursor.py --record pointer-local.csv --seconds 60

If the cursor stays blank **after** ending control and verifying helper exit, run `python -IB lab/cursor.py --restore-after`. For a controlled foreground test where both pointers are wanted, use `python -IB lab/cursor.py --restore-for APP_PID` once, substituting the verified foreground application's process ID. Keep the official indicator and Stop available. Skip during user takeover.

Both modes check for two blank observations, an unclipped pointer, expected helper and overlay state, and the standard 32 px Aero scheme with its files intact. Recovery reloads the current system scheme across the Windows session. It writes no registry values, retains no service and leaves polling unchanged. A custom scheme, a hidden pointer, an unfamiliar overlay or an ambiguous result calls for inspection. Never loop the reload. Stock Windows [runs Computer Use in the foreground](https://learn.chatgpt.com/docs/computer-use#windows-foreground-use). Two visible pointers still share one desktop.

## Motion delivery

Each two-second block targeted 125, 500 or 1,000 synthetic moves/s. A tagged [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) call moved the pointer along a 64-pixel path inside the fixture. A separate ordinary message went to the same window immediately before each call. All 59,367 post-call position checks matched. The receiver saw all 59,367 ordinary messages. There were no duplicate tags. Per-monitor DPI awareness was essential to align virtual screen bounds with physical coordinates. I excluded an earlier mixed-DPI run that also contained user movement.

The table pools **only 1,000/s blocks** by condition. p95 and p99 measure elapsed time from the start of SendInput to dispatch of a matching WM_MOUSEMOVE in the fixture. Missing tags stay in the denominator for receipt counts and have no assigned latency. The tests do not measure USB polling, display scanout or physical motion-to-photon delay.

| Condition | Trials | Distinct moves / sent | p95 | p99 |
| --- | --- | ---: | ---: | ---: |
| Before control | A, B, C | 11,994 / 11,996 | 0.229 ms | 0.310 ms |
| Window read, one helper present | C | 3,995 / 3,998 | 0.276 ms | 0.438 ms |
| Active, ordinary cursor blank | A, B, C | 11,690 / 11,966 | 1.068 ms | 1.457 ms |
| Active, immediately after reload | B, C | 7,696 / 7,950 | 1.100 ms | 1.463 ms |
| Active, forced individual messages | B | 3,982 / 3,982 | 6.081 ms | 9.558 ms |
| Active, normal flags again | B | 3,770 / 3,983 | 1.252 ms | 1.703 ms |
| After scoped reset | A, B, C | 11,987 / 11,992 | 0.244 ms | 0.340 ms |

* **Process versus control.** In C, reading the window kept one helper alive and left the pointer normal. The large change came with control. A post-turn survivor could still be doing other work. Its presence alone is insufficient evidence of lag.
* **Input versus general scheduling.** Pooled p95 time inside SendInput grew from 0.141 to 0.711 ms during control. The ordinary message also slowed from 0.062 to 0.276 ms. The increase reaches both the sending call and the receiving window. DwmFlush p99 stayed below 8 ms in the ordinary blank-pointer blocks. This compositor probe can miss pointer-specific stalls.
* **Rate dependence.** In A the overlay thread used 5.0–7.4% of one logical CPU at 125/s, 27.6–32.1% at 500/s and 55.8–56.2% at 1,000/s. In the earlier physical 1000 → 125 → 1000 Hz comparison the user observed stutter, smooth movement and stutter again. Injected and physical movements can follow different paths.
* **Coalescing.** Windows normally [combines WM_MOUSEMOVE messages](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-mouseinput). Forcing individual messages recovered every tag but increased tail latency. The missing individual moves do not establish lost USB packets or lost clicks.
* **Competing explanations.** Cross-machine [single-display Intel Arc evidence](https://github.com/openai/codex/issues/57722#issuecomment-8162915201) makes a specific GPU or dual monitors unnecessary for this symptom. Device firmware, scheduling, other input hooks and GPU effects may still change its severity. The current data do not justify lowering helper priority or changing mouse settings.

### When delivery takes longer than one input interval

At 125 moves/s the nominal interval is 8 ms. At 1,000/s it is 1 ms. In trial A, active delivery p95 was similar at these two rates (1.097 and 1.169 ms). The same delay therefore consumes a much larger fraction of the interval at the higher rate. This offers one explanation for the difference in feel.

| State | Moves/s | Unsent slots | Sent without a distinct match | Matched deliveries over one interval | Of those, SendInput also over |
| --- | ---: | ---: | ---: | ---: | ---: |
| Active, A | 125 | 0 | 0 | 0 / 500 | 0 |
| Active, A | 500 | 0 | 7 | 0 / 1,993 | 0 |
| Before, A–C | 1,000 | 4 | 2 | 2 / 11,994 | 1 |
| Read only, C | 1,000 | 2 | 3 | 1 / 3,995 | 0 |
| Active, A–C | 1,000 | 34 | 276 | 814 / 11,690 | 46 |
| Pointer restored, B–C | 1,000 | 50 | 254 | 645 / 7,696 | 37 |
| After reset, A–C | 1,000 | 8 | 5 | 5 / 11,987 | 2 |

All three active 1,000/s runs had deliveries over 1 ms. The counts were 357/3,867 in A, 188/3,913 in B and 269/3,910 in C. **In 768 of the 814 cases the sending call returned within 1 ms.** A test that stops its clock when SendInput returns misses these cases. The data cannot locate the delay inside the helper or the OS.

The [recorder](lab/delivery.py) compares elapsed counter ticks against one nominal period, starting at the actual call. Equality is on time. The [offline check](lab/recheck.py) repeats the comparison from [individual intervals](data/latency.csv). Unsent slots reflect scheduling of the producer. A sent tag without its own matching message has unknown delivery time. The interval is a reference for comparing rates. Actual send spacing varies, and exceeding it does not imply a skipped display frame or a lost hardware packet.

## Candidate for the overlay thread

The [original investigation](https://github.com/openai/codex/issues/57722) describes a synchronous mouse callback sharing a thread with per-move window ordering. A [standalone modification](https://github.com/openai/codex/issues/57722#issuecomment-8096940716) reportedly improved physical movement. Microsoft [recommends prompt handoff from low-level callbacks](https://learn.microsoft.com/en-us/windows/win32/winmsg/lowlevelmouseproc). These observations motivated an independent Win32 test. The production helper's internal call sequence remains uninstrumented here.

[Dispatch.cs](Dispatch.cs) uses synchronous messages to a private test window, two non-activating surfaces, two deliberate ordering faults per phase and separate sequenced control messages. [CursorFrames.cs](CursorFrames.cs) presents the latest position and rejects stale work after Stop. In the paced modes [DwmFlush](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmflush) supplies an approximate presentation clock. Each row pools six three-second phases, with 18,000 offered slots per mode and reversed order within each series.

| Mode | Sent | Draws | Ordering calls | Process CPU | Waits ≥1 ms | p95 per phase |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Re-raise on draw | 17,993 | 17,977 | 35,978 | 8,621 ms | 10 | 88–111 µs |
| Guard ordering | 17,991 | 17,987 | 24 | 3,466 ms | 4 | 78–84 µs |
| Guard and pace draws | 17,992 | 3,240 | 24 | 1,529 ms | 4 | 107–127 µs |
| Separate input and pace draws | 17,994 | 3,242 | 24 | 1,528 ms | 1 | 120–135 µs |

Each mode delivered 354/354 control messages and released once per phase. The split loop used about 82% less process CPU than re-raising on every draw. Its p95 was higher. Guarding alone gave the lowest p95, so I would test it first in an instrumented build. Timing here covers synchronous message dispatch, a different metric from the stock-client table. The controls are synthetic and the test installs no input hook.

The [first two series](https://github.com/grandmaster451/windows-computer-use-lab/blob/9ec494ce293ee9e2ba4af40dcb5d95310140e682/data/dispatch.csv) had zero split-loop waits of 1 ms or more. The [third series](data/dispatch.csv) used the updated cancellation path and recorded one such wait at 1.404 ms. These short runs do not establish a hard latency bound.

**Cancellation under load.** A subsequent [concurrency test](FrameTests.cs) pauses the drawing thread inside its first callback. A different thread publishes 1,000 positions and calls `RequestStop()` twice. After that callback returns, the queued presentation and ordering repair are skipped. The UI thread releases its resources once. A second [Win32 check](LayerBench.cs) verifies that cancellation leaves both test windows alive until the UI thread disposes them. Cancellation cannot interrupt a draw already in progress. A permanently stuck rendering thread still requires independent recovery by the host.

Keep clicks, wheel input, keys, consent, Stop and ownership changes on a separate reliable path. Repair ordering on verified visibility, occlusion, focus or topology changes. Pair adjacency alone can miss a covering window. On release, restore the exact previous cursor resources even on error and discard stale callbacks. Test the next phase in the same kernel and ensure another session survives.

## Reproduction and data

From the repository root on Windows x64, use Python 3.10+ and Windows PowerShell with .NET Framework 4.8. The first commands are offline. The dispatch test shows two small, non-activating markers for about 24 seconds. It never moves the system pointer.

    python -B verify.py
    powershell.exe -NoProfile -File .\verify.ps1
    powershell.exe -NoProfile -File .\verify.ps1 -Dispatch

The [aggregates](data/delivery.csv), [individual intervals in 100 ns units](data/latency.csv), [cursor samples](data/pointer.csv), [window observations](data/overlays.csv), [action records](data/actions.csv) and [dispatch results](data/dispatch.csv) contain relative timing and counters. The recorder uses the first received input as time zero in each trial. The separate turn-end file uses task completion as time zero. To redraw the chart on Windows with Pillow installed, run `python -B -m lab.chart`.

**Optional live movement.** Use an idle test desktop with no held buttons. Start the fixture in a fresh directory. It takes focus and prints its PID. Use a second terminal for the movement command, replace APP_PID with that PID and return focus to the fixture within the delay. The producer sends motion only. It stops on unexpected focus, occlusion, button state or position. The check and the Windows input call cannot be atomic. Never run this on a busy desktop.

    powershell.exe -NoProfile -File .\lab\run.ps1 -Tagged -OutDir .\trial -Seconds 100
    python -IB lab/drive.py trial APP_PID before 1000 1000 --delay 5

Run one block group per label. Use the approved desktop client for the actions listed in A, B or C. A test operator can issue the producer command from a background process without taking focus. Use `read` after inspection, `active` after first input, `light` after a reload, `extra` for the non-coalescing diagnostic, `repeat` for normal flags and `after` after release. The published producer has extra safeguards for button state and position drift. When the fixture closes, run `python -IB lab/delivery.py trial`. Keep local raw files private.

Optional host-side example on the tested package, from PowerShell with Node.js installed. It reads the installed JS client base and supplies a mock transport. It never opens a native session.

    $res = (Get-AppxPackage OpenAI.Codex).InstallLocation
    $src = 'app/resources/cua_node/bin/node_modules/@oai/sky/dist/project/cua/sky_js/src'
    node --unhandled-rejections=strict lab/check-phase.mjs (Join-Path $res "$src/targets/windows/internal/computer_use_client_base.js")

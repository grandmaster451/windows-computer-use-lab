# Windows Computer Use · mouse motion and release

**December 29 update · [Stock client tests, cursor recovery and proposed fix](FOLLOWUP.md)**

On Desktop 26.1218.14179.0, Windows reported a visible cursor while the arrow, I-beam and hand drew zero pixels. One guarded scheme reload restored them during control. Two clicks and scrolling still worked. Motion delivery remained slower. Calling `sky.close()` on the live window client raised a TypeError. Both helpers exited after one reset of the owning kernel.

[![Stock client delivery times and a timeline of cursor recovery](pointer-delivery.png)](FOLLOWUP.md)

At 1,000 synthetic moves/s, **814 of 11,690 matching messages** arrived more than one nominal interval after the call began during control. Only 46 of these sending calls themselves exceeded 1 ms. The [rate comparison](FOLLOWUP.md#when-delivery-takes-longer-than-one-input-interval) also counts unsent slots and unmatched tags separately.

Run `python -IB lab/cursor.py` for a read-only check. See [recovery limits](FOLLOWUP.md#pointer-recovery) before using either restore option. [Relative event times](data/latency.csv) and [an independent Windows message-loop test](Dispatch.cs) are included.

## December 28 · physical mouse comparison

[Visual report (PDF)](Windows-Computer-Use.pdf) · [Full engineering report](REPORT.md) · [DWM chart](windows-input.png) · [Download source and data](https://github.com/grandmaster451/windows-computer-use-lab/archive/refs/heads/main.zip)

**The pointer stuttered at 1000 Hz, felt smooth at 125 Hz and stuttered again at 1000 Hz.** The cursor overlay thread used 48.1% of one logical CPU during dense motion at 1000 Hz and 8.5% at 125 Hz. These short samples measure CPU time. The visible stutter is a user observation.

In a separate nine-second synthetic replay, raising two test windows on every event took 17,806 calls. Two guarded runs took four calls each. Both still missed timer slots. The prototype needs a physical mouse test in a candidate Windows build.

[![Timeline and measurements](Windows-Computer-Use-1.png)](Windows-Computer-Use.pdf)

Independent reproduction and design proposal for [openai/codex#57722](https://github.com/openai/codex/issues/57722), [#46675](https://github.com/openai/codex/issues/46675), [#56941](https://github.com/openai/codex/issues/56941) and [#57101](https://github.com/openai/codex/issues/57101).

On December 28, 2026, the original [control-release report](https://github.com/openai/codex/issues/46675) was 100 days old. The [1000 Hz stutter report](https://github.com/openai/codex/issues/57722) was 61 days old. Both were open. The [October Calculator experiment](https://github.com/openai/codex/issues/46675#issuecomment-6241407123) tested release between UI phases. The December motion tests address a separate symptom.

This repository contains source, public links and relative counters. It needs no account, administrator rights, Internet connection, driver changes or Codex modifications for the offline checks. No executables are included.

## Inspect and verify

Run from the extracted directory. Python 3.10+ and Windows PowerShell with the .NET Framework 4.8 x64 compiler are sufficient.

    python -B verify.py
    powershell.exe -NoProfile -File .\verify.ps1
    powershell.exe -NoProfile -File .\verify.ps1 -Order

The first command recomputes the measurements. The second runs a deterministic test with no desktop interaction. The third briefly displays the test program's own small marks and checks order, occlusion, activation and destruction. The checks never inject input, hide the system cursor or change polling settings.

For an optional time-based replay, run `verify.ps1 -Replay` on a quiet Windows test desktop. It creates two transparent, click-through surfaces with small blue dots for six nine-second phases. The output directory is printed at the end. Review it locally with `python -B lab/motion.py <directory>`. The checker flags unexpected calls, including disturbances from other topmost windows. The replay tests the cost of ordering the two surfaces. It uses timed synthetic work, not USB packets or the Codex helper.

## What the code implements

* `CursorFrames.cs` publishes only the newest motion position. A single UI thread presents it on a display tick and handles topology changes. Use a fresh instance per session. Any worker can call `RequestStop()` to discard pending visual work. The UI thread calls `Stop()` to release its resources once. Keep clicks, scroll, keys, safety decisions and stop requests out of the motion buffer. The product needs an independent control path.
* `FrameTests.cs` checks six input and display combinations, 100,000 concurrent publishes, negative multi-monitor coordinates and duplicate disposal. One test holds a draw open, publishes 1,000 updates and requests cancellation twice before letting the draw finish. It checks for zero new draws or ordering repairs and exactly one release on the UI thread. At 1000 Hz and 180 Hz, 9,000 synthetic moves yield 1,620 draws across nine simulated seconds.
* `LayerBench.cs` compares repeated topmost calls with a guard. The actual Win32 integration test uses 1,000 synthetic positions, 180 frame ticks, two forced inversions and one release. It makes 180 position updates, four ordering calls and destroys both test windows without activating them. The third-window test confirms that checking only the relative order of the pair can miss an overlapping window. It uses a known test window. The production implementation needs a trustworthy signal for occlusion, display, focus and visibility changes. Never reassert topmost over secure UI.
* The prototype only addresses the visual update path. The real helper also needs bounded ownership, emergency stop, capture cleanup, restoration of the user's exact cursor and a completion acknowledgement. No tests here install hooks or run a modified helper.

## Reproduce in the stock client

Use a blank Windows test desktop. A screenshot of an occluded application can contain unrelated pixels. Select a single visible fixture and stop if the image and accessibility tree disagree. Run one bounded trial per fresh directory.

    powershell.exe -NoProfile -STA -File .\lab\run.ps1 -OutDir .\trial1 -Seconds 60 -Probe primary -Still -Pace

In the supported Computer Use runtime, select the exact returned window named `DesktopLab - Native Test`. Record the timestamps around each action. The fixture has a Sample field, Count button and a static list. Use the same window and workload across the comparison.

1. Read its tree and screenshot. For the control, read the tree again after ten seconds without activation. Verify Total 0.
2. In a fresh trial, confirm the window already has focus. Call `sky.activate_window({window})` once. Leave the session open for ten seconds, then re-read the tree. Expect Total 0. Repeat with the window's named Raise action in a separate run.
3. For the motion case, compare natural motion at the original polling rate against a temporary lower rate on the same mouse. Record the actual setting and restore it. Keep the fixture in front. Use continuous motion across the same region and repeat in reverse order. Input from an agent drag does not establish physical polling rate.
4. Record the visible indicator, release time, process activity, actual input and frame intervals separately. Compare normal Stop, interrupt, Escape and explicit scoped reset in separate runs. Verify the new session can take control after the old one ends. Never terminate unrelated helpers.
5. Recalculate with `python -B lab/motion.py trial1`. The default dense threshold in this helper is 600 messages/s. For the two-rate comparison use the supplied `verify.py`, which applies the rate-relative threshold below. Raw counters stay local. Performance counter names are English on the test machine.

## Read the evidence

* `data/mouse.csv` contains foreground intervals with valid registration, two visible helper-owned overlays and one owner, both at this and the previous observation. It includes inactive motion intervals as well. The comparison uses bins of 90–150 ms with at least 60% of the configured rate. CPU is the overlay thread's CPU time divided by sampled wall time. WM_INPUT dispatch frequency is a proxy. Input gaps can reflect pauses in motion and scheduling effects. There is no physical-to-photon measurement.
* `data/activation.csv` contains valid per-poll DWM 3D values in hundredths of a percent. The summary uses 1.5 to 9 seconds after the action marker, with the end excluded. For the read control the marker is the corresponding observation interval. The panel count is the closest sample within 120 ms. This is the busiest valid DWM 3D engine, not total GPU utilization or frame latency.
* `data/pause.csv` records one interval between actions. Time zero is the first poll without overlays. Both returned at 4,475 ms. Four process polls inside this interval each found one helper. The difference in cumulative helper CPU time was 906 ms over 3,209 ms, or 28.23% of one logical CPU. The two instruments sampled at different rates. The process polls do not identify the work being performed.
* `data/cleanup.csv` includes the 21 earlier explicit-reset runs with adequate follow-up. The origin is the last positive overlay poll. The checker requires at least five seconds of follow-up, checks gaps, and counts live helpers beyond two seconds. The later mouse comparisons are separate. An idle helper, an active capture and a visible overlay are different states.
* `data/replay.csv` contains timer slots, work duration, API call counts and order checks. A and B used reversed phase order. C caught two extra calls on the first slot. D records initial repairs separately and repeats the 1000 Hz comparison. Missed slots remain in the denominator. The analyzer retains the anomaly rather than treating the historical run as a clean pass.
* `github.csv` indexes the public issues read directly and the PR candidates. `queries.csv` lists discovery queries. These are a snapshot as of 28 December 2026. Results include false positives and duplicates between searches. Issue #24301 advertised four comments and returned three via both comments and timeline endpoints. No inference is drawn about the fourth.

## Background route

    powershell.exe -NoProfile -STA -File .\lab\run.ps1 -OutDir .\wpf1 -Seconds 68 -SelfTest -Wpf
    python -B lab/check.py wpf1

This option tests a separate WPF fixture, a visible local status panel and a stop button. The client validates its own child PID and controls, disables UI Automation AutoSetFocus on that client, writes and reads back a test token, invokes Count and waits for the receiver. It stops on activation, timeout, cancellation or mismatch. A WinForms control took focus in an earlier trial, so the background test is restricted to WPF. The panel is a test client status, not the native ChatGPT indicator. No third-party application is targeted.

The anonymized test in `data/wpf` uses relative milliseconds in the original timestamp column. It recorded 144 ordered receipts, zero target activations and zero foreground changes at the sampled endpoints. For the 120 pairs at 10 pairs/s, the 95th percentile was 9 ms from the client call to the receiver's event log. This measures delivery, not screen presentation. One earlier run had a foreground change between two samples without target activation. Short changes can escape sampling.

The optional `lab/Monitor.ps1 -Seconds 60` observes the current Windows session's helper count and visible overlay class. It does not control, stop or restart any other application. It can miss short transitions. It has no auto-start.

## References

[Windows low-level mouse callbacks](https://learn.microsoft.com/en-us/windows/win32/winmsg/lowlevelmouseproc) · [Raw Input](https://learn.microsoft.com/en-us/windows/win32/inputdev/about-raw-input) · [SetWindowPos](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos) · [AutoSetFocus](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomation2-put_autosetfocus) · [Codex contribution guide](https://github.com/openai/codex/blob/main/docs/contributing.md)

## License

The [MIT license](LICENSE) covers original source code and documentation. The GitHub issue and pull request titles in the index belong to their respective authors.

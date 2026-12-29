# Windows Computer Use still lags after 100 days of reports · 1000 Hz reproduction and test kit

[December 29 follow-up on 26.1218.14179.0](FOLLOWUP.md) covers a real close attempt, process lifetime across turn end, cursor transparency, an in-session recovery and message delivery at 1,000 synthetic moves/s. The original December 28 report follows.

I’m [@grandmaster451](https://github.com/grandmaster451) on GitHub. I reported the persistent control overlay on September 19 in #46675 and reproduced it again on October 17. As of December 28, 2026, 100 days later, the issue is still open. I reported system-wide lag on October 31 and again on December 15 in #56941. On December 28, I reproduced pointer stutter at 1000 Hz on the same machine.

The separate report specific to 1000 Hz, #57722, has been open for 61 days since October 28. Another user reproduced it on my current desktop build on December 26. I’m asking for a fix that keeps the original mouse setting and releases control after the last verified UI action.

I’m using Codex Desktop 26.1218.6710.0, Computer Use 26.1218.51550 and @oai/sky 0.8.8 on Windows 11 Home build 26300.10251. My displays run at 180 and 144 Hz. The mouse is a LAMZU Thorn with the Pro 1K receiver at 800 DPI.

## What I see

While the ChatGPT control banner is visible, the pointer jumps and scrolling feels delayed across Windows. In a 1000 → 125 → 1000 Hz comparison, movement felt smooth at 125 Hz. The stutter returned immediately when I restored 1000 Hz with control still active. I want to keep the normal mouse setting, the visible indicator and the ability to interrupt the agent.

My foreground test app counted WM_INPUT dispatches and measured CPU time on the thread that owned both visible CodexComputerUseCursorOverlay windows. During dense movement at 1000 Hz, that thread used 468 ms of CPU over 973 ms, or 48.1% of one logical core. At 125 Hz it used 360 ms over 4,218 ms, or 8.5%. The app received 791 and 520 messages respectively. Both quiet samples showed zero added thread CPU time.

These were short natural movements at different speeds. The test measures dispatch and CPU time. I still need a direct measurement of physical input to visible cursor movement. Another user on the same build reported that lowering the rate helped only partially. In #62207 the overlay froze while the Windows pointer still moved. Please measure both paths.

- [#57722 · comment 8094747507](https://github.com/openai/codex/issues/57722#issuecomment-8094747507)
- [#57722 · comment 8096940716](https://github.com/openai/codex/issues/57722#issuecomment-8096940716)
- [#57722 · comment 8116249106](https://github.com/openai/codex/issues/57722#issuecomment-8116249106)
- [#62207](https://github.com/openai/codex/issues/62207)

## How to reproduce the control transition

1. Open the included WinForms fixture on a clear desktop. Keep it in the foreground. Read the accessibility tree and screenshot, then read the tree again after ten seconds. The counter stays at zero and no cursor overlays appear.
2. Repeat with a fresh session. Call sky.activate_window once on the already active window. Leave it open for ten seconds without clicking or typing. In two runs with zero raw mouse events, both overlays appeared. The busiest DWM 3D engine averaged 19.21% and 17.36% from 1.5 to 9 seconds after the call. The two read controls averaged 0.22% and 0.73%. The accessibility Raise action also started control.
3. Repeat with physical mouse movement at the original rate. Check the cursor, scroll a list and verify the target received each action once. Then compare ordinary completion, Escape, interruption and explicit session reset.

The DWM readings show a cost even at rest. They cannot establish the cause of mouse lag. In one pause between actions, 4,475 ms elapsed between the first poll with no overlays and their return. All four process polls in that interval showed one helper. Its CPU time increased by 906 ms over 3,209 ms, or 28.2% of one logical core. In 21 explicit-reset trials, all 412 process samples taken more than two seconds after the last visible overlay showed zero native helpers. I still see occasional lag after ordinary completion. That path needs a separate trace.

## What I tested and what I’d change

1. Keep physical motion handling short. The report in #57722 points to repeated topmost calls on the overlay thread. I reproduced the cost independently with two test windows. At 1000 synthetic events/s, one nine-second run made 17,806 ordering calls. In two guarded runs the windows needed four calls each to repair two forced order changes. A third window covering the pair exposed a limitation of checking only their relative order.

   The included C# prototype keeps the newest motion sample and presents it once per display tick. Its Win32 test delivered 1,000 synthetic positions in 180 updates, fixed both inversions and released both test windows once. Keep clicks, wheel input, keys and emergency stop independent of this buffer. Recheck visibility and order when the foreground, display or window stack changes. The replay still missed timer slots, so please test the actual helper with physical motion.

2. Skip activation for read-only inspection. If the target is already active, avoid entering control solely to raise it. Scope capture, input ownership and accessibility subscriptions to the work that needs them. Add a supported release operation after the last verified UI action while the rest of the turn continues. Keep Stop and Escape available throughout. Report completion only after cleanup is acknowledged. Test cancellation, stale callbacks and two concurrent sessions.

   On October 17, I tested a local release_control() candidate with Sky 0.7.8 in Calculator. I verified 7, released control, then reacquired the window and verified 75. Both releases completed within the same turn, in 651 and 643 ms. The first new screenshot took 3,157 ms. The native helper stayed alive. End of turn invalidated the old window and screenshot bindings, so the client needs to reacquire them on the next UI phase.

   I checked the bundled Stop, Interrupt and SubagentStop hooks and reviewed #42110, #61437 and #65311. They cover hook registration, dormant REPL startup and notification data. I’d like to verify what actually closes on Windows after these notifications, including capture sessions and UI Automation subscriptions. A recent report on the same desktop build describes a persistent capture border with a different helper.

- [#46675](https://github.com/openai/codex/issues/46675)
- [#46675 · comment 6241069611](https://github.com/openai/codex/issues/46675#issuecomment-6241069611)
- [#46675 · comment 6241407123](https://github.com/openai/codex/issues/46675#issuecomment-6241407123)
- [#56941 · comment 6537097795](https://github.com/openai/codex/issues/56941#issuecomment-6537097795)
- [#56941 · comment 7726525110](https://github.com/openai/codex/issues/56941#issuecomment-7726525110)
- [#57101 · comment 8118219150](https://github.com/openai/codex/issues/57101#issuecomment-8118219150)
- [#65389](https://github.com/openai/codex/issues/65389)
- [PR #42110](https://github.com/openai/codex/pull/42110)
- [PR #61437](https://github.com/openai/codex/pull/61437)
- [PR #65311](https://github.com/openai/codex/pull/65311)

3. Offer background actions when the target supports them. My separate WPF client used UI Automation SetValue and Invoke with AutoSetFocus disabled. It verified all 144 ordered deliveries with zero target activations and no foreground changes at the sampled endpoints. A WinForms control took focus in an earlier test. Check the provider, verify the result and stop on unexpected focus changes. For unsupported controls, request foreground access explicitly.

4. Keep the stop path responsive even if a provider stalls. Bound tree traversal and unsubscribe idle observers. Test large lists and a blocked provider. On cancellation, restore the exact previous pointer, release capture and ignore callbacks from the old session. If the client reports a busy request, identify the owner and provide a scoped cancel or wait option. A covered window returned the correct tree but another app’s pixels in my test. Fail closed on a mismatch before any coordinate action.

- [#45121](https://github.com/openai/codex/issues/45121)
- [#57237](https://github.com/openai/codex/issues/57237)
- [#60437](https://github.com/openai/codex/issues/60437)
- [#61704](https://github.com/openai/codex/issues/61704)
- [#24301](https://github.com/openai/codex/issues/24301)

Could you test a Windows build that skips redundant topmost calls during physical motion and exposes a completion signal for the owning session? I can compare it on the same machine at 1000 Hz and verify pointer smoothness, scrolling, Alt+Tab, Escape and cleanup. If you need a trace, please let me know which providers and time window would be useful.

[Visual report](Windows-Computer-Use.pdf) · [Test instructions](README.md) · [Measurements](data/) · [GitHub index](github.csv)

# Local Chrome acceptance (requires a private built WebGL artifact)

The existing `WebPreviewBuild` supports `ORDER_LOCAL_WEB_ACCEPTANCE=1` and
writes `LOCAL_ACCEPTANCE_ONLY.txt`. Use a private temporary output and a
disposable Chrome profile on loopback. Never publish this build or enter an
online room. No runtime test bridge is required. The steps below are manual:
the Unity IMGUI buttons are pixels, not DOM elements.

1. Open the private build and Settings. On a desktop supporting the four
   choices, select a different supported screen size. Record the displayed
   dimensions, the actual canvas drawing buffer and its CSS box from Chrome
   DevTools:
   ```js
   (() => {
     const c = document.querySelector('#unity-canvas');
     if (!c) throw Error('Unity canvas unavailable');
     const r = c.getBoundingClientRect();
     return { buffer: [c.width, c.height], css: [r.width, r.height],
              viewport: [innerWidth, innerHeight], dpr: devicePixelRatio };
   })()
   ```
   Confirm dropdown rows are distinct and clickable at their visible centers,
   outside click dismisses without triggering controls beneath, and Escape
   closes the dropdown before leaving Settings. Reload the same private page
   and check selected size, buffer, display box and actual click targets again.
   Do not infer success from the label alone: if browser-driven resize overrides
   the drawing buffer, record the mismatch.
2. Start a local two-player match with an explicit seven-card custom hand.
   Record the initial counts on both sides. Insert one available creator card
   on blue's lane and confirm six remain; end that turn. Use the existing
   archive export control and keep the downloaded synthetic match.
3. Return to the sandbox and import that archive with the existing picker.
   Select the committed step: verify its recorded card appears in the read-only
   preview, leave and reopen the same archive, and verify selection persists.
   The sandbox and its replay must remain unchanged unless **Открыть в
   песочнице** is explicitly pressed. For the repeat test, do not apply it.
   Choose **Повторить стартовую руку**, confirm the setup shows the original
   seven-card counts, then **Новая игра**. Verify an empty board, first turn,
   the original seven cards on both sides, and no existing online room.
   Export this new archive: its history must contain one `start` step, not
   the prior committed turn. Delete the disposable profile/artifacts afterward.

The editor acceptance checks share the real local archive/repeat/start flow,
settings save/read keys, HUD scale and dropdown geometry. They do not prove
Chrome rendering, browser persistence, or Unity's WebGL buffer behavior.

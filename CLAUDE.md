# CLAUDE.md

## Target platform: WebGL

For every update and/or change, always reconsider WebGL compatibility and performance:

- **Compatibility** — avoid APIs and features unsupported or unreliable on WebGL (e.g. `System.Threading` threads, synchronous file I/O, `System.IO` on local paths, native plugins without a `.jslib` counterpart, compute shaders, geometry shaders). Prefer coroutines/async that run on the main thread.
- **Performance** — keep draw calls, shader passes, overdraw, texture sizes and GC allocations low; avoid per-frame allocations (LINQ, boxing, string concatenation, closures in `Update`); be mindful of build size and memory (managed heap) limits.
- When a change has a WebGL trade-off or risk, call it out explicitly.

## Window access: Unity Editor

Screen control (computer use: screenshots, mouse, keyboard) is allowed on the Unity Editor window, to trigger recompiles/refreshes, enter Play mode and check visual results. Keep to the Unity window: other apps still need the user's say-so.

- Diagnose from code, assets and the Unity Editor log (`%LOCALAPPDATA%\Unity\Editor\Editor.log`) first; use the window to confirm what the log can't show.
- Leave the user's unsaved work alone: don't save, discard or close scenes unless the task needs it, and say so when it does.

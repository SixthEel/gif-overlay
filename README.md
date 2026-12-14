# GIF Overlay — Avalonia port

A cross-platform Avalonia port of the WinForms "GIF overlay" app. It has two kinds of window:

- **Manager window** ([MainWindow.axaml](src/GifOverlay/Views/MainWindow.axaml)) — load GIFs, set the scale, toggle click-through, show/close overlays.
- **Overlay windows** ([GifOverlayWindow.cs](src/GifOverlay/Views/GifOverlayWindow.cs)) — one borderless, always-on-top, transparent, draggable window per displayed GIF.

Built and verified against **.NET 10** and **Avalonia 12.0.5** with **Avalonia.Labs.Gif 12.0.2**.

## Running and building

Two bash scripts wrap the common flows. They only call `dotnet`, so nothing is hidden from you.

```bash
./run.sh                                        # build (Debug) and start the app
./run.sh --selftest fixtures/anim_40x24_3f.gif  # platform capability report
CONFIG=Release ./run.sh                         # launch a Release build instead

./build.sh                                      # run the tests, then publish to dist/
./build.sh --skip-tests                         # publish without running the tests
./build.sh --framework-dependent                # 23 MB instead of 102 MB; needs .NET installed
RID=linux-arm64 ./build.sh                      # build for a different platform
```

`run.sh` forwards every argument straight to the app, so any flag the app gains works without
editing the script. It also refuses to start when there is no desktop session, instead of letting
Avalonia fail with a confusing X11 error.

`build.sh` produces a **self-contained** build by default, so `dist/GifOverlay` runs on a machine
with no .NET installed. The target runtime identifier is derived from the OS and architecture rather
than read from `dotnet --info`, because that reports a distro-specific RID (`ubuntu.26.04-x64`) which
would tie the output to a single Ubuntu release.

The app also has a platform diagnostic, which matters because transparency and click-through are the
two things that genuinely differ between operating systems:

```bash
./run.sh --selftest fixtures/anim_40x24_3f.gif
```

It prints the native window handle, the transparency level the compositor actually granted, and
whether the click-through backend resolved.

Equivalent raw commands, if you would rather not use the scripts:

```bash
dotnet run --project src/GifOverlay
dotnet test
dotnet publish src/GifOverlay -c Release -r linux-x64 --self-contained true -o dist
```

## How each requirement is implemented

### Manager window

| Requirement | Implementation |
| --- | --- |
| Load GIF button, GIF-only filter | `OnLoadGifClick` → `StorageProvider.OpenFilePickerAsync` with a `FilePickerFileType` matching `*.gif` (also MIME type and the Apple UTI) |
| Loaded GIFs list box, file names only | `ObservableCollection<GifListEntry>`; `GifListEntry.ToString()` returns `Path.GetFileName`, full path kept alongside |
| Scale track bar 10–300%, default 100, live | `Slider` in [MainWindow.axaml](src/GifOverlay/Views/MainWindow.axaml); `ValueChanged` → `GifManager.SetScalePercent` |
| Scale label | `ScaleLabel`, updated on every change |
| Click-through checkbox, default on | `CheckBox` + `GifManager.ClickThroughEnabled = true` |
| Show Selected / Close Selected / Close All | `ShowGif`, `CloseGif` (every instance of that file), `CloseAll` |
| Info label with shortcuts and hints | `InfoLabel` |
| Minimum window size 500×400 | `MinWidth="500" MinHeight="400"` (asserted by a test) |
| Update all overlays on scale / click-through change | `GifManager` pushes both to every entry in `ActiveOverlays` |
| Ctrl+Q closes all GIFs, from anywhere in the app | `OnKeyDown` on **both** window types; overlays raise `CloseAllRequested`, which the manager turns into `CloseAll()` |
| Error dialogs | [MessageDialog.cs](src/GifOverlay/Views/MessageDialog.cs) — Avalonia has no `MessageBox`, so this is a small modal replacement |

### Overlay windows

| Requirement | Implementation |
| --- | --- |
| Borderless, no decorations | `WindowDecorations = None` |
| Always on top | `Topmost = true` |
| Not in taskbar | `ShowInTaskbar = false`, and `ShowActivated = false` so it never steals focus |
| Transparent background | `Background = Transparent`, `TransparencyLevelHint = Transparent` — **real per-pixel alpha**, see the note below |
| Animated GIF playback | `Avalonia.Labs.Gif`'s `GifImage`; see the note below |
| Window size = GIF size × scale | `width = originalWidth * (scale / 100)`, the same formula as the original |
| Left-drag to reposition, cursor changes | Pointer events update `Position`; cursor switches to `SizeAll` while dragging |
| Click-through toggles live | [ClickThroughController.cs](src/GifOverlay/Platform/ClickThroughController.cs) — see the platform matrix below |
| Scale/click-through changes resize or re-arm a visible overlay | `ScalePercent` / `ClickThroughEnabled` setters act immediately |
| Dispose image resources, deregister on close | `OnClosed` disposes the native style change and the GIF stream; the manager removes the overlay from its active list |
| Per-overlay state | `GifPath`, `ScalePercent` (0.1–3.0), `ClickThroughEnabled`, `Position`, `_isDragging`, `_dragGrabOffset` |

### Windows-only APIs this replaces

| Original (WinForms) | This port |
| --- | --- |
| `System.Windows.Forms.Form` | `Avalonia.Controls.Window` |
| `System.Windows.Forms.OpenFileDialog` | `IStorageProvider.OpenFilePickerAsync` (`OpenFileDialog` was removed in Avalonia 12) |
| `System.Drawing.Image` | `Avalonia.Labs.Gif`'s `GifStreamSource` / `GifImage` (Avalonia's `Bitmap` cannot animate) |
| Layered window + magenta transparency key | `TransparencyLevelHint.Transparent` and real alpha — no colour key needed |
| `user32.dll` window-style P/Invoke | Avalonia `Window` properties, except click-through (see below) |
| `user32.dll` `ReleaseCapture`/`SendMessage` drag hack | Avalonia pointer events + `Position` |
| Hard-coded Windows paths (`C:\...`) | `Path.GetFileName`, `IStorageProvider`, no path literals |

## Platform behaviour and caveats

### Transparency

The original used a **magenta transparency key** because WinForms could not do per-pixel alpha. That
is a workaround, not a requirement: Avalonia composites a genuinely transparent window, so only the
GIF's own pixels are painted and there is no magenta to key out. `TransparencyBackgroundFallback` is
set to transparent, and `--selftest` reports the level actually granted
(`ActualTransparencyLevel`), because a compositor can silently refuse and fall back to opaque.

Verified on this machine: `transparency granted: Transparent`.

### Click-through

Avalonia has **no cross-platform click-through API** — the docs state this explicitly and point at
native interop. Each platform therefore has its own backend in [Platform/](src/GifOverlay/Platform):

| Platform | Mechanism | Status |
| --- | --- | --- |
| Windows | `WS_EX_TRANSPARENT` (+ `WS_EX_LAYERED`) via `SetWindowLongPtr`, restoring the window's pristine extended style when disabled | Implemented; **not runtime-verified here** (no Windows host available) |
| Linux / X11 | XShape `ShapeInput` region set to an empty region | Implemented; the X server reports SHAPE 1.1, so input regions are supported |
| macOS | `NSWindow.ignoresMouseEvents` via one `objc_msgSend` | Implemented; **not runtime-verified here** |
| Linux / native Wayland | No protocol for a client to declare itself input-transparent | **Not possible** — the checkbox has no effect |

When no backend applies, the app does not fail silently: `SupportsClickThrough` is false and the
manager window shows a note explaining the platform limitation.

### Animated GIF playback

Avalonia's built-in `Image` control renders **only the first frame** of a GIF. `Avalonia.Labs.Gif`
is the maintained package that animates them ([issue #2481](https://github.com/AvaloniaUI/Avalonia/issues/2481)).
`GifStreamSource.FromStream` also validates the file while wrapping it, so a broken GIF fails at
window-construction time with a user-facing error instead of half-opening a window.

### Other differences

- **HiDPI**: overlay size is computed in device-independent units, so a "100%" GIF is scaled up on a
  HiDPI display rather than being pixel-exact. Pointer maths converts to physical pixels via
  `RenderScaling` so dragging stays accurate.
- **Wayland window placement**: compositors own window position, so `Position` is ignored there —
  overlays still appear, but cannot be positioned or dragged.
- **Scale anchoring**: rescaling keeps the overlay's centre fixed, so a GIF grows in place instead of
  walking off screen.
- **Click-through and dragging are mutually exclusive**: a click-through overlay ignores the mouse,
  so it cannot be dragged until click-through is switched off. This matches the original.

## Verification

### Tests — 45 passing, no warnings

```bash
dotnet test
```

**26 tests** ([GifManagerTests.cs](tests/GifOverlay.Tests/GifManagerTests.cs)) cover the manager's
state rules headlessly, against a stub overlay: defaults, path storage and de-duplication, scale
propagation and clamping, click-through propagation, closing *every* instance of a GIF while leaving
others alone, close-all, overlays disappearing when closed directly, Ctrl+Q raised from an overlay,
and `StateChanged` firing once per change.

**19 tests** ([OverlayWindowTests.cs](tests/GifOverlay.Tests/OverlayWindowTests.cs)) drive the real
windows on Avalonia's headless platform, which means they run the same code the app runs:

- the bundled fixture is decoded and reports its true 40×24 size;
- **the GIF actually animates** — rendered pixels are captured, real time passes, and the frames
  differ (this needed `UseHeadlessDrawing = false`, and the headless render timer reports a real
  stopwatch reading, so back-to-back ticks advance nothing);
- window flags: `WindowDecorations.None`, `Topmost`, not in the taskbar, transparent background,
  requested transparency, `CanResize` false, `ShowActivated` false;
- sizing maths at 10/50/100/200/300% (10% of a 24px-tall GIF is 2.4 units, not 2 - the formula is
  fractional, so the test allows for that);
- live resize of a shown overlay, and overlay-level clamping;
- left-drag moves the window by exactly the pointer delta, and a click-through overlay ignores the
  mouse entirely;
- Ctrl+Q from an overlay and from the manager closes everything, while a plain `Q` closes nothing;
- a missing file and a non-GIF file each fail with a `GifLoadException` naming the file;
- the manager window has the specified controls, ranges, defaults and 500×400 minimum.

The GIF fixture is generated by [tools/make_fixture_gif.py](tools/make_fixture_gif.py), which
hand-builds a valid animated GIF (including a correct LZW stream) with no dependencies.

### Real-platform check

The app was started on this machine's actual display and ran without error, and `--selftest` on that
same display confirms: `decorations: None`, `topmost: True`, `shown in taskbar: False`,
`transparency granted: Transparent`, `native handle: XID`, and `SHAPE 1.1 supports input regions`.

Reading that output found two real bugs that the headless tests could not: Avalonia 12 reports the
X11 handle descriptor as **`XID`**, not `X11Window`, so the Linux backend never matched; and freeing
the array returned for an empty input region aborted the process.

### Not verified

Being explicit about the gaps:

- **Click-through has not been confirmed end-to-end.** The Windows and macOS backends have never been
  executed. On Linux the shape request is accepted and the server supports input regions, but no
  synthetic-input test confirmed that a click actually reaches the window underneath — under
  XWayland it depends on the compositor honouring the shape, and this session is Wayland-based.
- **No macOS or Windows run.** Those backends are written but untested.
- **Interactive flows** (the file picker, dialogs, dragging a real window by hand) are covered by
  tests and code review, but not by a human clicking through them.

## Layout

```
src/GifOverlay/
  Program.cs, App.axaml(.cs)        entry point and application
  Core/                             state and abstractions (no Avalonia UI types)
    GifManager.cs                   loaded GIFs, active overlays, scale, click-through
    IGifOverlay.cs                  overlay contract, so the manager is testable
    GifOverlayFactory.cs            creates the real overlay windows
    GifLoadException.cs, GifListEntry.cs
  Views/
    MainWindow.axaml(.cs)           manager window
    GifOverlayWindow.cs             the floating GIF window
    MessageDialog.cs                modal replacement for MessageBox
  Platform/                         click-through backends + controller
  Diagnostics/SelfTest.cs           --selftest
tests/GifOverlay.Tests/             manager and headless UI tests
tools/make_fixture_gif.py           generates the test GIF
fixtures/                           generated test GIF
run.sh, build.sh                    convenience scripts
dist/                               publish output (git-ignored)
```

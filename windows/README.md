# cool-retro-term for Windows

An **unofficial Windows port** of [cool-retro-term](https://github.com/Swordfish90/cool-retro-term)
by **Filippo Scognamiglio** and its contributors: a terminal emulator that mimics the look and
feel of the old cathode tube screens.

Upstream cool-retro-term runs on Linux and macOS and is built on Qt and Konsole's terminal widget.
This port brings the same screen to Windows as a native program: the CRT effects are upstream's
own GLSL shaders, the 14 built-in profiles and the bundled fonts are upstream's, and the settings
window has upstream's tabs and sliders. The terminal underneath is new, written for Windows.

All the credit for the look, the effects, the profiles and the idea goes to the upstream project.
Bugs in this port are this port's own; please do not report them upstream.

| Default Amber | IBM VGA 8x16 |
|---|---|
| ![Default Amber](docs/amber.png) | ![IBM VGA 8x16](docs/ibm-vga.png) |
| **Monochrome Green** | **Apple ][** |
| ![Monochrome Green](docs/green.png) | ![Apple ][](docs/apple.png) |

## Requirements

- Windows 10 version 1809 or later, or Windows 11 (the program uses the Windows pseudo console, ConPTY)
- A graphics card with OpenGL 3.3
- The [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), unless you use a
  self-contained build

## Building

With the .NET 10 SDK, in this `windows` folder (the port uses the fonts and the noise texture
in `app/qml` of this repository, so check out the whole repository):

```powershell
dotnet build cool-retro-term.slnx
dotnet run --project tests/EmulatorTests          # the emulator's tests
dotnet run --project src/CoolRetroTerm            # start it
.\build.ps1                                       # tests, publishes and zips into dist\
.\build.ps1 -SelfContained                        # the same, with the .NET runtime included
```

The release workflow, `.github/workflows/release.yml`, builds the self-contained zip
(`cool-retro-term-win-x64-standalone.zip`) on every push to `master` and publishes it as the
Rolling Release. It builds only the Windows port; the Linux and macOS versions are released
by upstream. In a fork, GitHub runs it only after the workflows have been enabled on the
repository's Actions tab.

## Using it

It starts PowerShell 7 if it is installed, otherwise Windows PowerShell, otherwise `cmd`.
Another program can be set in Settings → Advanced, or given with `-e`.

Right-click the screen for the menu: copy and paste, settings, new windows and tabs, fullscreen,
zoom, the profiles and About. Profiles can be saved, loaded, imported and exported in Settings →
General, in the same JSON format as upstream, so profiles exported from upstream cool-retro-term
can be imported here and the other way round.

| Keys | Action |
|---|---|
| Ctrl+Shift+C, Ctrl+Insert | Copy |
| Ctrl+Shift+V, Shift+Insert, middle click | Paste |
| Ctrl+Shift+N | New window |
| Ctrl+Shift+T / Ctrl+Shift+W | New tab / close tab |
| Alt+1 … Alt+9 | Go to a tab (when there is more than one) |
| Ctrl+Shift+Q | Close the window |
| F11, Alt+Enter | Fullscreen |
| Ctrl++ / Ctrl+-, Ctrl+wheel | Zoom in / out |
| Ctrl+Shift+, | Settings |
| Shift+PgUp / Shift+PgDn, wheel | Scroll back |
| Double / triple click | Select a word / a line; Shift+click extends the selection |

Programs that use the mouse (vim, mc, htop…) get it; hold Shift to select text instead.

Command line, as upstream:

```
cool-retro-term [--default-settings] [--workdir <dir>] [-p|--profile <prof>] [--fullscreen] [--verbose] [-e <cmd>]
  --default-settings  Run cool-retro-term with the default settings
  --workdir <dir>     Change working directory to 'dir'
  -e <cmd>            Command to execute. This option will catch all following arguments, so use it as the last option.
  --fullscreen        Run cool-retro-term in fullscreen.
  -p|--profile <prof> Run cool-retro-term with the given profile.
  --verbose           Print additional information such as profiles and settings.
```

The settings are kept in `%APPDATA%\cool-retro-term\settings.json`. Problems are written to
`%TEMP%\cool-retro-term.log`; with `--verbose` more goes there, and what the pseudo console sends
goes to `%TEMP%\cool-retro-term-pty.log`.

## How the port is made

| Upstream (Qt, Linux/macOS) | This port (C#/.NET, Windows) |
|---|---|
| QML scene with ShaderEffects | OpenGL 3.3 on a render thread per terminal (WGL) |
| `app/shaders/*.frag`, `*.vert` | The same shaders, ported to GLSL 3.30 (`src/CoolRetroTerm/Assets/shaders`) |
| BurnInEffect, FastBlur bloom, TerminalFrame | The same passes: burn-in ping-pong, Gaussian bloom, static and dynamic passes, the frame |
| Konsole's `Vt102Emulation` (qmltermwidget) | A new xterm-compatible emulator (`Emulation/`) |
| `kpty` | The Windows pseudo console, ConPTY (`Pty/`) |
| Konsole's text painting, fontmanager.cpp | GDI glyphs at the same sizes and widths; box drawing drawn like Konsole |
| ApplicationSettings.qml, the Settings*Tab.qml | `Settings/` and a WinForms settings window with the same tabs |

The effects keep upstream's timing: they move every `effectsFrameSkip` frames of 60, and nothing
is drawn while the screen is still and no effect moves.

Differences you may notice:

- ConPTY sits between the program and the terminal and draws the console again, so a few things
  look the way Windows Terminal shows them (for example the window title of a new shell).
- Windows keys: Alt+Space opens the window menu, Alt+F4 closes the window, F11 is fullscreen.
- The menu bar option of upstream is not there; everything is in the right-click menu.
- Like upstream, the low-resolution bitmap fonts have no bold or italic.

## License

GPL-3.0-or-later, as upstream: see [gpl-3.0.txt](../gpl-3.0.txt). The shaders, profiles, images and the
program's look come from cool-retro-term, Copyright (c) 2013-2025 Filippo Scognamiglio. The
bundled fonts in `app/qml/fonts` keep their own licenses, which are next to them.

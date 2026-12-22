# EQ Tray

[![Build](https://github.com/Javi8px/eq-tray/actions/workflows/build.yml/badge.svg)](https://github.com/Javi8px/eq-tray/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Windows 10 and 11, 64-bit](https://img.shields.io/badge/Windows-10%20%7C%2011%2C%2064--bit-0078D6)

**A system-tray equalizer for Windows.** Click the tray speaker to open a compact panel above the
taskbar. Five sliders and seven presets change the sound of all your apps.

<p align="center">
  <img src="docs/img/eq-tray-demo-dark.gif" alt="EQ Tray panel in dark mode: it slides up, then switches to the presets" width="320">
  <img src="docs/img/eq-tray-demo-light.gif" alt="EQ Tray panel in light mode: it slides up, then switches to the presets" width="320">
</p>

## Download

[Download EQ Tray 1.2.4 for Windows](https://github.com/Javi8px/eq-tray/releases/latest/download/EQTray-Setup-1.2.4.exe) (about 2.5 MB).
See all [releases](https://github.com/Javi8px/eq-tray/releases) for older versions.

## Requirements

- Windows 11, 64-bit.
- .NET Desktop Runtime 10. Setup installs it when it is missing.
- VB-Cable, the free virtual audio cable from VB-Audio. Setup installs it when it is missing.
- Speakers and CABLE Output set to 48 kHz, 24-bit. Change this in Windows Sound settings if they
  differ. See [How the audio path works](#how-the-audio-path-works).

## Install

1. Run `EQTray-Setup-1.2.4.exe`.
2. Setup installs .NET Desktop Runtime 10 and VB-Cable when they are missing. A restart can be
   needed after the driver installs.
3. Start EQ Tray. It sets CABLE Input as the default playback device and plays sound on your
   speaker through its own DSP.
4. Start playback in your apps. Apps that were already playing can keep the old device until you
   restart them.

The installer is not code-signed yet. Windows may show **Windows protected your PC**. Click
**More info**, then **Run anyway**.

## What it does

The flyout has five sliders:

| Slider | DSP |
| --- | --- |
| Clarity | presence peak + high shelf |
| Ambience | small stereo reverb |
| Surround Sound | mid/side stereo widening |
| Dynamic Boost | compressor with makeup gain |
| Bass Boost | low shelf |

Scroll one step down over the panel, or click the scroll mark at the right, to open seven preset
tiles: General, Music, Movies, Gaming, Speech, Bass Boost and Flat. A tile sets only a hidden
ten-band tone curve from 63 Hz to 16 kHz that the panel does not show. The five sliders stay where
you set them, so a preset and the sliders add to each other. The active tile has the accent colour.
Moving a slider does not change the active tile. Click another preset to change the curve. Hover
over a tile to see a short description of its sound in the same white bubble as the slider tips.
Scroll back up to return to the sliders.

| Preset | What it does |
| --- | --- |
| General | A balanced everyday curve with a little of everything. |
| Music | A gentle smile curve with a warm low end. |
| Movies | Deep bass, wide image, dialogue kept clear. |
| Gaming | Footsteps and cues pushed forward for spatial awareness. |
| Speech | Cuts rumble, lifts consonants for podcasts and calls. |
| Bass Boost | Strong sub-bass curve. |
| Flat | No colouring at all – the reference curve. |

<img src="docs/img/eq-tray-presets-dark.png" alt="EQ Tray preset tiles in dark mode" width="280">
<img src="docs/img/eq-tray-menu.png" alt="EQ Tray settings menu" width="280">

## Compare with other EQ tools

| | EQ Tray | Equalizer APO | FxSound |
| --- | --- | --- | --- |
| Licence | MIT, open source | Open source | Free, closed source |
| Setup | Setup installs VB-Cable and .NET when missing | APO setup, then pick devices in Configurator | Normal setup |
| Where you control it | Small panel above the taskbar, from the tray | Config files and its Editor (Peace is a separate GUI) | Desktop window |
| Controls | 5 easy sliders and 7 presets, plus a hidden 10-band curve | Many filters and EQ bands | Effects and presets |
| Price | Free, donation optional | Free | Free |

Check each project's own page for its current features and licence.

## Known limits

- **Windows only.** The app uses WPF and Windows audio calls.
- **Delay.** The sound path adds about 100 to 200 ms. EQ Tray uses winmm, so it cannot go much
  lower.
- **All apps, one sound.** EQ Tray changes the whole output. It has no effect per app.
- **Unsigned installer.** Windows SmartScreen may warn you. Use **More info**, then **Run anyway**.
- **VB-Cable is required.** Setup installs it for you. VB-Cable is donationware from VB-Audio.
- **Restart can be needed** after VB-Cable installs, before the device shows up.
- **Start apps after EQ Tray switches the device.** Some apps keep the device they started with.

## How the audio path works

By design, sandboxed Windows desktop apps (such as Microsoft Store apps) are not allowed to inject
custom Audio Processing Objects (APOs) or hook directly into your hardware audio drivers.

1. Apps play to **CABLE Input** (EQ Tray makes it the default playback device).
2. EQ Tray records **CABLE Output** through winmm (WaveIn). It does **not** use WASAPI.
3. The DSP chain processes the samples.
4. The result plays to your real speakers through winmm (WaveOut).
5. When you quit EQ Tray, turn it off, or uninstall it, the chosen speaker is restored.

While EQ Tray is on, it sets the chosen speaker to 100% and keeps the Windows volume of the
EQ Tray cable at your normal listening level. VB-Cable does not apply the volume or mute of its
own endpoint to the captured stream, so EQ Tray reads the cable level every 150 ms and applies
it to the DSP. The volume keys, the taskbar slider and mute then work as usual. When EQ Tray
goes off, the cable level is copied to the speaker, so the Windows volume percentage is the same
before and after.

The filters and the compressor make the DSP louder than the dry signal (Bass Boost at 8 was
about +7 dB on music). A level match keeps the average level of the DSP output the same as the
input, so the same Windows volume sounds about as loud with the DSP on or off. A tick in the
settings menu, **Level match**, turns it on or off. It is off in a new installation. It only
adjusts the level, not the tone.

Audio runs at 48 kHz, 24-bit stereo. The capture buffer is 4 x 5 ms and the output buffer is
4 x 7.5 ms, so the delay is roughly 100-200 ms. Because winmm is used, it cannot go much lower.
Four blocks leave one block of spare time in the queue, which stops clicks and dropouts.
EQ Tray runs at High process priority so the buffers keep running when the CPU is busy.

If your speakers or CABLE Output are set to a different format, set both to 48 kHz, 24-bit in
Windows Sound settings.

EQ Tray gives its VB-Cable input the Windows name **EQ Tray (VB-Audio Virtual Cable)**. If your
other audio app already named one VB-Cable input, EQ Tray leaves that endpoint alone and uses the
free VB-Cable input. The name is set when EQ Tray starts and by the installer.

The VB-Cable driver also adds a spare playback endpoint called **CABLE In 16ch**. EQ Tray disables
that endpoint with the same Windows call that the Sound panel uses for **Disable**, so only
*EQ Tray (VB-Audio Virtual Cable)* stays in the speaker list. The uninstaller enables the spare
endpoint again when it runs `--restore`.

## Speaker

The Settings gear menu lists your normal speakers under **Output speaker** and ticks the one in
use. Click another speaker to switch without closing EQ Tray. EQ Tray remembers the choice. If
the chosen speaker disappears, it falls back to the current Windows default speaker.

## Settings gear

The gear at the bottom-right of the flyout opens a small menu:

- **Output speaker** - choose the speakers EQ Tray plays to.
- **Start with Windows** - tick or untick the `HKCU\...\Run` entry.
- **Level match** - keep the average loudness the same when the DSP is on.
- **Turn off EQ Tray** - stops processing and restores the normal speakers. The tray app keeps
  running; the item changes to **Turn on EQ Tray**. The status shows **DSP bypassed** in red.
- **Quit EQ Tray** - force-closes the app after restoring the normal speakers.
- **About EQ Tray** - short description, version and credits.
- **Check for updates** - asks GitHub for the latest release. When a newer version is there, EQ Tray downloads the setup program from GitHub, installs it and starts again.

The switch at the top-right does the same as **Turn off EQ Tray**: it bypasses the DSP, restores
the normal Windows speaker, and shows **DSP bypassed** with a red dot. When the DSP is active the
dot is green.

The tray icon carries a small light: green while the DSP runs, red when EQ Tray is off. The
light follows the Windows theme like the bars. Right-clicking the tray icon gives Open / Turn off /
Quit.

## Theme

The panel follows the live Windows theme. It reads:

- `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`
  (`AppsUseLightTheme`, `ColorPrevalence`, `EnableTransparency`)
- `HKCU\Software\Microsoft\Windows\DWM` (`AccentColor`, `ColorizationColor`)
- `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent`
  (`AccentColorMenu`, `StartColorMenu`)
- `HKCU\Control Panel\Colors` (`Window`, `WindowText`, `Highlight`)

Changes are picked up from `WM_SETTINGCHANGE`, `WM_THEMECHANGED` and
`WM_DWMCOLORIZATIONCOLORCHANGED`, plus a 3-second poll for theme tools that do not broadcast.
The panel background is sampled from the live taskbar, so it matches black, light, accent-coloured
or patched shell colours. The registry colours are used for the accent and as a fallback when the
taskbar cannot be sampled.

The tray icon uses the Dynamic Boost three-bar symbol, white in dark mode and near-black in light
mode. The Setup icon uses the same three-bar tray symbol. The app and shortcut icons use white
bars on the dark tile.

## Manual

- [User manual, light pages](docs/EQ%20Tray%20Manual%20Light-readable.pdf)
- [User manual, dark pages](docs/EQ%20Tray%20Manual%20Dark-readable.pdf)
- [User manual, web page](docs/manual/manual.html)

The installer is available in English and Dutch. More languages are welcome.

## Build the installer

You do not need to open Inno Setup. Run:

```powershell
.\build.ps1
```

The script runs `dotnet publish` and then Inno Setup's command-line compiler. The installer is
written to `dist\EQTray-Setup-1.2.4.exe`.

The build is framework-dependent, so the installer is small (about 2.5 MB). It needs .NET Desktop
Runtime 10 on the PC. Setup checks for the runtime and offers a download task when it is missing;
the runtime installer is fetched from dotnet.microsoft.com and runs silently.

Requirements: .NET 10 SDK, Inno Setup 6. Inno Setup is installed on this machine at
`C:\Program Files (x86)\Inno Setup 6\ISCC.exe`.

To build the app only, without the installer:

```powershell
dotnet build src/EQTray/EQTray.csproj -c Release
```

The README screenshots and GIFs are in `docs/img`. Run `python tools/make-readme-gifs.py` to
rebuild the two GIFs from the PNG screenshots. It needs Python with Pillow and NumPy.

The installer is a normal Inno Setup wizard. It offers the .NET Desktop Runtime download on the
extra-tasks page when the runtime is missing. The same page has "Start EQ Tray with Windows",
ticked by default, which writes the Run entry for the current user.

There is no tickbox for VB-Cable. Setup always installs the driver silently when it is missing,
also during a normal wizard run. Below the tasks on the extra-tasks page, and on the Ready page,
Setup shows this notice: "EQ Tray sends sound through VB-Cable (vb-cable.com), by VB-Audio. Setup
installs VB-Cable silently when it is missing. VB-CABLE is a donationware, all participations are
welcome." Below it is a clickable vb-cable.com link. Setup downloads the official VB-Cable package from vb-audio.com and runs the vendor
installer as `VBCABLE_Setup_x64.exe -i -h` in a hidden window, with no questions and no success
dialog. Setup skips the driver only when Windows lists a live VB-Cable audio endpoint (playback
or recording), so the driver is not installed twice. The vendor files that stay in
`Program Files\VB\CABLE` do not count: an EQ Tray uninstall can remove the audio device and leave
the files behind, and setup must repair that instead of skipping the driver. The package is not
bundled or modified, in line with VB-Audio's licence
(<https://vb-audio.com/Services/licensing.htm>): origin vb-cable.com, donationware, all
participations are welcome. A restart can be needed after the driver installs.

A silent setup (`EQTray-Setup-1.2.4.exe /VERYSILENT`) has no pages: it installs the .NET runtime
when it is missing and always installs the missing VB-Cable driver, both without dialogs. Errors
go to the setup log (`/LOG=file`) instead of a message box. Both downloads and both driver
installs run from `PrepareToInstall`, so they work in the wizard and in a silent setup.

## Log file

EQ Tray writes a log to `%LOCALAPPDATA%\EQTray\logs\EQTray.log`. It records starts and stops,
every routing state change, the speaker and cable in use, and any error with its stack trace. The
file is capped at 1 MB: when it is full, it becomes `EQTray.log.old` and a new file starts. Ask a
user for this file when they report a bug.

## Usage notes

- Start playback in apps after EQ Tray switches the default device. Some apps keep the device
  they started with.
- The switch at the top-right turns EQ Tray on and off. Off means the DSP is bypassed and the
  normal Windows speaker is active.
- Double-click a slider to reset it to 0. Scroll over a slider to change it by 1.
- The panel has two pages: the sliders and the presets. Scroll down for the presets and up for the
  sliders.
- Settings are saved in `%APPDATA%\EQTray\settings.json`.
- The `--restore` command restores the saved default playback device and exits. The uninstaller
  uses it before deleting files.
- Single instance: starting EQ Tray again opens the existing flyout.

## Report a problem

Open an [issue](https://github.com/Javi8px/eq-tray/issues) and attach `EQTray.log`. Check the file
first: it lists your device names.

## Support

EQ Tray is free. If you like it, you can [donate](https://ko-fi.com/javi8). VB-Cable is donationware
from VB-Audio: support its author at [vb-cable.com](https://vb-cable.com).

## Licence

[MIT](LICENSE)

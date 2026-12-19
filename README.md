<p align="center">
  <img src="docs/icon.png" alt="EQ Tray icon" width="120">
</p>

<h1 align="center">EQ Tray</h1>

<p align="center">
  <b>Sound processing in the Windows taskbar.</b><br>
  Five sliders change the sound of everything that plays on your PC.
</p>

<p align="center">
  <b>Free and donationware.</b> If you like EQ Tray, you can support it on
  <a href="https://ko-fi.com/javi8">Ko-fi</a>.
</p>

<p align="center">
  <a href="https://github.com/Javi8px/eq-tray/releases/latest">Download the installer</a>
  &nbsp;&middot;&nbsp;
  <a href="https://github.com/Javi8px/eq-tray/releases/latest">User manual (PDF, light or dark)</a>
</p>

## Screenshots

| Light mode | Dark mode |
| --- | --- |
| <img src="docs/screenshots/panel-light.png" alt="EQ Tray panel in light mode" width="320"> | <img src="docs/screenshots/panel-dark.png" alt="EQ Tray panel in dark mode" width="320"> |

| Presets, light mode | Presets, dark mode |
| --- | --- |
| <img src="docs/screenshots/presets-light.png" alt="EQ Tray preset tiles in light mode" width="320"> | <img src="docs/screenshots/presets-dark.png" alt="EQ Tray preset tiles in dark mode" width="320"> |

| Colours, light mode | Colours, dark mode |
| --- | --- |
| <img src="docs/screenshots/colours-light.png" alt="Windows Settings Colours page with the EQ Tray panel in light mode" width="320"> | <img src="docs/screenshots/colours-dark.png" alt="Windows Settings Colours page with the EQ Tray panel in dark mode" width="320"> |

<img src="docs/screenshots/settings-menu.png" alt="EQ Tray settings menu" width="320">

## What it does

Click the EQ Tray speaker in the taskbar. A small panel opens above the taskbar, in the style
of the Windows volume panel. It has five sliders:

| Slider | What it does |
| --- | --- |
| Clarity | presence peak and high shelf |
| Ambience | small stereo reverb |
| Surround Sound | mid/side stereo widening |
| Dynamic Boost | compressor with makeup gain |
| Bass Boost | low shelf |

Strong values make the sound louder, so the settings menu has a **Level match** tick. It keeps
the average level the same as the input: the same Windows volume sounds about as loud with the
effect on or off. It changes the level only, not the tone, and it is off in a new installation.

Scroll down over the panel, or click the scroll mark at the right of the sliders, to open
eight preset tiles: General, Music, Movies, Gaming, Speech, Bass Boost, Flat and Custom. A tile
sets only a hidden ten-band tone curve from 63 Hz to 16 kHz that the panel does not show. The
five sliders stay where you set them, so the curve and the sliders add to each other. The active
tile has the accent colour. Moving a slider does not change the active tile. Click another
preset to change the curve. Hover over a tile to see its description right under the mouse
pointer, in the same white bubble as the slider tips. Scroll up to go back to the sliders. The
panel and the tiles have the size of the Windows quick settings panel.

The panel follows the Windows theme: the taskbar colours, the accent colour and the light or
dark mode setting. The tray icon shows a green light while the sound processing runs, and a red
light when it is off.

## Download

- [EQTray-Setup-1.2.1.exe](https://github.com/Javi8px/eq-tray/releases/latest) - the setup program.
- [EQ Tray Manual Light-readable.pdf](https://github.com/Javi8px/eq-tray/releases/latest) - the user manual with white pages.
- [EQ Tray Manual Dark-readable.pdf](https://github.com/Javi8px/eq-tray/releases/latest) - the same manual with black pages.

The setup offers one task: start EQ Tray with Windows. Setup installs VB-Cable silently when it
is missing. The task page and the Ready page show this notice with a clickable vb-cable.com
link: "EQ Tray sends sound through VB-Cable (vb-cable.com), by VB-Audio. Setup installs VB-Cable
silently when it is missing. VB-CABLE is a donationware, all participations are welcome." When
EQ Tray is already installed, the setup first asks if you want to uninstall it.

> **Note:** The installer is not code-signed yet. Windows may show “Windows protected your PC”.
> Click **More info**, then **Run anyway**. Windows does not know the publisher yet.

## Requirements

- Windows 11, 64-bit.
- .NET Desktop Runtime 10. The setup installs it when it is missing.
- VB-Cable virtual audio cable. The setup downloads the free driver from vb-audio.com and
  installs it silently when it is missing. VB-Cable is donationware from VB-Audio; all
  participations are welcome. See https://vb-cable.com.

EQ Tray sends all sound through VB-Cable. It records the cable, processes the sound and plays it
to your speakers. When you turn EQ Tray off or quit it, your normal speaker comes back.

## Support

- Report a problem: [open an issue](https://github.com/Javi8px/eq-tray/issues).
- Attach `EQTray.log` from `%LOCALAPPDATA%\EQTray\logs\EQTray.log`. Check the file first; it
  lists your device names.
- Read the [user manual](https://github.com/Javi8px/eq-tray/releases/latest) for setup and
  troubleshooting.

## Free and donationware

EQ Tray is free to use. Donations are optional. If you want to support development, use
[Ko-fi](https://ko-fi.com/javi8).

## Notes

- The sound runs at 48 kHz, 24-bit stereo. EQ Tray uses winmm, so latency is about 100-200 ms.
- Your settings are in `%APPDATA%\EQTray\settings.json`.
- The log file is `%LOCALAPPDATA%\EQTray\logs\EQTray.log`.
- VB-Cable is donationware from VB-Audio: <https://vb-audio.com/Cable/>.

## License

EQ Tray is released under the [MIT License](LICENSE).

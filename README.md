# AgOpenGPS

**English** · [Magyar](README.hu.md) · [Русский](README.ru.md)

[![GitHub Release](https://img.shields.io/github/v/release/trueAnonymous808/AgOpenGPS)](https://github.com/trueAnonymous808/AgOpenGPS/releases/latest)
[![Languages](https://img.shields.io/badge/languages-27%20complete-brightgreen)](#languages)
[![License](https://img.shields.io/badge/license-Apache%202.0-blue)](LICENSE)

GPS guidance for tractors, combines and sprayers on a Windows computer in the cab. It steers along your lines, turns at
the headland, switches the sections and records what has been worked.

**[⬇️ Download the latest release](https://github.com/trueAnonymous808/AgOpenGPS/releases/latest)**

This is an edition of its own, built on the [original AgOpenGPS](https://github.com/AgOpenGPS-Official/AgOpenGPS), whose
changes it takes over regularly.

> **Before you use it:** changes to the steering are checked with automated tests and simulated tractors before a
> release, not on every kind of tractor. Try a new version first on an empty field, slowly, and check that AutoSteer
> goes off with the steer switch and with the button on the screen. Always be ready to take over. The release notes say
> what has not been tried yet.

## What it does

- **Guidance** along AB lines, curves, contours and pivot circles, with U-turns at the headland, tram lines and
  recorded paths.
- **Section control** for up to 16 sections of different widths, or up to 64 of the same width, so nothing is worked or
  sprayed twice.
- **Fields** with boundaries, headlands, flags and a background map, ISOXML import, and sharing through AgShare.
- **Easy Drive** for a quick start without a field: give the working width, make a line and go.
- **Simulator** to try everything at a desk, without a receiver or modules.

## What this edition adds

**Steering**

- More steering methods beside Pure Pursuit and Stanley: MPC, LQR, and a hybrid of the two.
- Automatic tuning: while you work it measures the steering (the sensor's zero and scale, how quickly the motor
  answers, the play in the joints) and sets the values by it.
- It makes up for soft ground, side slopes, and receivers whose data comes late.
- AutoSteer goes off with a message when the wheel angle sensor cannot be right.

**Position**

- The RTK bridge carries the position on for a while when RTK is lost.
- TDCP (carrier phase) measures the movement between two positions more accurately. It needs a module firmware that
  sends the raw measurements, see [below](#modules-and-firmware).

**In the field**

- A field planner that compares the directions to drive in and lays out the line, the headland and the order of the
  passes.
- A report of how accurate the passes were, and a tractor check that tells when a part of the steering looks worn or
  wrong.
- The own screen of an ISOBUS implement, as on a factory terminal. It needs our
  [AOG-TaskController](https://github.com/trueAnonymous808/AOG-TaskController/releases), and has not been tried with a
  real implement yet.
- Navigation to the field. Once the road map is downloaded it needs no internet. Steering along the route is an
  experiment.

**Everywhere**

- AgIO updates the module firmware over the network and sets up the receiver (UM982 or F9P).
- All 27 languages of the language menu are complete.

What changed in each version is in the [release notes](https://github.com/trueAnonymous808/AgOpenGPS/releases).

## Install

1. Download the zip file of the [latest release](https://github.com/trueAnonymous808/AgOpenGPS/releases/latest).
2. Unzip it into a folder of your own, for example on the desktop. Do not use the root of `C:\`.
3. Start `AgOpenGPS.exe`.

It runs on Windows with .NET Framework 4.8. Windows 11 and up-to-date Windows 10 have it already.

There are two programs. **AgIO** talks to the receiver, the modules and the correction service, and **AgOpenGPS** is
the guidance itself. Each can start the other. For the simulator AgOpenGPS alone is enough.

**Updating:** replace the files of AgOpenGPS and AgIO together. Your fields and vehicles are not in the program's
folder but in `Documents\AgOpenGPS`, unless you chose another place.

## Modules and firmware

AgOpenGPS works with the usual boards: All-In-One v4 and v2.5, CANBUS, and the Keya motor. Their firmwares are in
[AOGConfigOMatic](https://github.com/trueAnonymous808/AOGConfigOMatic), and AgIO downloads and writes them: **AgIO >
Settings > Module configurator**.

| Firmware | For |
|---|---|
| `... (OTA & RawGNSS)` | The one to choose: works with one antenna or two, finds the receiver by itself, and sends the raw measurements for TDCP |
| `... (OTA)` | The original firmware with only the update over the network added. **`Keya (OTA)` needs two antennas** |
| The others | The original firmwares, unchanged |

The first time the firmware goes on over USB, later over the network.

## Related projects

| Project | What it is |
|---|---|
| [AgOpenWeb](https://github.com/trueAnonymous808/AgOpenWeb) | Guidance with its screen in the browser, also from a tablet or phone |
| [AgOpenOS](https://github.com/trueAnonymous808/AgOpenOS) | Turns a tablet or mini PC into a terminal that starts straight into AgOpenWeb |
| [AgOpenAI](https://github.com/trueAnonymous808/AgOpenAI) | Agronika, the helper you can ask while working with AgOpenOS |
| [AgOpenHardware](https://github.com/trueAnonymous808/AgOpenHardware) | Boards, adapters and 3D printed parts |
| [AOGConfigOMatic](https://github.com/trueAnonymous808/AOGConfigOMatic) | The module firmwares and the tool that writes them |
| [AOG-TaskController](https://github.com/trueAnonymous808/AOG-TaskController) | Connects ISOBUS implements |

Of the original project: [documentation](https://docs.agopengps.com/), [forum](https://discourse.agopengps.com/),
[boards and firmware](https://github.com/AgOpenGPS-Official/Boards),
[rate control](https://github.com/AgOpenGPS-Official/Rate_Control).

## Languages

The main program and the helper programs (AgIO, GPS_Out, ModSim, AgDiag, Updater) follow the language chosen in
AgOpenGPS, and an open window switches without a restart.

![Translation status](docs/images/translation-status.svg)

Български, Čeština, Dansk, Deutsch, Eesti, English, Español, Français, Hrvatski, Italiano, Latviski, Lietuvių,
Magyar, Nederlands, Norsk, Polski, Português, Română, Русский, Suomi, Slovenčina, Srpski, Svenska, Türkçe,
Українська, 中文 (简体), 日本語, 한국어

Many of the texts are machine translations, so corrections from native speakers are welcome. They are in
`SourceCode/AgOpenGPS.Core/Translations/gStr.<language>.resx`. After a change, refresh the picture with
`powershell -ExecutionPolicy Bypass -File docs\translation-status.ps1`.

## Build it yourself

You need Windows and the .NET SDK 9.0.300 or a later 9.0 one (see `global.json`), or Visual Studio with it.

```sh
git clone https://github.com/trueAnonymous808/AgOpenGPS
cd AgOpenGPS
dotnet publish SourceCode/AgOpenGPS.sln
```

This puts all the programs into one `AgOpenGPS` folder. In Visual Studio, open `SourceCode/AgOpenGPS.sln`.

How the program is built up: [architecture](docs/architecture.md), [classes](docs/classes.md),
[settings](docs/settings.md), [messages to the modules (PGN)](docs/pgn-protocol.md).

Changes are welcome as pull requests to the `develop` branch, the only one here. The releases are made from it.

## License

[Apache License 2.0](LICENSE). You may use, change and pass on this software, also commercially. If you pass it on,
include the license, keep the copyright and attribution notices, and mark the files you changed. It comes "as is",
without any warranty.

# Cairo Desktop Environment
[![Current release](https://img.shields.io/github/v/release/cairoshell/cairoshell?include_prereleases)](https://github.com/cairoshell/cairoshell/releases) ![Build status](https://github.com/cairoshell/cairoshell/workflows/Build/badge.svg)

![Cairo Desktop Environment](http://cairoshell.github.io/img/ss_dynDesk.jpg)

## A customizable, intuitive desktop environment for Windows.
Cairo is a desktop environment for Windows. Our goal is to develop a desktop experience that increases productivity and advances current technology standards. With a focus on stability, performance, and productivity, Cairo aims to deliver an interface that exceeds expectations and delivers superior ease of use.

## Download
The latest version of Cairo can be downloaded **[on the Releases page](https://github.com/cairoshell/cairoshell/releases/latest)**.

## Requirements
Builds target .NET 10 exclusively on supported Windows AMD64 (x64) releases.
See the
[build profile table](docs/BUILDING.md#publish-profiles) for architectures and runtime requirements.

## Development and maintenance

This fork uses a separate `CairoShell.Dev` profile. To bring your old Cairo
settings, Programs menu categories, shortcuts and Quick Launch into a preview
build, explicitly run `CairoDesktop.exe --import-upstream-profile`.
Already launched the preview? Follow the [safe import and verification procedure](docs/development-profile.md#import-old-cairo-settings),
which preserves existing files before making room for the import.
If the menu is your priority, use the [menu-only walkthrough](docs/development-profile.md#restore-only-the-programs-menu-after-first-launch).

- [BUILDING](docs/BUILDING.md) covers pinned tools, locked restore and Windows x64 builds.
- [TESTING](docs/TESTING.md) explains test coverage, performance and disposable desktop checks.
- [RECOVERY](docs/RECOVERY.md) covers recovery mode and restoring Explorer.
- [RELEASING](docs/RELEASING.md) covers unsigned development packages and public release prerequisites.
- [ARCHITECTURE](docs/ARCHITECTURE.md) maps component responsibilities and upstream maintenance.
- [Candidate checklist](docs/CANDIDATE-CHECKLIST.md) records verification gates, evidence and remaining release prerequisites.

## More information
- For an overview of Cairo features, [visit our website](https://cairodesktop.com/).
- Further information for advanced users and developers is available [on our wiki](https://github.com/cairoshell/cairoshell/wiki).

### Powered by
[![JetBrains logo.](https://resources.jetbrains.com/storage/products/company/brand/logos/jetbrains.svg)](https://jb.gg/OpenSource)

# Plan-B Windows

Plan-B Windows adds a menu bar, taskbar and Stacks folder browsing alongside
Explorer. Group apps in Programs, pin them to Quick Launch, or open a stack
to see your newest files first. Explorer owns the desktop.

## Try it on Windows 11

[Download the latest x64 installer](https://github.com/LuganoPlanB/windows/releases/latest).
Choose the EXE and check it against the attached SHA256SUMS. The installer
is unsigned, so Windows may show an unknown publisher warning. Install it
under your own account. Remove any older NSIS preview first.

To build from source, use an x64 PC, PowerShell 7 and the .NET 10 SDK specified in [global.json](global.json).
From the repository root, build a self-contained copy with
`./build.ps1 -Target Publish -Profile x64`. See [Build and run](docs/BUILDING.md)
for the launch command and output folder. This preview is unsigned.

**Upgrading from v0.1.0?** [Back up and explicitly import your selected profile files](docs/development-profile.md)
before first launch. The profile roots remain the same; the saved filenames and
menu hotkey keys change. You can [select just Programs or Stacks](docs/development-profile.md#import-selected-files-once)
without importing other preferences. Existing canonical files are protected from overwrite.

For source changes, [build and restart the app](docs/desktop-development.md)
from PowerShell 7 while Explorer keeps running.

[Customize your desktop](docs/customization.md) with tested configuration examples,
safe application names and reversible editing instructions.

[Documentation](docs/README.md) · [Restore Explorer](docs/RECOVERY.md)

## License

Copyright (C) 2026-2027 by Denis Roio, Plan-B foundation

All original contributions to this fork, past and future, are licensed under
the [GNU General Public License, version 3 or later](LICENSES/GPL-3.0.txt)
(GPLv3+). The inherited CairoShell code by the Cairo Development Team and
community contributors retains its [Apache 2.0 license](LICENSES/Apache-2.0.txt).
See [LICENSE](LICENSE) for the full notice and warranty disclaimer.

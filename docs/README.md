<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Plan B Windows documentation

## Set up your desktop

- [Customize your desktop](customization.md) starts with tested portable examples and explains editing, aliases and clearing overrides.
- [Build and run on Windows 11](BUILDING.md) explains how to try the desktop without installing it.
- [Profile locations and backups](development-profile.md) explains where Plan B Windows stores its data.
- [Recover the desktop](RECOVERY.md) walks you through starting Explorer and finding the log if the shell stops responding.

## Work on the project

- [Edit and reload the desktop](desktop-development.md) maps the menu bar and taskbar code and explains how to preview changes.
- [Architecture](ARCHITECTURE.md) traces a settings change and a folder refresh through the code.
- [Tests and coverage](TESTING.md) covers regression tests, benchmarks and the limits of hosted desktop tests.
- [Continuous integration](CI.md) explains what runs on a pull request and how version checks work.
- [Packaging and rollback](RELEASING.md) explains how to check the files in an installer and return to a previous build.

## License

Copyright (C) 2026-2027 Denis Roio, Plan B foundation

Original work added to this fork, including this documentation, is licensed
under [GNU GPLv3 or later](../LICENSES/GPL-3.0-or-later.txt). See the [license notice](../LICENSE)
for inherited work and third-party components.

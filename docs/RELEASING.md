<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Build and test Plan B Windows Setup

Use a clean checkout on Windows x64, the .NET SDK pinned in `global.json`,
PowerShell 7 and Inno Setup 6.4.3.

```powershell
./scripts/Build-Release.ps1 -Version 0.1.0 -Compiler 'C:/Program Files (x86)/Inno Setup 6/ISCC.exe'
./scripts/Test-ReleaseSetup.ps1 -Version 0.1.0 -Directory artifacts/release
```

Setup installs for the current user under `%LOCALAPPDATA%\Programs\plan-b-windows`.
Installed Apps and the Start menu show **Plan B Windows**. It uses a fresh
identity and profile. Uninstall through Installed Apps. The app keeps its
[profile files](development-profile.md) outside the installation directory.

The build emits the unsigned `plan-b-windows-<version>-x64.exe`, a manifest of
that build's files, a CycloneDX SBOM and `SHA256SUMS`. Before running the
installer, compare its SHA-256 with the checksum from the same build.
The Windows release workflow verifies the installer on Windows. When a push to
`master` yields a new version under the conventional commit rules, it publishes
the tested installer, manifest, SBOM and checksums to
[GitHub Releases](https://github.com/LuganoPlanB/windows/releases).
Pull requests and manual runs can build release candidates for inspection.
A push without a version bump leaves the current release in place.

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
installer, compare its SHA-256 with the checksum from the same build. The
installer uses solid LZMA2 compression and excludes debug symbols.
The Windows release workflow verifies the installer on Windows. When a push to
`master` yields a new version under the conventional commit rules, it publishes
the tested installer, manifest, SBOM and checksums to
[GitHub Releases](https://github.com/LuganoPlanB/windows/releases).
Pull requests and manual runs can build release candidates for inspection.
A push without a version bump leaves the current release in place.

## Publish WinSparkle updates

The stable feed is `https://plan-b.foundation/windows/updates/appcast.xml`.
Enable GitHub Pages with **GitHub Actions** as the source in
`LuganoPlanB/windows`. The project site inherits the custom domain of
`LuganoPlanB/luganoplanb.github.io` and is served below `/windows/`.

1. Set the Actions variable `WINSPARKLE_PK` to the Base64 EdDSA public key.
   The release build embeds the key in the app, which passes it to WinSparkle
   before initialization.
2. Set `WINSPARKLE_SK` to the exact text of the private key file produced by
   `winsparkle-tool generate-key --file private.key`. Use the
   `windows-update-signing` environment and restrict it to `master`. Keep a secure
   backup of the private key.
3. Set the Pages publishing source to **GitHub Actions** and allow deployments
   from `master` in the `github-pages` environment.

On a new version, the release workflow signs the exact tested Inno installer
and verifies the signature against the embedded public key before publishing
the GitHub Release. The website workflow then deploys `updates/appcast.xml` to
the repository's Pages site and verifies the feed at the public HTTPS URL.
The installer stays on GitHub Releases. Its EdDSA signature is stored in the
appcast for WinSparkle verification.
Under **Settings → General**, turn automatic checks on or off or use **Check
for updates** at any time. WinSparkle shows the available version and release
date and asks before downloading the installer. The feed carries the release
date inline, with a link to the full release notes. Updates use the compressed
x64 installer. Smoke-test on an older configured install and on the current
release. Develop and test with a separate key pair.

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

## Publish WinSparkle updates

The stable feed is `https://plan-b.foundation/windows/updates/appcast.xml`.
Enable GitHub Pages with **GitHub Actions** as the source in
`LuganoPlanB/windows`. The project site inherits the custom domain of
`LuganoPlanB/luganoplanb.github.io` and is served below `/windows/`.

1. Generate a WinSparkle key pair once with `winsparkle-tool generate-key --file private.key`.
   Back up the private key securely. Set the repository variable
   `PLANB_UPDATE_PUBLIC_KEY` to the Base64 public key printed by the tool.
2. Set `PLANB_UPDATE_PRIVATE_KEY_B64` in the `windows-update-signing` environment
   to the Base64 encoding of the entire private key file. Restrict the signing
   environment to releases from `master`.
3. Configure the `github-pages` environment to permit deployments from
   `master`, then set the repository variable `PLANB_PUBLISH_UPDATE_FEED` to
   `true`.

On a new version, the workflow signs the exact tested Inno installer after
the GitHub Release is published, verifies the signature against the public key
recorded in the package, and deploys the appcast. The installer remains a
GitHub Release asset. The signature is for WinSparkle verification.
Smoke-test **Settings → General → Check for updates** on an older configured
install and on the current release. Develop and test with a separate key pair.

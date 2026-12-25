<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# What runs on GitHub

[Build](../.github/workflows/build.yml) runs on pushes and pull requests to
`master` and `fork/readiness`. The jobs can read repository contents. Checkout
discards its credentials. Signing, publishing and WinGet submission are disabled.

1. **Verify** runs `./build.ps1 -Target Verify` on Windows AMD64. It restores
   locked packages, builds for .NET 10, runs both test suites and checks the
   TRX files and coverage thresholds.
2. **Package** starts after Verify passes. It builds twice and checks the
   [installer and manifests](RELEASING.md). Look at the diagnostic artifacts
   even if a job fails. A missing required artifact fails the upload.

The desktop fixtures simulate the safety checks. The [live desktop tests](TESTING.md#hosted-component-reproduction)
ran separately on a temporary draft PR, now closed. A green build here doesn't
tell you whether the desktop worked at both display scales.

## How version numbers work

The development line is 1.0 in [version.json](../version.json). On pushes,
the workflow finds a stable semantic version tag reachable from the exact push
commit. It passes both to `ietf-tools/semver-action`. A breaking commit marked
with `!` or a `BREAKING CHANGE:` footer proposes a major bump, for example
from 0.4.0 to 1.0.0. Without a reachable tag, the job reports that the
calculation is unavailable. The job never writes a version, tag or release.

## Review a dependency change

Dependabot checks NuGet packages and GitHub Actions monthly. Review each
lock file and action commit before rerunning Verify. The workflow pins
checkout v7, setup-dotnet v5, upload-artifact v7 and semver-action v1.

To run the offline checks, download `dist/index.js` from ietf-tools/semver-action
commit `46feaa27e7375da0e3d602721e9fb9573598b880`. Pass the file to Node.

```text
node .github/scripts/Test-ReleaseWorkflow.cjs <path-to-dist-index.js>
```

The test checks SHA256 `d88420e5c20a37bfa3ce8732d3a29998dded4feded9cd265514df81ff3553c91`
before running the parser with read-only GitHub API fixtures. Cases cover
missing tags, both forms of breaking changes, minor changes and no commits.
The test also checks permissions, branches, artifacts and action pins.
Run actionlint separately to check YAML and GitHub expressions.

# Candidate verification

`build.yml` runs `./build.ps1 -Target Verify` on pull requests targeting
`master` or `fork/readiness` and pushes to those branches. Verify owns locked
restore, the Windows AMD64 .NET 10 production build, test discovery, TRX and
coverage thresholds. The packaging job requires successful verification and
runs the same package contracts available locally. Missing artifacts fail
uploads; diagnostics upload even after failure. Jobs have only `contents: read`
and checkout does not retain credentials. Pull requests cannot publish.
WinGet submission remains disabled. No workflow signs or creates a release.

Dependabot checks NuGet projects and pinned GitHub Actions monthly. Review lock
changes and rerun Verify before accepting dependency updates. Action references
are immutable commits resolved from checkout v7, setup-dotnet v5,
upload-artifact v7 and ietf-tools/semver-action v1 during L12.1. Dependabot may
propose new pins; reviewers must inspect their changes.

The version advisory runs only on pushes. It selects a stable semver tag
reachable from the immutable push SHA and passes both tag and SHA to the pinned
ietf-tools action. Conventional breaking commits (`!` or `BREAKING CHANGE:`)
calculate a major bump, including 0.4.0 to 1.0.0. The calculation changes no
version file, tag or release. A tagless fork reports the advisory as unavailable:
the action's fallback requires a real comparison tag. It never fabricates one.
The fork now uses the 1.0 development line in `version.json`. The change
followed whole-branch review and verification of the 0.4 line.

For local offline contracts, download `dist/index.js` from commit
`46feaa27e7375da0e3d602721e9fb9573598b880` of ietf-tools/semver-action, then run:

```text
node .github/scripts/Test-ReleaseWorkflow.cjs <path-to-dist-index.js>
```

The test verifies SHA256
`d88420e5c20a37bfa3ce8732d3a29998dded4feded9cd265514df81ff3553c91`
before executing the bundled parser and version calculator with mocked read-only
GitHub API responses. Cases cover no tags, breaking syntax and footer, minor
changes and no commits. It also checks workflow gates and rejects permission,
artifact, branch and action-pin regressions. Use actionlint separately for YAML
and GitHub expression syntax. API fixtures establish calculation behavior, not
live GitHub execution. External tests remain limited to the authorized fork
draft PR, operated by the supervisor.

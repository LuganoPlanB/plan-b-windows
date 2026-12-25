// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

// Offline contracts. Pass the pinned action's dist/index.js as argv[2].
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../..');
let passed = 0;
function check(name, run) { run(); passed++; console.log(`PASS ${name}`); }
const workflow = fs.readFileSync(path.join(root, '.github/workflows/build.yml'), 'utf8').replace(/\r/g, '');
function policy(text) {
  assert.match(text, /permissions:\n  contents: read\n/);
  assert.doesNotMatch(text, /write|pull_request_target|secrets\.|continue-on-error/);
  assert.equal((text.match(/- fork\/readiness/g) || []).length, 2);
  assert.match(text, /\n  push:\n/);
  assert.match(text, /\n  pull_request:\n/);
  assert.match(text, /run: \.\/build.ps1 -Target Verify/);
  assert.match(text, /  build:\n    needs: verify\n/);
  assert.doesNotMatch(text.slice(text.indexOf('  build:')), /^    if:/m);
  for (const match of text.matchAll(/uses: ([^\s]+)/g)) assert.match(match[1], /@[a-f0-9]{40}$/);
  const uploads = text.split(/    - name:/).filter(s => s.includes('actions/upload-artifact@'));
  assert.equal(uploads.length, 2);
  for (const step of uploads) assert.match(step, /if-no-files-found: error/);
  assert.match(uploads[0], /if: always\(\)/);
  assert.match(text, /if: github.event_name == 'push'/);
  assert.match(text, /branch: \$\{\{ github.sha \}\}/);
  assert.match(text, /no reachable stable semver tag/);
  assert.match(text, /if: steps.baseline.outputs.tag != ''/);
}
check('workflow security and verification gates', () => policy(workflow));
for (const [name, before, after] of [
  ['verification bypass', 'needs: verify', 'needs: []'],
  ['write permission', 'contents: read', 'contents: write'],
  ['missing artifact accepted', 'if-no-files-found: error', 'if-no-files-found: warn'],
  ['floating action', '@3d3c42e5aac5ba805825da76410c181273ba90b1', '@v7'],
  ['missing branch', '- fork/readiness', '- unrelated'],
  ['privileged pull request trigger', '  pull_request:', '  pull_request_target:'],
  ['dropped trigger', '  push:', '  workflow_dispatch:'],
  ['packaging always bypass', '  build:\n    needs: verify', '  build:\n    if: always()\n    needs: verify']
]) check(`reject ${name}`, () => assert.throws(() => policy(workflow.replace(before, after))));
check('publication remains disabled', () => {
  const text = fs.readFileSync(path.join(root, '.github/workflows/winget.yml'), 'utf8');
  assert.match(text, /permissions: \{\}/); assert.match(text, /if: \$\{\{ false \}\}/);
});
check('monthly NuGet, Actions and REUSE maintenance', () => {
  const text = fs.readFileSync(path.join(root, '.github/dependabot.yml'), 'utf8');
  for (const ecosystem of ['nuget', 'github-actions', 'pip']) assert.ok(text.includes(`package-ecosystem: "${ecosystem}"`));
  assert.equal((text.match(/interval: "monthly"/g) || []).length, 3);
});
const bundle = fs.readFileSync(process.argv[2]);
assert.equal(crypto.createHash('sha256').update(bundle).digest('hex'), 'd88420e5c20a37bfa3ce8732d3a29998dded4feded9cd265514df81ff3553c91');
// Replace only API/core boundaries; run the pinned bundle's real parser/semver.
let source = bundle.toString();
for (const [original, replacement] of [
  ['const github = __nccwpck_require__(3228)', 'const github = globalThis.mockGithub'],
  ['const core = __nccwpck_require__(7484)', 'const core = globalThis.mockCore'],
  ['\nmain()\n', '\nglobalThis.completed = main()\n']
]) { assert.equal(source.split(original).length, 2); source = source.replace(original, replacement); }
async function action(tag, messages, expected, failure) {
  const outputs = {}; const failures = []; let compares = 0;
  const inputs = {token: 'offline', fromTag: tag || '', branch: 'a'.repeat(40), minorList: 'feat,feature', patchList: 'fix,perf', noNewCommitBehavior: 'current', noVersionBumpBehavior: 'current'};
  const sandbox = {require, __dirname: path.dirname(path.resolve(process.argv[2])), process, console, Buffer, URL, URLSearchParams, TextEncoder, TextDecoder, setTimeout, clearTimeout, module: {exports: {}}, exports: {},
    mockCore: {getInput: k => inputs[k] || '', getBooleanInput: () => false, exportVariable() {}, setOutput: (k,v) => { outputs[k] = v; }, info() {}, warning() {}, setFailed: s => failures.push(s)},
    mockGithub: {context: {repo: {owner: 'fixture', repo: 'fixture'}}, getOctokit: () => ({graphql: async (query, args) => {
      assert.equal(args.owner, 'fixture'); assert.equal(args.repo, 'fixture');
      if (tag) {
        assert.match(query, /query singleTag/); assert.equal(args.tag, `refs/tags/${tag}`);
        return {repository: {ref: {name: tag, target: {oid: 'b'.repeat(40)}}}};
      }
      assert.match(query, /query lastTags/); return {repository: {refs: {nodes: []}}};
    }, rest: {repos: {compareCommitsWithBasehead: async args => {
      assert.equal(args.basehead, `${tag}...${inputs.branch}`); compares++;
      return {data: {total_commits: messages.length, commits: messages.map(message => ({sha: 'fixture', commit: {message}}))}};
    }}}})}};
  vm.runInNewContext(source, sandbox, {timeout: 10000}); await sandbox.completed;
  if (failure) { assert.match(failures[0], /Couldn't find the latest tag/); assert.equal(compares, 0); }
  else { assert.deepEqual(failures, []); assert.equal(outputs.next, expected); }
  passed++;
}
(async () => {
  await action(null, [], null, true);
  await action('v0.0.0', ['feat(desktop): modular desktop'], 'v0.1.0');
  await action('v0.4.0', ['feat!: require .NET 10'], 'v1.0.0');
  await action('v0.4.0', ['fix: change runtime\n\nBREAKING CHANGE: remove old runtime'], 'v1.0.0');
  await action('v0.4.0', ['feat: new behavior'], 'v0.5.0');
  await action('v0.4.0', [], 'v0.4.0');
  console.log(`Release workflow contracts: ${passed} passed, 0 failed, 0 skipped.`);
})().catch(error => { console.error(error); process.exitCode = 1; });

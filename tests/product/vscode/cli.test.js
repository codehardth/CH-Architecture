'use strict'
const test = require('node:test')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const { tmpdir } = require('node:os')
const { command, parse, locations, localFile } = require('../../../src/product/vscode/cli')
const manifest = require('../../../src/product/vscode/package.json')
const policy = 'ci/shop app.yaml'
const pass = { schema: 'ch.architecture/1', status: 'pass', exit: 0, policy, covered: ['AR004'], diagnostics: [] }
const issue = { id: 'AR004', file: 'Shop.csproj', line: 8, column: 2, severity: 'error', message: 'Unexpected edge' }

test('trusted folders only, opt-in save, bundled schema and fixed argument lists', () => {
  assert.equal(manifest.capabilities.untrustedWorkspaces.supported, false)
  assert.equal(manifest.contributes.configuration.properties['chArchitecture.validateOnSave'].default, false)
  assert.deepEqual(manifest.contributes.yamlValidation.map(item => item.fileMatch), ['architecture.yaml', 'architecture.yml'])
  assert.deepEqual(command('global', 'validate', policy), ['ch-arch', ['validate', '--policy', policy, '--format', 'json']])
  assert.deepEqual(command('local', 'check', policy), ['dotnet', ['tool', 'run', 'ch-arch', 'check', '--policy', policy, '--format', 'json']])
  for (const invalid of ['../x.yaml', 'a/../../x.yml', '/x.yaml', 'C:/x.yaml', 'a\\x.yaml', '--help.yaml', 'x.txt']) {
    assert.throws(() => command('local', 'check', invalid))
  }
  assert.throws(() => command('other', 'check', policy))
  assert.throws(() => command('local', 'init', policy))
})

test('reject malformed, mismatched and incomplete results instead of reporting a pass', () => {
  const read = (doc, exit = 0) => parse(JSON.stringify(doc), exit, 'check', policy)
  assert.deepEqual(read(pass), pass)
  assert.throws(() => parse('no tool', 1, 'check', policy))
  assert.throws(() => read(pass, 1))
  for (const change of [{ schema: 'v2' }, { policy: 'other.yaml' }, { operation: 'validate' },
    { covered: [] }, { status: 'review' }, { diagnostics: [issue] }]) {
    assert.throws(() => read({ ...pass, ...change }))
  }
  const block = { ...pass, status: 'block', exit: 1 }
  for (const change of [{ line: -1 }, { column: 0.1 }, { severity: 'bad' }, { message: {} }]) {
    assert.throws(() => read({ ...block, diagnostics: [{ ...issue, ...change }] }, 1))
  }
  assert.throws(() => read(block, 1))
  assert.throws(() => parse(JSON.stringify(pass), 0, 'validate', policy))
})

test('map one-based positions and grouped counts, keeping missing and external locations at the policy', async t => {
  const root = fs.mkdtempSync(path.join(tmpdir(), 'ch-mapping-'))
  t.after(() => fs.rmSync(root, { recursive: true, force: true }))
  fs.writeFileSync(path.join(root, issue.file), '')
  fs.symlinkSync(root, path.join(root, 'link'))
  const files = ['link/Shop.csproj', '../Other.cs', '/tmp/file.cs', 'missing.cs', undefined]
  for (const file of files) assert.equal(await localFile(root, file), false)
  const [first, ...rest] = await locations(root, policy, [{ ...issue, count: 7 }, ...files.map(file => ({ ...issue, file }))])
  assert.deepEqual([first.file, first.line, first.column], ['Shop.csproj', 7, 1])
  assert.match(first.message, /7 occurrences/)
  assert.ok(rest.every(d => d.file === policy && !d.line && !d.column))
  assert.match(rest[1].message, /Other.cs:8/)
})

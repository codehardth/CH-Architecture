'use strict'
const test = require('node:test')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const { tmpdir } = require('node:os')
const { command, parse, run, locations, localFile } = require('../../../src/product/vscode/cli')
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
  for (const change of [{ line: -1 }, { column: 0.1 }, { severity: 'bad' }, { message: {} }, { id: 'FC012', guidance: {} }]) {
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

test('stop the whole process tree on cancellation and timeout, and explain a missing program', async t => {
  const root = fs.mkdtempSync(path.join(tmpdir(), 'ch-stop-'))
  const original = process.env.PATH
  t.after(() => {
    process.env.PATH = original
    fs.rmSync(root, { recursive: true, force: true })
  })
  // Stands in for the tool: a parent that waits for its own child, as ch-arch does for dotnet build.
  const file = path.join(root, 'child')
  fs.writeFileSync(path.join(root, 'ch-arch'), '#!/bin/sh\nsleep 60 &\necho $! > child.tmp\nmv child.tmp child\nwait\n', { mode: 0o755 })
  process.env.PATH = root + path.delimiter + original
  async function until(predicate) {
    for (let i = 0; i < 100; i++) {
      if (predicate()) return
      await new Promise(resolve => setTimeout(resolve, 50))
    }
    assert.fail('Timed out')
  }
  function running(pid) {
    // A stopped orphan can stay in the process table until its new parent collects it.
    try { return !/^State:\s+Z/m.test(fs.readFileSync('/proc/' + pid + '/status', 'utf8')) } catch { return false }
  }
  for (const [timeout, reason] of [[60000, /cancelled/], [1500, /timed out/]]) {
    fs.rmSync(file, { force: true })
    const controller = new AbortController()
    const result = assert.rejects(run(root, 'global', 'check', policy, controller.signal, timeout), reason)
    await until(() => fs.existsSync(file))
    const pid = fs.readFileSync(file, 'utf8').trim()
    assert.ok(running(pid))
    if (timeout === 60000) controller.abort()
    await result
    await until(() => !running(pid))
  }
  await assert.rejects(run(root, 'global', 'check', policy, AbortSignal.abort()), /cancelled/)
  process.env.PATH = path.join(root, 'empty')
  await assert.rejects(run(root, 'global', 'check', policy), /Cannot start ch-arch.*PATH/)
})

test('clock guidance follows its finding and older reports keep the original message', async () => {
  const guidance = {
    category: 'clock-read', operation: 'System.DateTime.Now', member: 'Order.Read()',
    evidence: 'Static read', possibleImpact: 'Zone drift', suggestedFix: 'Move to Shell',
    example: 'Read(DateTime now)', suggestedTest: 'Test the cutoff'
  }
  const old = { ...issue, id: 'FC012', file: undefined,
    message: 'Restricted API: System.DateTime.Now. Pass values to Core and perform effects in Shell' }
  const report = { ...pass, status: 'block', exit: 1, diagnostics: [{ ...old, guidance }, old] }
  const parsed = parse(JSON.stringify(report), 1, 'check', policy)
  for (const invalid of [
    { ...old, guidance, id: 'FC012U' }, { ...old, clock: {} },
    { ...old, guidance, severity: 'warning' },
    { ...old, guidance, message: old.message.replace(guidance.operation, 'System.Guid.NewGuid()') },
    { ...old, guidance: { ...guidance, operation: 'System.DateTime.UtcNow' } },
    ...[{ member: ' ' }, { category: 'other' }, { operation: 'System.DateTimeOffset.Today' }]
      .map(change => ({ ...old, guidance: { ...guidance, ...change } }))
  ]) {
    assert.throws(() => parse(JSON.stringify({ ...report, diagnostics: [invalid] }), 1, 'check', policy))
  }
  const [first, second] = await locations(tmpdir(), policy, parsed.diagnostics)
  for (const value of Object.values(guidance)) assert.ok(first.message.includes(value))
  assert.equal(second.message, old.message)
})

test('extended guidance must match the rule, operation and finding reason', async () => {
  const rows = [
    ['id-generation', 'Restricted API', 'System.Guid.NewGuid()'],
    ['randomness', 'Restricted API', 'System.Random.Next(int)'],
    ['randomness', 'Restricted API', 'System.Random.NextBytes(System.Span<byte>)'],
    ['external-mutation', 'External collection mutation', 'System.Collections.Generic.List<int>.Add(int)'],
    ['external-mutation', 'External collection mutation', 'System.Collections.Generic.List<System.Collections.Generic.List<int>>.Clear()'],
    ['mutable-global-state', 'Mutable global read', 'Order.Rate'],
    ['unresolved-call', 'Runtime dispatch', 'Shop.IPrice.Quote(int)']
  ]
  for (const [category, reason, operation] of rows) {
    const review = category === 'unresolved-call'
    const exit = review ? 3 : 1
    const guidance = { category, operation, member: 'Order.Price()', evidence: 'Observation', possibleImpact: 'Risk',
      suggestedFix: 'Inspect', example: 'Price(int rate)', suggestedTest: 'Test twice' }
    const finding = { ...issue, file: undefined, guidance, id: review ? 'FC012U' : 'FC012',
      severity: review ? 'warning' : 'error', message: reason + ': ' + operation + '. Details' }
    const read = d => parse(JSON.stringify({ ...pass, status: review ? 'review' : 'block', exit,
      diagnostics: [d] }), exit, 'check', policy)
    const [entry] = await locations(tmpdir(), policy, read(finding).diagnostics)
    for (const value of Object.values(guidance)) assert.ok(entry.message.includes(value))
    if (review) assert.throws(() => read({ ...finding, severity: 'error' }))
    const unsupported = {
      randomness: 'System.Random.NextDouble(int)',
      'external-mutation': 'System.Collections.Generic.List<int>.Contains(int)'
    }[category]
    if (unsupported) {
      assert.throws(() => read({ ...finding, message: finding.message.replace(operation, unsupported),
        guidance: { ...guidance, operation: unsupported } }))
    }
    for (const change of [{ id: review ? 'FC012' : 'FC012U' }, { site: {} }, { message: 'Wrong reason' },
      { guidance: { ...guidance, operation: 'Other()' } }, { guidance: { ...guidance, example: ' ' } },
      { guidance: { ...guidance, category: 'clock-read' } }]) {
      assert.throws(() => read({ ...finding, ...change }))
    }
  }
})

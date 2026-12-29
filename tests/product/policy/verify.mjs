// Compare the installed dotnet tool, the JSON Schema and the YAML language service used in VS Code.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { pathToFileURL } from 'node:url'
import Ajv from 'ajv'
import { TextDocument } from 'vscode-languageserver-textdocument'
import { stringify } from 'yaml'
import { getLanguageService } from 'yaml-language-server'

const tool = resolve(process.argv[2])
const root = mkdtempSync(join(tmpdir(), 'ch policy '))
const file = join(root, 'architecture.yaml')
const schemaFile = join(root, 'architecture.schema.json')
const header = '# yaml-language-server: $schema=./architecture.schema.json\n'
const base = { version: 1, profile: 'fcis-core', project: 'src/Shop.Core/Shop.Core.csproj', unresolved: 'review' }
const contracts = 'src/Contracts/Contracts.csproj'
const pragmatic = { profile: 'pragmatic', entities: ['Shop.Order'] }

function cli(args, exit = 0) {
  const proc = spawnSync(tool, args, {
    cwd: root, env: { ...process.env, PATH: root }, encoding: 'utf8', timeout: 15000
  })
  assert.equal(proc.status, exit, [args, proc.error, proc.stdout, proc.stderr].join('\n'))
  assert.ok(!existsSync(join(root, 'invoked')), 'validate launched dotnet')
  return proc.stdout
}

function validate(yaml, ok) {
  writeFileSync(file, yaml)
  const report = JSON.parse(cli(['validate', '--format', 'json'], ok ? 0 : 2))
  assert.equal(report.operation, 'validate')
  assert.equal(report.status, ok ? 'pass' : 'check-failed')
  assert.equal(report.exit, ok ? 0 : 2)
  assert.equal(report.policy, 'architecture.yaml')
  assert.deepEqual(report.covered, [])
  assert.equal(report.diagnostics.length, ok ? 0 : 1)
  assert.equal(readFileSync(file, 'utf8'), yaml)
  return report.diagnostics[0]
}

async function verify() {
  // A build, restore or even MSBuild evaluation would fail on these projects.
  writeFileSync(join(root, 'dotnet'), '#!/bin/sh\n: > invoked\nexit 99\n', { mode: 0o755 })
  for (const project of [base.project, contracts, 'My Domain/App.csproj']) {
    mkdirSync(dirname(join(root, project)), { recursive: true })
    writeFileSync(join(root, project), 'Not an MSBuild document')
  }
  writeFileSync(join(root, 'Shop.slnx'),
    '<Solution><Project Path="' + base.project + '" /><Project Path="' + contracts + '" /></Solution>')
  const raw = cli(['schema'])
  assert.equal(raw, readFileSync(new URL('../../../src/product/schemas/architecture.v1.schema.json', import.meta.url), 'utf8'))
  writeFileSync(schemaFile, raw)
  const schema = JSON.parse(raw)
  const matches = new Ajv({ allErrors: true, keywords: ['patternErrorMessage'] }).compile(schema)
  const service = getLanguageService({
    workspaceContext: { resolveRelativePath: (path, base) => new URL(path, base).href },
    schemaRequestService: async uri => {
      assert.equal(new URL(uri).href, pathToFileURL(schemaFile).href)
      return readFileSync(schemaFile, 'utf8')
    }
  })
  service.configure({ validate: true, completion: true, hover: true })
  let revision = 0
  const document = text => TextDocument.create(pathToFileURL(file).href, 'yaml', ++revision, header + text)
  async function complete(text, labels) {
    const doc = document(text)
    const result = await service.doComplete(doc, doc.positionAt(doc.getText().length))
    const items = result.items.map(item => item.label)
    for (const label of labels) assert.ok(items.includes(label), JSON.stringify({ text, label, items }))
  }
  await complete('', Object.keys(schema.properties).filter(k => !['solution', 'projects'].includes(k)))
  await complete('profile: ', ['fcis-core', 'solution'])
  await complete('profile: solution\n', ['solution', 'projects'])
  await complete('unresolved: ', ['review', 'block'])
  await complete('purity:\n  profile: ', ['strict', 'pragmatic'])
  await complete('purity:\n  profile: pragmatic\n  ', ['entities'])
  await complete('dependencies:\n  ', ['allowProjects'])
  const doc = document(stringify(base))
  const hover = await service.doHover(doc, doc.positionAt(doc.getText().indexOf('unresolved') + 2))
  assert.match(hover.contents.value, /exit 3/)
  for (const section of [schema, schema.properties.purity, schema.properties.dependencies]) {
    for (const [key, property] of Object.entries(section.properties)) {
      assert.ok(property.description && property.examples?.length, key)
    }
  }

  let cases = 0
  async function compare(policy, ok) {
    const yaml = stringify(policy)
    assert.equal(matches(policy), ok, yaml + JSON.stringify(matches.errors))
    const errors = await service.doValidation(document(yaml))
    assert.equal(errors.length === 0, ok, yaml + JSON.stringify(errors))
    validate(header + yaml, ok)
    cases++
  }
  for (const policy of schema.examples) await compare(policy, true)
  const graph = schema.examples.find(p => p.profile === 'solution')
  const permission = {
    rule: 'AR004', project: base.project, target: contracts, reason: 'Temporary migration', expires: '9999-12-31'
  }
  const dependencies = { allowProjects: [] }
  const temporary = { ...base, dependencies, exceptions: [permission] }
  await compare(temporary, true)
  await compare({ ...graph, exceptions: [{ ...permission, project: contracts, target: base.project }] }, true)
  const warning = {
    rule: 'FC012U', project: base.project, file: 'Domain/Rate.cs', subject: 'M:Rate.Get',
    detail: 'a'.repeat(64), reason: 'Review callback', expires: permission.expires
  }
  await compare({ ...base, exceptions: [warning] }, true)
  await compare({ ...base, exceptions: [{ ...warning, subject: 'M:Rate.Get(System.Int32*)' }] }, true)
  await compare({ ...base, exceptions: [{ ...warning, subject: 'M:Rate.*' }] }, false)
  await compare({ ...graph, exceptions: [warning] }, false)
  for (const invalid of [{ rule: 'AR002' }, { rule: 'FC012' }, { reason: ' ' }, { reason: true },
    { expires: '2028-13-01' }, { expires: 'tomorrow' }, { extra: 'unknown' }, { target: '*.csproj' }]) {
    await compare({ ...temporary, exceptions: [{ ...permission, ...invalid }] }, false)
  }
  for (const key of Object.keys(permission)) {
    const incomplete = { ...permission }
    delete incomplete[key]
    await compare({ ...temporary, exceptions: [incomplete] }, false)
  }
  await compare({ ...base, exceptions: [{ ...warning, detail: 'short' }] }, false)
  // The YAML language server does not compare mapping values for uniqueItems.
  const duplicate = { ...temporary, exceptions: [permission, { ...permission }] }
  assert.equal(matches(duplicate), false)
  assert.equal(validate(stringify(duplicate), false).id, 'SPEC006')
  assert.equal(validate(stringify({ ...temporary, exceptions: [{ ...permission, expires: '2027-02-29' }] }), false).id, 'SPEC004')
  assert.equal(validate(stringify({ ...temporary, exceptions: [{ ...permission, expires: '2000-01-01' }] }), false).id, 'SPEC008')
  for (const change of [{ solution: 'Bad.txt' }, { solution: '../Shop.sln' }, { projects: [] },
    { project: base.project }, { unresolved: 'review' }, { projects: [{ project: base.project }] },
    { projects: [{ project: base.project, allowProjects: [contracts, contracts] }] }]) {
    await compare({ ...graph, ...change }, false)
  }
  await compare({ ...base, solution: 'Shop.slnx' }, false)
  for (const extra of [
    { ddd: { aggregateRoots: { interfaces: [{ type: 'Shop.IRoot', assembly: 'Shop' }], baseClasses: ['Shop.Root<>'] } } },
    { project: 'My Domain/App.csproj' }, { acceptedGenerators: ['MyTeam.A-2', 'X_3'] },
    { purity: { profile: 'strict' } }, { purity: pragmatic }, { dependencies: { allowProjects: [] } }
  ]) await compare({ ...base, ...extra }, true)
  for (const key of Object.keys(base)) {
    const policy = { ...base }
    delete policy[key]
    await compare(policy, false)
  }
  for (const entry of [
    { ddd: { aggregateRoots: { interfaces: ['IRoot'] } } }, { ddd: { aggregateRoots: { baseClasses: ['Shop.Root<int>'] } } },
    { ddd: { aggregateRoots: { unknown: [] } } }, { ddd: { aggregateRoots: { interfaces: ['Shop.I', 'Shop.I'] } } },
    { version: '1' }, { version: 2 }, { profile: 'fcis' }, { unresolved: 'ignore' }, { typo: true },
    { acceptedGenerators: ['Bad Name'] }, { acceptedGenerators: ['Gen', 'Gen'] }, { acceptedGenerators: 'Gen' },
    { purity: { profile: 'strict', entities: [] } }, { purity: { profile: 'pragmatic' } },
    { purity: { ...pragmatic, entities: [] } }, { purity: { ...pragmatic, entities: ['Shop.2Order'] } },
    { purity: { ...pragmatic, entities: ['A', 'A'] } }, { purity: { ...pragmatic, allow: true } },
    { dependencies: {} }, { dependencies: { allowProjects: [contracts, contracts] } },
    { dependencies: { allowProjects: true } }, { dependencies: { allowProjects: [], ignored: true } },
    { dependencies: { allowProjects: ['../Other.csproj'] } }
  ]) await compare({ ...base, ...entry }, false)
  for (const project of ['/root.csproj', 'a/./b.csproj', '../b.csproj', 'a/../b.csproj', 'a//b.csproj',
    'a\\b.csproj', '-p:x.csproj', 'a;z.csproj', 'x.sln']) await compare({ ...base, project }, false)
  console.log(cases, 'policy cases agree across JSON Schema, YAML Language Server and CLI')

  // The editor shows these messages in place of the patterns.
  for (const [entry, message] of [[{ project: '../b.csproj' }, /repository-relative/],
    [{ dependencies: { allowProjects: ['../b.csproj'] } }, /repository-relative/],
    [{ acceptedGenerators: ['Bad Name'] }, /assembly name/],
    [{ purity: { ...pragmatic, entities: ['Shop.*'] } }, /exact C# type name/]]) {
    const errors = await service.doValidation(document(stringify({ ...base, ...entry })))
    assert.ok(errors.length === 1 && message.test(errors[0].message), JSON.stringify(errors))
  }

  // Filesystem identity and YAML source syntax need more information than the JSON instance contains.
  symlinkSync(base.project, join(root, 'Link.csproj'))
  for (const instance of [{ ...base, project: 'Link.csproj' }, { ...base, project: 'Missing.csproj' },
    { ...base, dependencies: { allowProjects: [base.project] } }]) {
    assert.ok(matches(instance))
    const issue = validate(stringify(instance), false)
    assert.ok(issue.line > 0 && issue.column > 0)
  }
  // Plain scalars that start with a digit are ambiguous in YAML, so the CLI asks for quotes.
  mkdirSync(join(root, '3rdParty.Core'))
  writeFileSync(join(root, '3rdParty.Core/App.csproj'), 'Not an MSBuild document')
  const yaml = stringify(base)
  const digit = quote => yaml.replace(base.project, `${quote}3rdParty.Core/App.csproj${quote}`)
  validate(digit('"'), true)
  assert.match(validate(digit(''), false).message, /quote ambiguous scalars/)
  for (const invalid of [yaml + 'version: 1\n', yaml + '---\n' + yaml, yaml.replace('review', '&mode review'),
    yaml + '#'.repeat(65536), yaml + 'purity: [']) validate(invalid, false)
  console.log('YAML syntax, file limits, project paths, completion and hover passed')
}

try {
  await verify()
} finally {
  rmSync(root, { recursive: true, force: true })
}

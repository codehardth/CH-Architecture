'use strict'
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const { tmpdir } = require('node:os')
const { execFileSync } = require('node:child_process')

async function main(feed, extension, host) {
  const temp = fs.mkdtempSync(path.join(tmpdir(), 'ch-editor-'))
  const cwd = path.join(temp, 'Shop')
  const file = name => path.join(cwd, name)
  const write = (name, value) => fs.writeFileSync(file(name), value)
  const dotnet = (...args) => execFileSync('dotnet', args, { cwd, encoding: 'utf8', timeout: 120000 })
  const tool = (...args) => dotnet('tool', 'run', 'ch-arch', ...args)
  const { run } = require(path.join(extension, 'cli.js'))
  const policy = 'architecture.yaml'
  const check = () => run(cwd, 'local', 'check', policy)
  try {
    process.env.HOME = process.env.DOTNET_CLI_HOME = path.join(temp, 'home')
    process.env.NUGET_PACKAGES = path.join(temp, 'packages')
    process.env.DOTNET_NOLOGO = process.env.DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    fs.mkdirSync(file('Domain'), { recursive: true })
    const version = JSON.parse(fs.readFileSync(path.join(feed, 'manifest.json'))).version
    const source = feed.replaceAll('&', '&amp;').replaceAll('"', '&quot;')
    write('NuGet.Config', '<configuration><packageSources><clear/><add key="product" value="' + source + '"/></packageSources></configuration>')
    dotnet('new', 'tool-manifest')
    dotnet('tool', 'install', '--local', 'CH.Architecture', '--version', version)
    const major = dotnet('--version').split('.')[0]
    write('Domain/Core.csproj', '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net' + major + '.0</TargetFramework></PropertyGroup></Project>')
    tool('init', '--template', 'fcis', '--project', 'Domain/Core.csproj')
    assert.deepEqual(JSON.parse(tool('schema')), JSON.parse(fs.readFileSync(path.join(extension, 'architecture.v1.schema.json'))))
    assert.equal((await run(cwd, 'local', 'validate', policy)).status, 'pass')
    const expired = 'expired policy.yaml'
    write(expired, JSON.stringify({
      version: 1, profile: 'solution', solution: 'Shop.slnx',
      projects: [{ project: 'Domain/Core.csproj', allowProjects: [] }, { project: 'Store.csproj', allowProjects: [] }],
      exceptions: [{ rule: 'AR004', project: 'Domain/Core.csproj', target: 'Store.csproj', reason: 'migration', expires: '2000-01-01' }]
    }, null, 2))
    write('Store.csproj', '<Project Sdk="Microsoft.NET.Sdk"/>')
    write('Shop.slnx', '<Solution><Project Path="Domain/Core.csproj"/><Project Path="Store.csproj"/></Solution>')
    const invalid = await run(cwd, 'local', 'validate', expired)
    assert.equal(invalid.diagnostics[0].id, 'SPEC008')
    assert.ok(!fs.existsSync(file('Domain/obj')))
    const clean = 'public static class Pricing {\n  public static int Price(int n) => n * 100;\n}'
    const code = 'Domain/Pricing.cs'
    write(code, clean)
    assert.equal((await check()).status, 'pass')
    write(code, clean.replace('int n', 'System.Func<int> f').replace('n * 100', 'f()'))
    const review = await check()
    assert.equal(review.status, 'review')
    assert.equal(review.diagnostics[0].id, 'FC012U')
    assert.equal(review.diagnostics[0].guidance.category, 'unresolved-call')
    write(code, `public static class Pricing {
      public static int Rate = 1;
      public static void Add(System.Collections.Generic.List<int> items, System.Random random) {
        var id = System.Guid.NewGuid();
        items.Add(random.Next(Rate));
      }
    }`)
    const extended = await check()
    assert.equal(extended.status, 'block')
    assert.deepEqual(extended.diagnostics.map(d => d.guidance.category).sort(),
      ['external-mutation', 'id-generation', 'mutable-global-state', 'mutable-global-state', 'randomness'])
    write(code, clean.replace('n * 100', 'System.DateTime.UtcNow.Day'))
    const block = await check()
    assert.equal(block.status, 'block')
    const issue = block.diagnostics[0]
    assert.deepEqual([issue.file, issue.line, issue.id], [code, 2, 'FC012'])
    console.log('Packaged CLI verified', version, issue)

    if (host === '--host') {
      await require('@vscode/test-electron').runTests({
        vscodeExecutablePath: process.env.VSCODE_EXECUTABLE_PATH,
        extensionDevelopmentPath: extension,
        extensionTestsPath: path.resolve(__dirname, 'host.js'),
        launchArgs: [cwd, '--disable-extensions', '--disable-gpu']
      })
    }
  } finally {
    fs.rmSync(temp, { recursive: true, force: true })
  }
}

main(path.resolve(process.argv[2]), path.resolve(process.argv[3]), process.argv[4])
  .catch(error => { console.error(error); process.exitCode = 1 })

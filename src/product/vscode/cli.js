'use strict'
const { spawn } = require('node:child_process')
const fs = require('node:fs/promises')
const path = require('node:path')

function relative(name) {
  return typeof name === 'string' && !/[\\:\x00-\x1f\x7f-\x9f]/.test(name) &&
    name.split('/').every(part => part && part !== '.' && part !== '..')
}

function policyPath(name) {
  if (!relative(name) || name.startsWith('-') || !/\.ya?ml$/.test(name)) {
    throw new Error('Choose a workspace-relative .yaml or .yml policy using forward slashes.')
  }
  return name
}

// Do not let mapped compiler locations or links send the editor outside the workspace.
// Missing, generated and external files are explained at the policy instead.
async function localFile(root, file) {
  if (!relative(file)) return false
  let current = root
  try {
    const segments = file.split('/')
    for (const [index, segment] of segments.entries()) {
      current = path.join(current, segment)
      const stat = await fs.lstat(current)
      if (index === segments.length - 1) return stat.isFile()
      if (!stat.isDirectory()) return false
    }
  } catch {
    return false
  }
}

function command(tool, action, policy) {
  if (!['check', 'validate'].includes(action)) throw new Error('Unknown CH.Architecture command.')
  const args = [action, '--policy', policyPath(policy), '--format', 'json']
  if (tool === 'local') return ['dotnet', ['tool', 'run', 'ch-arch', ...args]]
  if (tool === 'global') return ['ch-arch', args]
  throw new Error('Select local or global for chArchitecture.tool.')
}

function validGuidance(d) {
  if (d.clock != null || d.site != null) return false // Internal adapter metadata.
  const g = d.guidance
  if (g == null) return true
  if (typeof d.message !== 'string' || !['member', 'operation', 'evidence', 'possibleImpact',
    'suggestedFix', 'example', 'suggestedTest'].every(key => typeof g[key] === 'string' && g[key].trim())) return false
  const matches = reason => d.message.startsWith(`${reason}: ${g.operation}. `)
  if (g.category === 'unresolved-call') {
    return d.id === 'FC012U' && matches('Runtime dispatch') && g.operation.endsWith(')')
  }
  if (d.id !== 'FC012' || d.severity !== 'error') return false
  switch (g.category) {
    case 'clock-read':
      return matches('Restricted API') && ['System.DateTime.Now', 'System.DateTime.UtcNow', 'System.DateTime.Today',
        'System.DateTimeOffset.Now', 'System.DateTimeOffset.UtcNow'].includes(g.operation)
    case 'id-generation':
      return matches('Restricted API') && ['System.Guid.NewGuid()', 'System.Guid.CreateVersion7()',
        'System.Guid.CreateVersion7(System.DateTimeOffset)'].includes(g.operation)
    case 'randomness':
      return matches('Restricted API') && [
        'System.Random.Next()', 'System.Random.Next(int)', 'System.Random.Next(int, int)',
        'System.Random.NextInt64()', 'System.Random.NextInt64(long)', 'System.Random.NextInt64(long, long)',
        'System.Random.NextSingle()', 'System.Random.NextDouble()',
        'System.Random.NextBytes(byte[])', 'System.Random.NextBytes(System.Span<byte>)'
      ].includes(g.operation)
    case 'external-mutation':
      // Mirror ListOwnership.Mutates, including lists of nested generics and tuples.
      return matches('External collection mutation') && g.operation.endsWith(')') &&
        /^System\.Collections\.Generic\.List<.+>\.(Add|AddRange|Insert|InsertRange|Clear|Remove|RemoveAt|RemoveRange|RemoveAll|Reverse|Sort|TrimExcess|EnsureCapacity)\(/.test(g.operation)
    case 'mutable-global-state':
      return matches('Mutable global read') ||
        (matches('Mutable static or external declaration') && g.member === g.operation && !g.operation.endsWith(')'))
    default:
      return false
  }
}

function guidanceText(guide) {
  if (!guide) return ''
  return ['','', [guide.category, guide.member, guide.operation].join(' · '),
    'Evidence · ' + guide.evidence, 'Possible impact · ' + guide.possibleImpact,
    'Suggested fix · ' + guide.suggestedFix, 'Example · ' + guide.example,
    'Suggested test · ' + guide.suggestedTest].join('\n')
}

function parse(stdout, exit, action, policy) {
  let doc
  try { doc = JSON.parse(stdout) } catch { /* Report the same error for missing and malformed JSON. */ }
  const statuses = ['pass', 'block', 'check-failed', 'review']
  const valid = doc?.schema === 'ch.architecture/1' && Number.isInteger(exit) && exit >= 0 && exit < statuses.length &&
    doc.exit === exit && doc.status === statuses[exit] && doc.policy === policy &&
    Array.isArray(doc.covered) && doc.covered.every(id => typeof id === 'string') &&
    (action === 'validate'
      ? doc.operation === 'validate' && [0, 2].includes(exit) && !doc.covered.length
      : !doc.operation && (exit === 2 || doc.covered.length > 0)) &&
    Array.isArray(doc.diagnostics) && (exit === 0 ? !doc.diagnostics.length : doc.diagnostics.length > 0) &&
    doc.diagnostics.every(d => d && validGuidance(d) && typeof d.id === 'string' && d.id && typeof d.message === 'string' &&
      ['warning', 'error'].includes(d.severity) && (exit !== 3 || d.severity === 'warning') &&
      (d.file == null || typeof d.file === 'string') &&
      [d.line, d.column].every(n => Number.isSafeInteger(n) && n >= 0 && n <= 2147483647) &&
      (d.count == null || Number.isSafeInteger(d.count) && d.count > 0))
  if (!valid) throw new Error('Missing or inconsistent ch-arch JSON. Check the tool version and installation.')
  return doc
}

// The tool starts dotnet build, which starts processes of its own. Stopping only the first one
// would leave the build running, and it would share obj with the next check.
function stop(child) {
  if (!child.pid) return
  if (process.platform === 'win32') {
    const taskkill = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'taskkill.exe')
    spawn(taskkill, ['/pid', String(child.pid), '/T', '/F'], { windowsHide: true, stdio: 'ignore' })
      .on('error', () => child.kill())
    return
  }
  try { process.kill(-child.pid, 'SIGTERM') } catch { /* The group has already exited. */ }
}

function run(root, tool, action, policy, signal, timeout = 360000) {
  const [program, args] = command(tool, action, policy)
  return new Promise((resolve, reject) => {
    if (signal?.aborted) {
      reject(new Error('Architecture command was cancelled.'))
      return
    }
    const child = spawn(program, args, {
      cwd: root, shell: false, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'],
      // Outside Windows this creates the process group that stop ends.
      detached: process.platform !== 'win32',
      env: { ...process.env, DOTNET_NOLOGO: '1', DOTNET_CLI_TELEMETRY_OPTOUT: '1' }
    })
    const output = []
    let size = 0
    let stderr = ''
    let stopped
    function halt(reason) {
      if (stopped) return
      stopped = new Error(reason)
      stop(child)
    }
    const cancel = () => halt('Architecture command was cancelled.')
    const deadline = setTimeout(() => halt('Architecture command timed out.'), timeout)
    signal?.addEventListener('abort', cancel, { once: true })
    function finish(settle) {
      clearTimeout(deadline)
      signal?.removeEventListener('abort', cancel)
      settle()
    }
    child.stdout.on('data', chunk => {
      size += chunk.length
      if (size > 64 * 1024 * 1024) halt('Architecture report exceeds 64 MiB.')
      else output.push(chunk)
    })
    child.stderr.setEncoding('utf8').on('data', text => { stderr = (stderr + text).slice(0, 1000) })
    child.on('error', error => finish(() => reject(new Error(
      'Cannot start ' + program + '. Check that VS Code can find it on PATH, then restart VS Code. ' + error.message))))
    child.on('close', code => finish(() => {
      if (stopped) {
        reject(stopped)
        return
      }
      // Block, check-failed and review are legitimate CLI decisions, including on nonzero exit.
      try { resolve(parse(Buffer.concat(output).toString('utf8'), code, action, policy)) }
      catch (failure) {
        const hint = tool === 'local' ? 'Restore the project tool with dotnet tool restore.' : 'Check ch-arch on PATH.'
        reject(new Error([failure.message, hint, stderr.trim()].filter(Boolean).join(' ')))
      }
    }))
  })
}

async function locations(root, policy, diagnostics) {
  const paths = new Map()
  const entries = []
  for (const d of diagnostics) {
    if (d.file && !paths.has(d.file)) paths.set(d.file, await localFile(root, d.file))
    const located = paths.get(d.file)
    const prefix = d.file && !located ? d.file + (d.line ? ':' + d.line : '') + ' · ' : ''
    entries.push({
      file: located ? d.file : policy,
      line: located && d.line ? d.line - 1 : 0,
      column: located && d.line && d.column ? d.column - 1 : 0,
      id: d.id, severity: d.severity,
      message: prefix + d.message + (d.count ? ' (' + d.count + ' occurrences, first location)' : '') + guidanceText(d.guidance)
    })
  }
  return entries
}

module.exports = { command, parse, run, localFile, policyPath, locations }

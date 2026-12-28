'use strict'
const { execFile } = require('node:child_process')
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
    doc.diagnostics.every(d => d && typeof d.id === 'string' && d.id && typeof d.message === 'string' &&
      ['warning', 'error'].includes(d.severity) && (d.file == null || typeof d.file === 'string') &&
      [d.line, d.column].every(n => Number.isSafeInteger(n) && n >= 0 && n <= 2147483647) &&
      (d.count == null || Number.isSafeInteger(d.count) && d.count > 0))
  if (!valid) throw new Error('Missing or inconsistent ch-arch JSON. Check the tool version and installation.')
  return doc
}

function run(root, tool, action, policy, signal) {
  const [program, args] = command(tool, action, policy)
  return new Promise((resolve, reject) => {
    execFile(program, args, {
      cwd: root, signal, shell: false, windowsHide: true, timeout: 360000, maxBuffer: 64 * 1024 * 1024,
      env: { ...process.env, DOTNET_NOLOGO: '1', DOTNET_CLI_TELEMETRY_OPTOUT: '1' }
    }, (error, stdout, stderr) => {
      if (error && (error.killed || !Number.isInteger(error.code))) {
        reject(new Error(error.killed ? 'Architecture command timed out or was stopped.' : error.message))
        return
      }
      // Block, check-failed and review are legitimate CLI decisions, including on nonzero exit.
      try { resolve(parse(stdout, error?.code ?? 0, action, policy)) }
      catch (failure) {
        const hint = tool === 'local' ? 'Restore the project tool with dotnet tool restore.' : 'Check ch-arch on PATH.'
        reject(new Error([failure.message, hint, stderr.trim().slice(0, 1000)].filter(Boolean).join(' ')))
      }
    })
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
      message: prefix + d.message + (d.count ? ' (' + d.count + ' occurrences, first location)' : '')
    })
  }
  return entries
}

module.exports = { command, parse, run, localFile, policyPath, locations }

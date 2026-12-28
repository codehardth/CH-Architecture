'use strict'
const assert = require('node:assert/strict')
const vscode = require('vscode')
const { workspace, commands, window, languages, Uri, DiagnosticSeverity } = vscode

async function until(predicate) {
  for (let i = 0; i < 200; i++) {
    if (predicate()) return
    await new Promise(resolve => setTimeout(resolve, 100))
  }
  assert.fail('VS Code did not publish the expected diagnostics')
}

exports.run = async () => {
  const root = workspace.workspaceFolders[0].uri
  const policy = Uri.joinPath(root, 'architecture.yaml')
  const code = Uri.joinPath(root, 'Domain', 'Pricing.cs')
  const custom = Uri.joinPath(root, 'expired policy.yaml')
  const invoke = (command, ...args) => commands.executeCommand('chArchitecture.' + command, ...args)
  const findings = uri => languages.getDiagnostics(uri).filter(d => d.source === 'CH.Architecture')
  const config = workspace.getConfiguration('chArchitecture', root)
  assert.equal(config.get('validateOnSave'), false)
  await invoke('check')
  await until(() => findings(code).length === 1)
  const [issue] = findings(code)
  assert.equal(issue.code, 'FC012')
  for (const value of ['clock-read', 'Pricing.Price(int)', 'System.DateTime.UtcNow', 'Roslyn',
    'Possible impact', 'Suggested fix', 'IsDue(', 'Suggested test']) assert.ok(issue.message.includes(value), value)
  assert.equal(issue.severity, DiagnosticSeverity.Error)
  assert.deepEqual([issue.range.start.line, issue.range.start.character], [1, 36])
  await invoke('openPolicy')
  const doc = window.activeTextEditor.document
  assert.equal(doc.uri.fsPath, policy.fsPath)
  assert.equal(findings(code).length, 1)
  await invoke('validate', custom)
  await until(() => findings(custom)[0]?.code === 'SPEC008')
  assert.ok(findings(custom)[0].range.start.line > 0)
  assert.equal(findings(code).length, 0)
  await invoke('clear')
  await until(() => findings(custom).length === 0)
  await config.update('validateOnSave', true, vscode.ConfigurationTarget.Workspace)
  const original = doc.getText()
  async function replace(text) {
    const edit = new vscode.WorkspaceEdit()
    edit.replace(doc.uri, new vscode.Range(doc.positionAt(0), doc.positionAt(doc.getText().length)), text)
    assert.ok(await workspace.applyEdit(edit))
    assert.ok(await doc.save())
  }
  await replace(Buffer.from(await workspace.fs.readFile(custom)).toString())
  await until(() => findings(policy)[0]?.code === 'SPEC008')
  await replace(original)
  await until(() => !findings(policy).length)
  await invoke('validate')
  assert.deepEqual(findings(policy), [])
  // Typing in a checked source while the check runs cancels it. Its late result must not appear.
  const source = await workspace.openTextDocument(code)
  const pending = invoke('check')
  await new Promise(resolve => setTimeout(resolve, 1000))
  const typing = new vscode.WorkspaceEdit()
  typing.insert(code, new vscode.Position(0, 0), ' ')
  assert.ok(await workspace.applyEdit(typing))
  await pending
  assert.deepEqual(findings(code), [])
  assert.ok(await source.save())
  await invoke('check')
  await until(() => findings(code).length === 1)
  await invoke('help')
  assert.match(window.activeTextEditor.document.getText(), /CH.Architecture for VS Code/)
  console.log('VS Code host verified source positions, policy selection, expiry, clear, save, cancellation and help')
}

'use strict'
const path = require('node:path')
const vscode = require('vscode')
const { commands, window, workspace, Uri } = vscode
const cli = require('./cli')

const name = 'CH.Architecture'
const settings = folder => workspace.getConfiguration('chArchitecture', folder.uri)
const relative = (folder, uri) => path.relative(folder.uri.fsPath, uri.fsPath).split(path.sep).join('/')
const inFolder = (folder, uri) => workspace.getWorkspaceFolder(uri)?.uri.toString() === folder.uri.toString()

async function selectFolder(resource) {
  if (resource) {
    const folder = workspace.getWorkspaceFolder(resource)
    if (!folder) throw new Error('Select a policy inside a workspace folder.')
    return folder
  }
  const folders = workspace.workspaceFolders
  if (!folders?.length) throw new Error('Open a repository folder first.')
  const active = window.activeTextEditor?.document.uri
  return (active && workspace.getWorkspaceFolder(active)) ||
    (folders.length === 1 ? folders[0] : window.showWorkspaceFolderPick())
}

function affects(run, uri) {
  if (!inFolder(run.folder, uri)) return false
  const file = relative(run.folder, uri)
  return file === run.policy || (run.action === 'check' && /\.(cs|csproj|slnx?|props|targets)$/i.test(file))
}

function markers(folder, entries) {
  const files = new Map()
  for (const entry of entries) {
    const { file, line, column, id, message, severity } = entry
    const range = new vscode.Range(line, column, line, column + 1)
    const level = severity === 'error' ? vscode.DiagnosticSeverity.Error : vscode.DiagnosticSeverity.Warning
    const diagnostic = new vscode.Diagnostic(range, message, level)
    diagnostic.source = name
    diagnostic.code = id
    if (!files.has(file)) files.set(file, [Uri.joinPath(folder.uri, file), []])
    files.get(file)[1].push(diagnostic)
  }
  return [...files.values()]
}

function activate(context) {
  const output = window.createOutputChannel(name)
  const runs = new Map()
  function clear(folder) {
    const key = folder.uri.toString()
    const previous = runs.get(key)
    if (!previous) return
    runs.delete(key)
    previous.controller.abort()
    previous.collection.dispose()
  }
  function clearAll() {
    for (const { folder } of runs.values()) clear(folder)
  }
  function failure(error) {
    output.appendLine(error.message)
    void window.showErrorMessage(name + ' · ' + error.message, 'Show Output')
      .then(choice => { if (choice) output.show() })
  }

  async function execute(action, resource, automatic = false) {
    if (!workspace.isTrusted) return
    const folder = await selectFolder(resource)
    if (!folder) return
    const config = settings(folder)
    if (action !== 'openPolicy') clear(folder)
    const policy = cli.policyPath(resource ? relative(folder, resource) : config.get('policy'))
    const label = [folder.name, action, policy].join(' · ')
    const root = folder.uri.fsPath
    if (action === 'openPolicy') {
      if (!await cli.localFile(root, policy)) throw new Error('Cannot open ' + policy + '. See CH.Architecture Policy Help.')
      await window.showTextDocument(Uri.joinPath(folder.uri, policy))
      return
    }
    const controller = new AbortController()
    const collection = vscode.languages.createDiagnosticCollection()
    const run = { folder, policy, action, label, controller, collection, pending: true }
    runs.set(folder.uri.toString(), run)
    const { signal } = controller
    try {
      if (workspace.textDocuments.some(doc => doc.isDirty && affects(run, doc.uri))) {
        throw new Error('Save your changes before running ' + label + '.')
      }
      if (!await cli.localFile(root, policy)) {
        throw new Error('Expected a regular policy file at ' + policy + '. See CH.Architecture Policy Help.')
      }
      if (signal.aborted) return

      output.appendLine(label)
      const invoke = () => cli.run(root, config.get('tool'), action, policy, signal)
      const report = automatic ? await invoke() : await window.withProgress({
        location: vscode.ProgressLocation.Notification, title: name + ' · ' + label, cancellable: true
      }, async (_, token) => {
        const cancellation = token.onCancellationRequested(() => { if (!signal.aborted) clear(folder) })
        try { return await invoke() } finally { cancellation.dispose() }
      })
      if (signal.aborted) return
      const entries = await cli.locations(root, policy, report.diagnostics)
      if (signal.aborted) return
      collection.set(markers(folder, entries))
      const count = report.summary?.findings ?? entries.length
      const result = label + ' · ' + report.status + ' · ' + count + ' finding(s)'
      output.appendLine(result)
      for (const e of report.exceptions ?? []) {
        output.appendLine([e.status, e.key.rule, e.key.project, e.key.target ?? e.key.file,
          e.key.subject, 'expires ' + e.expires, e.reason].filter(Boolean).join(' · ').replace(/[\r\n]/g, ' '))
      }
      if (automatic) {
        window.setStatusBarMessage(result, 5000)
      } else if (report.exit === 0) {
        void window.showInformationMessage(result)
      } else {
        const notify = report.exit === 3 ? window.showWarningMessage : window.showErrorMessage
        void notify(result, 'Problems').then(choice => {
          if (choice) return commands.executeCommand('workbench.actions.view.problems')
        })
      }
    } catch (error) {
      if (!signal.aborted) {
        clear(folder)
        failure(error)
      }
    } finally {
      run.pending = false
    }
  }

  function register(id, handler) {
    context.subscriptions.push(commands.registerCommand('chArchitecture.' + id, handler))
  }
  for (const action of ['check', 'validate', 'openPolicy']) {
    register(action, resource => execute(action, resource).catch(failure))
  }
  register('help', () => window.showTextDocument(Uri.joinPath(context.extensionUri, 'readme.md')))
  register('output', () => output.show())
  register('clear', clearAll)
  context.subscriptions.push(output, { dispose: clearAll },
    workspace.onDidChangeWorkspaceFolders(event => event.removed.forEach(clear)),
    workspace.onDidChangeConfiguration(event => {
      for (const { folder } of runs.values()) {
        if (event.affectsConfiguration('chArchitecture', folder.uri)) clear(folder)
      }
    }),
    workspace.onDidChangeTextDocument(({ document, contentChanges }) => {
      if (!contentChanges.length) return
      for (const run of runs.values()) {
        if (!affects(run, document.uri)) continue
        // Without a note, a check that someone waits for would just disappear.
        if (run.pending) {
          const note = run.label + ' · cancelled because ' + relative(run.folder, document.uri) + ' changed. Save and run it again.'
          output.appendLine(note)
          window.setStatusBarMessage(note, 10000)
        }
        clear(run.folder)
      }
    }),
    workspace.onDidSaveTextDocument(document => {
      const folder = workspace.getWorkspaceFolder(document.uri)
      if (!workspace.isTrusted || !folder) return
      const config = settings(folder)
      if (config.get('validateOnSave') === true && relative(folder, document.uri) === config.get('policy')) {
        void execute('validate', document.uri, true).catch(failure)
      }
    }))
}

module.exports = { activate }

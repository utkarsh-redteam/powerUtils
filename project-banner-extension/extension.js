const vscode = require('vscode');
const path = require('path');

let banner;

function boldText(text) {
  return Array.from(text, char => {
    const code = char.codePointAt(0);
    if (code >= 65 && code <= 90) return String.fromCodePoint(0x1D5D4 + code - 65);
    if (code >= 97 && code <= 122) return String.fromCodePoint(0x1D5EE + code - 97);
    if (code >= 48 && code <= 57) return String.fromCodePoint(0x1D7EC + code - 48);
    return char;
  }).join('');
}

function updateBanner() {
  banner.backgroundColor = new vscode.ThemeColor('statusBarItem.warningBackground');
  banner.color = new vscode.ThemeColor('statusBarItem.warningForeground');
  const folder = vscode.workspace.workspaceFolders?.[0];
  if (!folder) {
    banner.text = `$(window) ${boldText('No project open')}`;
    banner.tooltip = 'Project Banner is active. Open a folder to show its project name.';
    banner.show();
    return;
  }

  const root = folder.uri.fsPath;
  const name = path.basename(root);
  banner.text = `$(folder) ${boldText(name)}`;
  banner.tooltip = `Project: ${name}\n${root}`;
  banner.show();
}

function activate(context) {
  banner = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 1000);
  context.subscriptions.push(
    banner,
    vscode.workspace.onDidChangeWorkspaceFolders(updateBanner),
    vscode.commands.registerCommand('projectBanner.show', updateBanner)
  );
  updateBanner();
}

function deactivate() {}

module.exports = { activate, deactivate };

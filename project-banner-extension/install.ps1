$ErrorActionPreference = 'Stop'

$vsixPath = Join-Path $PSScriptRoot 'project-banner-1.0.2.vsix'
if (-not (Test-Path -LiteralPath $vsixPath -PathType Leaf)) {
    throw "Project Banner installer not found: $vsixPath. Package the extension first."
}

$codeCommand = Get-Command 'code' -ErrorAction SilentlyContinue
if ($codeCommand) {
    $codePath = $codeCommand.Source
} else {
    $codePath = Join-Path $env:LOCALAPPDATA 'Programs\Microsoft VS Code\bin\code.cmd'
    if (-not (Test-Path -LiteralPath $codePath -PathType Leaf)) {
        throw "Could not find the VS Code command-line tool. Add 'code' to PATH or install VS Code in its default location."
    }
}

& $codePath --install-extension $vsixPath --force
if ($LASTEXITCODE -ne 0) {
    throw "VS Code failed to install Project Banner (exit code $LASTEXITCODE)."
}

Write-Host 'Project Banner installed. Run Developer: Reload Window in VS Code to activate it.'

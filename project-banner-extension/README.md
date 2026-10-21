# Project Banner

Shows the current project name in a pale-yellow status bar item. The banner is
visible in every VS Code window where the extension is installed, including
windows without an open folder.

## Build the installer

From this directory, run:

```powershell
npx --yes @vscode/vsce package --no-dependencies --allow-missing-repository
```

This creates `project-banner-1.0.2.vsix`. Install it with:

```powershell
.\install.ps1
```

## Configure the banner color

The yellow background and black text are set through VS Code user settings and
need to be configured separately on each machine. In VS Code, run
**Preferences: Open User Settings (JSON)** from the Command Palette and merge
these entries into the settings file:

```json
"workbench.colorCustomizations": {
  "statusBarItem.warningBackground": "#FFF2B3",
  "statusBarItem.warningForeground": "#310606"
}
```

If `workbench.colorCustomizations` already exists, add the two color entries
inside the existing object rather than adding a duplicate. These are shared
warning-status colors and also affect other warning status-bar items. Reload
the VS Code window if the colors do not update immediately.

The pale-yellow appearance uses VS Code's shared warning status-bar colors, so
it also changes other warning status items. Individual status-bar items do not
support custom font size or weight. The project name uses Unicode bold-style
characters to provide a bold appearance in the status bar.

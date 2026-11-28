# NetDot 1.2

A lightweight Windows system tray indicator written in C# (.NET Framework 4.x) that answers two questions at a glance:

- **Centre dot**: Internet connectivity status (checked every 5 seconds via ICMP ping to `1.1.1.1` / `8.8.8.8` with a TCP fallback to `1.1.1.1:443`)
  - **Green** — Online
  - **Red** — Offline
  - **Grey** — Checking
- **Outer ring**: Color-coded by the first letter of the connected Wi-Fi network's SSID (no ring when on Ethernet or disconnected; white ring if the SSID is unavailable).

## Installation

Run `Install.cmd` to compile `NetDot.cs` using the built-in Windows .NET Framework C# compiler and install it. Run `Uninstall.cmd` to remove it.

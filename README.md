# Atoll

A top-edge HUD for Windows 10 and 11 with media controls, timers, notes, clipboard history, calendar, volume mixer, and coding agent monitoring. Everything runs locally without an account.

## Features

Atoll ships with 11 widgets that can be toggled and reordered in Settings:

| Widget | Description |
| --- | --- |
| Clock | Local time (12/24-hour) and world cities |
| Now Playing | Media controls, album-art glow, and per-app volume |
| Focus Timer | Pomodoro, custom timer, stopwatch, Zen screen dimming, and ambient sounds (white/pink/brown noise, rain, ocean, fireplace) |
| Notes | Auto-saving local scratchpad and checklists |
| Inbox | Windows notifications grouped by app with live peeks |
| Clipboard | Searchable text and image clipboard history |
| Volume Mixer | Master volume dial, per-app faders, and mic mute |
| File Shelf | Drag-and-drop staging shelf for moving files between apps |
| Calendar | Today's agenda, `.ics` feeds (Google, Outlook, iCloud), and meeting countdowns |
| System | Live CPU/RAM graphs, battery status, and keep-awake toggle |
| Agents | Session monitor and prompts for Claude Code, Codex, Antigravity, and Cursor |

### Behavior

- Shapes and themes: Notch (flush with the top edge) or Floating pill, 3 sizes (`Compact`, `Standard`, `Spacious`), and 4 dark themes (`Obsidian`, `Graphite`, `Frosted Dark`, `Midnight Tint`).
- Compact HUDs: On-island indicators for volume, brightness, battery, Caps Lock, mic mute, and copied items.
- Fullscreen detection: Hides automatically over fullscreen apps and games, with an optional top-edge hover reveal.

## Keyboard Shortcuts

Global hotkeys are enabled by default and configurable in Settings > Interactions:

| Shortcut | Action |
| --- | --- |
| `Ctrl + Alt + Space` | Toggle / expand Atoll |
| `Ctrl + Alt + V` | Open Clipboard |
| `Ctrl + Alt + N` | Open Notes |
| `Ctrl + Alt + M` | Toggle microphone mute |
| `Ctrl + Alt + F` | Start / pause Focus Timer |

## Install

Requires Windows 10 (build 19041+) or Windows 11, 64-bit.

1. Download `Atoll-Setup.exe` from the [latest GitHub release](https://github.com/makanafendi/atoll/releases/latest).
2. Run `Atoll-Setup.exe`:
   - Install: Installs for the current user without admin rights, adds a Start menu shortcut, and optionally adds a desktop shortcut.
   - Repair: Shown when Atoll is already installed; updates program files while keeping notes and settings.
   - Remove: Uninstalls Atoll and asks whether to delete local notes and settings. You can also uninstall from Windows Settings > Apps.

## Integrations

- Coding Agents: Open Settings > Integrations to enable or disable hooks for Claude Code, Codex, Antigravity, and Cursor.
- Windows Notifications (Inbox): Enable Developer Mode in Windows Settings, then open Settings > Integrations and click Connect notifications.

## Building from Source

### Prerequisites

- Windows 10 (19041+) or Windows 11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- [Inno Setup 6](https://jrsoftware.org/isdl.php) (needed to build `Atoll-Setup.exe`)

### Build and Package

```powershell
.\scripts\Build-Release.ps1
.\dist\Atoll-Setup.exe
```

Run directly during development:

```powershell
dotnet run --project src\Atoll\Atoll.csproj
```

## Local Data and Updates

- Local storage: Notes, clipboard history, settings, and agent hooks are stored in `%LocalAppData%\Atoll`.
- In-app updates: When a newer GitHub release is available, an Update button appears in Settings.

# Atoll

Atoll puts a small island at the top of your Windows desktop. Click it to switch tracks, start a focus session, find something you copied, or check your next meeting. Close it and a timer, song, or notification can stay in view while you work.

![Atoll walkthrough with sample data showing the 11 widgets, compact alerts, and Settings](docs/images/atoll-preview.gif)

## Install

Atoll runs on 64-bit Windows 10 (build 19041 or later) and Windows 11. Both downloads include the .NET runtime. [Latest release](https://github.com/makanafendi/atoll/releases/latest)

- **Installer.** Run `Atoll-Setup.exe` to install for your Windows account. Setup adds a Start menu shortcut and offers a desktop shortcut. To upgrade an installed copy of v1.0.0, run the new installer and choose **Repair**. This keeps your notes and settings.
- **Portable ZIP.** Extract the entire `win-x64.zip` archive to a folder you can write to, then run `Atoll.exe`. To upgrade a portable copy of v1.0.0, quit Atoll from the tray and extract the new archive into its folder.

## Use the island

Click the island or press **Ctrl + Alt + Space** to open it. Scroll through the widgets or select one using the side dots or bottom icon bar. Press **Esc** to go back or collapse the island. Right-click the island to open Settings, switch shapes, or hide it. The system tray menu can bring it back.

| Widget | What you can do |
| --- | --- |
| Clock | Switch between local time and saved world cities in 12- or 24-hour format. |
| Now Playing | Switch media players, play or pause, skip, seek, and adjust the player’s volume. Available controls depend on the active player. |
| Focus Timer | Run a Pomodoro with breaks, set a custom countdown, or record stopwatch laps. Zen mode offers screen dimming and six ambient sounds. |
| Notes | Search and pin notes or checklists. Check off tasks from the gallery, open a card to edit it, and retry a failed save. |
| Inbox | Read notification previews, filter by app, and dismiss items. Connect Windows notifications to include Notification Center items. |
| Clipboard | Search copied text, links, images, and file entries. Copy an item again, pin it, or pause capture. Long text and whitespace are preserved. |
| Volume Mixer | Adjust master output, microphone level, and per-app faders. Switch output devices or mute the microphone. |
| File Shelf | Drop files or folders on the island, then drag them into another app. The shelf remembers up to 24 paths. |
| Calendar | Add a quick event, subscribe to an ICS feed, see meeting countdowns, and open meeting links. |
| System | Watch CPU and memory graphs, check battery status, or keep the PC awake. Quick actions open Snipping Tool and Bluetooth settings, switch Windows appearance, or lock the PC. |
| Agents | Monitor coding sessions, view tasks, and respond to supported permission or input requests. Integrations are available for Claude Code, Codex, Antigravity, and Cursor. |

## Settings

| Section | Controls |
| --- | --- |
| Appearance | Choose Notch or Floating, one of three sizes and four dark themes, a display, and side dots or a bottom icon bar. Adjust the island’s position, lighting, startup, and animation settings. |
| Interactions | Enable hover controls, drag to switch shapes, or show a second activity beside the island. Choose which compact alerts appear for volume, brightness, battery, Caps Lock, microphone, and clipboard events. Set fullscreen hiding, top-edge reveal, and global shortcuts. |
| Widgets | Enable widgets and change their order by dragging or using the move buttons. |
| Clock, Focus & Calendar | Manage world cities, time format, Zen dimming, ambient volume, and calendar feed URLs. |
| Sounds | Enable and preview the timer bell, notification chime, and control clicks. |
| Integrations | Install or remove coding-agent hooks and connect Windows notifications. For Notification Center access, enable Windows Developer Mode, choose **Connect notifications**, restart Atoll, and allow access when prompted. |

## Keyboard shortcuts

Global shortcuts are enabled by default. You can turn them off together under **Settings → Interactions**.

| Shortcut | Action |
| --- | --- |
| Ctrl + Alt + Space | Open or collapse the island |
| Ctrl + Alt + V | Open Clipboard |
| Ctrl + Alt + N | Open Notes |
| Ctrl + Alt + M | Mute or unmute the microphone |
| Ctrl + Alt + F | Start or pause the focus timer |
| Arrow keys in the expanded island | Switch widgets |
| 1–9 in the expanded island | Open the corresponding enabled widget |
| Esc | Return from a detail view or collapse the island |

When a volume dial or fader has focus, the arrow keys adjust it by 1%, Page Up and Page Down by 10%, and Home and End select the minimum and maximum.

## Data and updates

Atoll stores settings, notes, clipboard history, calendar data, and file shelf paths in `%LocalAppData%\Atoll`. The portable build uses the same data folder. Coding-agent integrations also use each agent’s local configuration. Calendar feed sync contacts the URLs you add, and Atoll checks GitHub for releases. When a newer build is available, Settings offers an **Update** button.

## Build from source

Use the .NET 9 SDK on Windows. To launch the app and run the regression checks, run these commands separately from the repository root. The checks use a temporary data folder.

```powershell
dotnet run --project src/Atoll/Atoll.csproj
dotnet run --project tests/Atoll.RegressionChecks -c Release
```

To build the self-contained x64 app, portable ZIP, and installer, install Inno Setup 6 and run the packaging script. It writes the app to `dist/Atoll/`, the portable archive to `dist/Atoll-win-x64.zip`, and the installer to `dist/Atoll-Setup.exe`.

```powershell
.\scripts\Build-Release.ps1
```

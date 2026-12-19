# ScriptGPT Companion

A small cross-platform app that manages the permissions and capabilities of
[ScriptGPT](https://github.com/UsualGothubGeek92735/scriptgpt), the local AI coding agent.

ScriptGPT can run shell commands, edit files, use SSH, drive a browser and talk to hardware.
The companion decides what it is allowed to do: which tools are enabled, which actions need
confirmation, which folders and SSH hosts are off-limits, and whether the agent runs in
read-only mode. It also lets you browse ScriptGPT's audit log and launch the agent.

Written in C# with no external dependencies.

## Install

Download the archive for your platform from the **Releases** section:

| Platform | Asset |
|---|---|
| Windows x86_64 | `scriptgpt-companion-windows-x86_64.exe` or `.zip` |
| Linux x86_64 | `scriptgpt-companion-linux-x86_64` or `.tar.gz` |
| Linux arm64 | `scriptgpt-companion-linux-arm64` or `.tar.gz` |
| macOS arm64 | `scriptgpt-companion-macos-arm64` or `.tar.gz` |
| Source code | `scriptgpt-companion-source.tar.gz` |

Each archive holds a single self-contained executable - no loose `.dll` files and no .NET
install needed. On macOS/Linux use the archive (it keeps the executable bit) or `chmod +x`
the downloaded binary.

Extract and run `scriptgpt-companion` (`scriptgpt-companion.exe` on Windows).

ScriptGPT itself is installed separately from
[the ScriptGPT repository](https://github.com/UsualGothubGeek92735/scriptgpt).

## App window

Running `scriptgpt-companion` with no arguments opens a GTK app with real on/off switches for
every permission and app setting, dropdowns for the permission profile and typing sound
(clicky, clacky, thocky, creamy, poppy - with a preview button), and buttons for SSH status
and setup, plugins, chats, updating the companion and launching ScriptGPT. The companion runs
independently alongside ScriptGPT and keeps itself up to date from the latest GitHub release
(disable with the Auto-update switch or run `scriptgpt-companion --update` manually).

The terminal menu is still available with `--cli`.

## Interactive manager

Run without arguments:

```bash
scriptgpt-companion
```

```
 1  Read-only mode ............. off
 2  Allow dangerous tools ..... on
 3  Auto-approve dangerous ... off
 4  No Admin mode ............. off
 5  Offline mode .............. off
 ...
 0  Save & exit
 x  Exit without saving
```

Navigate with **↑/↓ (or a/d)**, press **Enter** to select an option, **s** to save and exit,
**q** to quit without saving, or **0** to save and exit.

Permission changes are held in memory until you save. Changes in the Voice and **AI settings**
sections (model, Ollama URL, temperature, max steps, review rounds, auto-approve, wake word,
voice, voice chat) are written to ScriptGPT's `config.json` immediately.

## Command line

```bash
scriptgpt-companion --gui              # force the graphical app
scriptgpt-companion --cli              # force the terminal menu
scriptgpt-companion --update           # install the latest companion release
scriptgpt-companion --show                   # print effective permissions
scriptgpt-companion --path                   # where permissions.json lives
scriptgpt-companion --profile safe           # apply a profile and save
scriptgpt-companion --reset                  # back to the standard profile
scriptgpt-companion --audit 50                # last 50 ScriptGPT tool calls
scriptgpt-companion --set network=false
scriptgpt-companion --set allowedSshHosts=myserver,*.example.com
scriptgpt-companion --set deniedPaths="~/.ssh,~/secrets"
scriptgpt-companion --set confirmTools=run_shell,ssh_exec
```

Multiple `--set` flags can be combined. Lists are comma separated; an empty value clears the
list. Booleans accept `true/false`, `on/off`, `yes/no` and `1/0`.

## Profiles

| Profile | Meaning |
|---|---|
| `readonly` | Only read-only tools (file reads, web search/fetch, browser snapshot, port listing) |
| `safe` | File access limited to the working directory; dangerous actions always confirmed |
| `standard` | Defaults: all tools, sensitive folders blocked, dangerous actions confirmed |
| `full` | No blocked paths or command rules, dangerous tools auto-approved (trusted machines only) |

## Permission settings

| Setting | Effect |
|---|---|
| `readOnly` | Blocks every tool that changes something |
| `allowDangerousTools` | If off, shell/SSH/delete/hardware-write tools are denied entirely |
| `autoApproveDangerous` | Skips the confirmation prompt for dangerous tools |
| `network` | Blocks web search/fetch and browser tools |
| `ssh` | Blocks SSH command and file-transfer tools |
| `browser` | Blocks browser automation |
| `hardware` | Blocks serial hardware tools |
| `allowAdmin` | Whether commands needing root/admin are allowed. The **No Admin** toggle turns this off. |
| `offlineMode` | Blocks web search/fetch, browser tools and software installation. Local Ollama, files and shell still work. |
| `allowedTools` | If non-empty, only these tools may run |
| `deniedTools` | Always blocked |
| `confirmTools` | Always ask for confirmation |
| `allowedPaths` | If non-empty, local file access must stay under these paths |
| `deniedPaths` | Always blocked paths (`~` is expanded) |
| `allowedSshHosts` | If non-empty, SSH is limited to these hosts (`*.example.com` works) |
| `deniedCommandPatterns` | Regexes that block shell/SSH commands |

ScriptGPT reads the same file, so changes apply the next time it runs.

## Audit log

ScriptGPT records every tool call (allowed, confirmed, denied or declined) in
`audit.jsonl` next to the permissions file. The companion's **View audit log** option and the
`--audit` flag show the latest entries.

## Voice settings

The **Voice** section of the menu manages ScriptGPT's voice options in its `config.json`:

- **21 Wake word** - the name ScriptGPT listens for during voice chat.
- **22 Voice chat** - turns voice chat off or back on.
- **23 Voice** - lists the available text-to-speech voices, saves your choice and plays an
  audio example with it.

## AI settings

Items 24-29 and 38 edit ScriptGPT's model, Ollama URL, temperature, max steps, review rounds,
auto-approve and thinking level. Thinking level is `quick`, `normal` (default), `high` or `max` -
it adjusts reasoning guidance and self-review depth.

## Appearance

Menu item **31 (Appearance → Liquid glass)** turns the glass effect on or off. It is saved as
`liquidGlass` in ScriptGPT's `config.json`; the desktop app and web UI honor it the next time
they start. The same section has **36 Sound effects**, **37 Typing volume** and the typing
sound style picker (clicky, clacky, thocky, creamy, poppy).

## Personalization and system

- **32 Your name** - what ScriptGPT calls you (greetings and prompts). Saved as `userName`.
- **33 SSH status** - client, key, agent and server status.
- **34 SSH setup** - runs the SSH key/config/agent/server setup.

## Plugins

Menu item **35 (Plugins → Manage plugins)** lists the plugins installed for ScriptGPT and
lets you enable or disable one through the ScriptGPT CLI. Enabled plugin tools become
available to the AI.

## Chats

Menu item **30 (Chats → Manage chats)** lists the conversations saved by the ScriptGPT desktop
app and lets you rename or delete them. Chat files live in ScriptGPT's config directory under
`chats/`, so the desktop app picks up the changes the next time it starts.

## Development

```bash
dotnet run --project tests/ScriptGPT.Companion.Tests/ScriptGPT.Companion.Tests.csproj
dotnet run --project src/ScriptGPT.Companion/ScriptGPT.Companion.csproj
```

Helper scripts:

| Script | Purpose |
|---|---|
| `scripts/dev.sh` | Run the companion from source |
| `scripts/test.sh` | Run the test suite |
| `scripts/install.sh` | Publish, install the launcher and desktop entry |
| `scripts/uninstall.sh` | Remove the installation (settings are kept) |

Configuration lives in:

- Linux/macOS: `~/.config/scriptgpt/`
- Windows: `%APPDATA%\scriptgpt\`

## Versioning

Releases are tagged with semantic versions (`v1.0.0`). The `VERSION` file is the base: edit
it to bump the minor or major version (`1.1.0`, `2.0.0`); otherwise each push releases the next
unused patch (`1.0.1`, `1.0.2`, ...).

## Releases

Every push to `main` runs the tests, publishes single-file self-contained executables for
Windows, macOS and Linux, and creates a new GitHub release with the executables, archives,
source code and detailed release notes.

## License

MIT

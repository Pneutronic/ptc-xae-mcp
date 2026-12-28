# Pneutronic XAE MCP

> Technical name: `ptc-xae-mcp` (repository, `ptc-xae-mcp.exe`, install folder,
> `%LOCALAPPDATA%\ptc-xae-mcp`).

An [MCP](https://modelcontextprotocol.io/) server that gives an AI coding
assistant (Claude Code or any other MCP client) direct control of a
[Beckhoff TwinCAT 3](https://www.beckhoff.com/) XAE (eXtended Automation
Engineering) instance — the engineering environment for TwinCAT PLC/motion
projects — through its COM Automation Interface. It runs as a small WinForms
host application with an embedded local HTTP server; the GUI and the MCP
tools drive the same underlying TwinCAT session.

Typical uses: read and write PLC source (POUs, GVLs, DUTs) and PLC visualizations,
build a project and parse the compiler output, manage library references, drive online/login
and download, read ADS variables and wait for or record live signals, inspect EtherCAT/fieldbus topology,
read and edit TwinCAT HMI projects, record with TwinCAT Scope, read a TwinSAFE project and manage its
standard alias devices, and more — see [docs/mcp-capabilities.md](docs/mcp-capabilities.md) for the full,
generated list of tools with their parameters.

## Download

**[⬇ Latest installer (GitHub Releases)](https://github.com/Pneutronic/ptc-xae-mcp/releases/latest)** —
under **Assets** at the bottom of the release: `ptc-xae-mcp-setup-<version>.exe` and its `.sha256`.

The installer needs administrator rights and installs to
`C:\Program Files\Pneutronic\ptc-xae-mcp`. It is **not code-signed**, so Windows SmartScreen may warn
("More info" → "Run anyway"). Check the download against the `.sha256` first:

```powershell
(Get-FileHash .\ptc-xae-mcp-setup-<version>.exe -Algorithm SHA256).Hash.ToLower()
Get-Content .\ptc-xae-mcp-setup-<version>.exe.sha256
```

Both lines must show the same hash. To build from source instead, see [Build](#build).

The installer wizard comes in 13 languages (English, German, French, Italian, Spanish, Brazilian Portuguese, Dutch,
Polish, Turkish, Czech, Russian, Japanese, Korean) and follows the Windows display language; `/LANG=french` (the
language name in English, lower case) forces one, also for a silent install. The language of the wizard becomes the
language of the app for its first start when the app has it (see [Language](#language)).

**Staying current.** Releases are published only on
[GitHub Releases](https://github.com/Pneutronic/ptc-xae-mcp/releases); to update, run the newer
installer over the installed version. The app never updates itself and never downloads anything.
To learn about a new release, use *Menu → Check for updates…* in the host window, or switch on
*Check for a new release at start* in *Settings…* (off by default). Both send one `HEAD` request to
`github.com/Pneutronic/ptc-xae-mcp/releases/latest` and compare the version in the redirect; the
result is a line in the run log and a link to the release page. Details and the administrator
switch-off in [SECURITY.md](SECURITY.md#update-check-opt-in).

> **Independent project.** Pneutronic XAE MCP is developed and maintained by
> Pneutronic AG, an official Beckhoff Solution Provider. The software itself is
> **not a Beckhoff product**: it is not endorsed, certified or supported by
> Beckhoff Automation GmbH & Co. KG, and it is not affiliated with Anthropic PBC.
> Please do not contact Beckhoff support about this software;
> use the [issue tracker](https://github.com/Pneutronic/ptc-xae-mcp/issues)
> instead. You need your own licensed TwinCAT installation; this project does
> not include or redistribute any Beckhoff software.

> **Safety notice.** Several tools act on a *running* controller: login and
> download, start/stop, writing ADS variables and init values, activating a
> configuration, and the commissioning tools (`twincat_ibn_*`), which drive
> real outputs. An AI assistant calling them can move machinery. This
> software is not a safety component and must never be part of a safety
> function. Use it on simulation targets or on machines that the responsible
> person has secured and released for commissioning; review what the
> assistant proposes before it writes to a controller. The software is
> provided "as is" without warranty, see the LICENSE (Apache-2.0, sections 7
> and 8).

## Prerequisites

- **Windows** (WinForms host; the COM Automation Interface and several P/Invoke
  paths are Windows-only).
- **TwinCAT XAE 3.1.4026 or 3.1.4024** (Beckhoff's engineering environment) installed on
  the same machine. The Automation Interface this project drives is part of
  the XAE install, not a separate download. A project's `TcVersion` selects the XAE host:
  4026 and later the 64-bit XAE (`TcXaeShell.DTE.17.0`), older versions the 32-bit one
  (`TcXaeShell.DTE.15.0`).
- **.NET 10 SDK** to build.
- Optional, only if you use the corresponding tools:
  - **TE130x (Scope View)** for the Scope/measurement tools.
  - **TE2000 (HMI Engineering)** for the HMI tools.

TwinCAT itself is proprietary Beckhoff software and is not redistributed by
this project — see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

### Tested with

| Component | Version |
|---|---|
| TwinCAT XAE (TcXaeShell) | 3.1.4026.22; 3.1.4024.22 |
| TwinCAT User Mode Runtime (TC1700) | 3.1.4026.25 |
| MCP client | Claude Code with Claude models |

Every release runs the unit suite on CI and the live integration suite against a
real XAE 3.1.4026.22 (see [CONTRIBUTING.md](CONTRIBUTING.md)); 3.1.4024.22 is tested on a
separate machine when a change concerns it. Other 4024/4026 builds and other MCP clients are
expected to work but are not part of the release test.

## Build

```powershell
dotnet build src\PtcXaeMcp.WinForms\ptc-xae-mcp.sln -c Release
```

`-p:TwinCat=true|false` forces whether the TwinCAT-only COM partials (Scope,
EventLogger) are compiled in; it auto-detects from the local TwinCAT install
when omitted. See [src/README.md](src/README.md) for the full project layout
and how to run each test layer.

## Run

Start *Pneutronic XAE MCP* from the Start menu (installed under `C:\Program Files\Pneutronic\ptc-xae-mcp`),
or a self-built `ptc-xae-mcp.exe` from `src\PtcXaeMcp.WinForms\bin\<Debug|Release>\net10.0-windows\`
(the installer itself is built from [setup/](setup/)). It opens a small WinForms window and
always starts the embedded MCP server on `http://localhost:5010` — a plain
double-click is enough. `--http-server` is still accepted for existing launchers
and makes a second instance exit quietly (exit code 2) instead of showing a dialog.
A second instance refuses to start (single-instance mutex) rather than binding
a second copy of the port.

Add `--diagnostics` (or set `PTC_XAE_MCP_DIAGNOSTICS=1`) to also register a
second, non-production tool group — research/demo/test-support tools such as
`ptc_test_marker`, `twincat_show_step`, `twincat_safety_recon`,
`twincat_safety_probe_create_alias`, `twincat_dump_nc_tree`, `twincat_scope_probe`, `twincat_ibn_arm`
(IBN Live arming for the test suite — released clients cannot arm; a human arms in the
*Approvals* view). A released MCP client never needs this flag; the live integration suite host sets it.
**Never run a host connected to a real machine with `--diagnostics`.**

## The host window

The window is the server's cockpit, not a second user interface for the tools —
TwinCAT is operated through the MCP client. It has a header and three views:

- **Header** — XAE, project and MCP status (port and connected clients), **Stop**
  (cancels the running schema apply, like `twincat_stop`) and a **Menu**: refresh
  status, *Open sample project*, *Connect a client…*, *Settings…*, the recovery
  actions *Close XAE instance* and *Dismiss security dialog*, the log folder, the
  light/dark theme and *Check for updates…* (see [Download](#download)).
- **Activity** — every tool call with arguments, result and duration, an HTML report,
  and *Run again in Console* for a selected call.
- **Approvals** — every human approval in one place: IBN Live (arming happens only
  here; ABORT / RELEASE-ALL, remaining time, audit log; each proposed step opens a
  confirm popup), the restore popup of the persistent snapshot (PLC state, target and
  the differences; nothing is written until you confirm) and the history of HMI write
  approvals. The tab shows a badge while something is pending.
- **Console** — run any MCP tool by hand through the real MCP path (same token
  check, lock and activity log as an AI client): search, a form generated from the
  tool's parameters, raw JSON, favourites. Tools that are not read-only ask for
  confirmation first. Handy for debugging the Automation Interface without an AI.

![Console view](docs/images/window-console.png)

![Approvals view](docs/images/window-approvals.png)

**Getting started without an AI client:** start the exe, choose *Menu → Open sample
project* (a copy of the neutral fixture is opened from your Documents folder), then
run the *Getting started* favourites in the Console (status, open project — fill in the
`.sln` path —, list PLC objects, build, error list). *Menu → Connect a client…* shows the configuration for Claude Code or
another MCP client and tests the connection.

### Language

The window, its dialogs, the confirmation texts and the prompts come in ten languages: English, German, French, Italian, Spanish, Brazilian Portuguese, Dutch, Polish, Turkish and
Simplified Chinese. The language is the first of these that names one of them: the environment variable `PTC_XAE_MCP_LANGUAGE` (`en`, `de`,
`fr`, `it`, `es`, `pt`, `nl`, `pl`, `tr`, `zh`; a value the app does not have is ignored and shown in *Settings…*), your choice in *Settings… → Language*
(applied when you press OK), the language of the installer wizard, the Windows display language, English.

A language marked *translation not yet reviewed* in the list has been translated but not yet checked by a native
speaker; corrections are welcome as issues. What stays English on purpose: the results of the tools, their error
messages, the tool names and descriptions. An AI client reads them, and it answers you in your own language.

## Connect from Claude Code

Add it to your MCP client config (e.g. `.mcp.json` in your project, or the
equivalent for another MCP client):

```json
{
  "mcpServers": {
    "ptc-xae": {
      "url": "http://localhost:5010/"
    }
  }
}
```

Or run `claude mcp add --transport http ptc-xae http://localhost:5010/`; the window's
*Menu → Connect a client…* shows both, including the header to add when
`PTC_XAE_MCP_TOKEN` is set. Step by step for Claude Code (also inside the XAE Shell),
GitHub Copilot in VS Code and other clients: [docs/integration.md](docs/integration.md).

The exe must already be running (see "Run" above) — the client connects to
the existing HTTP server rather than launching it. `GET http://localhost:5010/health`
gives a quick liveness check (version, uptime, connected-session count, log
paths, access policy, tool profile) without going through the MCP handshake.

### Which tools a client sees

Every tool belongs to one toolset: `meta`, `project`, `build`, `plc`, `ads`, `runtime`, `license`, `io`, `hmi`,
`scope`, `nc`, `safety`, `ibn`, `motion`. A client sees the toolsets of its **tool profile**:

| Profile | Toolsets | Chosen for |
|---|---|---|
| `all` | every toolset | Claude clients and any client not listed below |
| `core` | `meta`, `project`, `build`, `plc`, `ads`, `runtime` | clients whose name contains Cursor, Visual Studio Code, VS Code, Copilot, Windsurf or Hermes |

*Settings… → Tool profile* or `PTC_XAE_MCP_TOOLSETS` (`all`, `core`, or a list such as `core,hmi`) sets one profile
for every client. The profile only decides what is listed; `twincat_get_client_info` shows the one in force.

**Hermes Agent** does not put MCP tools into the model's tool list directly. It lists them in a tool-search catalog
of about 4000 tokens (`tools.tool_search.listing_max_tokens`, at most `threshold_pct` % of the context) and loads a
tool's description and parameters only when the model calls `tool_describe`. With `core` the catalog shows each tool
with the first sentence of its description; with `all` only the names fit. If you need more toolsets in Hermes, raise
`listing_max_tokens` (about 6000 for `all`), or set `tools.tool_search.enabled: off` so that every tool is passed with
its full schema (about 67 000 tokens for `all`).

### Prompts and resources

Besides tools the server offers **prompts** — step-by-step workflows you pick in the client (in Claude Code as
`/mcp__ptc-xae__plc-change` etc.): `plc-change`, `commission-ethercat`, `diagnose-runtime`, `run-tcunit`,
`scope-measure`, `doctor` — and **resources** you pull into the chat without a tool call (in Claude Code with
`@ptc-xae:`): `ptc-xae://status`, `ptc-xae://plc/elements`, `ptc-xae://plc/element/{path}` (URI-encoded tree path),
`ptc-xae://build/errors`, `ptc-xae://toolsets`.

### Workflow tools

Two tools run the chains that otherwise take four to six calls, with the order and the abort rules fixed:

- **`twincat_deploy`** builds (PLC project, or the whole solution with `buildSolution`), checks `expectSymbols`, activates
  the configuration with a restart of TwinCAT, checks over ADS that the target's system and the PLC runtime read Run
  (and puts the PLC into Run when it does not) and, with `lifeSign` conditions, waits for a sign of life
  (`twincat_ads_wait_until`). The first step that fails ends the run: build errors are never activated, and an
  activation that cannot be shown to have taken effect is never followed by a PLC start. The answer is a step table
  (`step`, `ok`, `durationMs`, `message`). A human is asked once for the whole run, and a `requestKey` makes a retry safe.
- **`twincat_release_check`** (read-only) gives one traffic light per technical finding before a hand-over: Error List
  against the newest PLC source, Check all objects, the last static-analysis report, libraries installed and pinned,
  required licenses against the target, boot project, PLC runtime state, open XAE dialogs. What it cannot read without
  building or saving is `unknown`, never green. It lists findings; whether a hand-over is ready stays a human's judgement.

### Motion Designer projects

Two tools (toolset `motion`) write and read TwinCAT Motion Designer (TE5910) projects without the XAE:
**`twincat_motion_design_create`** writes one servo axis as a `.tnzip` from given values (load case belt, spindle or
rotary, motion profile, gearbox ratio, motor, drive with its accessories, DC link of an EL72, AX5000 or AX8000 with
extra modules); **`twincat_motion_design_read`** summarises an existing project. They do no sizing and choose no
products: the values come from the caller, and the Motion Designer does the calculation after
*File → Open → Open Solution from Archive*.

### When the XAE shows a dialog

A dialog the XAE opens blocks its automation. `twincat_xae_dialogs` lists the open dialogs with their buttons;
`twincat_xae_dialog_answer` presses one. Dialogs that confirm an activation, restart, download, login, delete,
safety or license action are listed but never answered by a tool — a person answers them in the XAE. A call that a
dialog holds for more than 3 s answers `[Blocked]` with the dialog instead of hanging; the XAE call goes on, and the
next call starts once it has returned (`PTC_XAE_MCP_DIALOG_WATCH=off` switches this off).

## Applying an IO schema (`twincat_apply_schema`)

`twincat_apply_schema` builds an EtherCAT topology and links the IO points that
name a PLC symbol, from a JSON schema. Through MCP it is **fail-closed by
default** (`failClosed=true`):

- the PLC project and the EtherCAT master must match by exact name — there is
  no fallback to the first PLC or master; the target master must be empty;
- an IO point links to the `AT %I*` / `AT %Q*` variable named by
  `ioPoints[].symbol`, the full PLC instance path
  (`MAIN.fbCyl.LimitSwitchWorkingPosition`, `MAIN.aCyl[1].bOut`,
  `MAIN.aGrid[2,1].bIn`). The symbol is looked up exactly in the process image
  of the PLC's instance (inputs only for direction `I`, outputs only for `Q`);
  a symbol that is not there, or is there twice, is reported and nothing is
  linked for that point;
- a point without `symbol` only builds the hardware and is counted as
  `notLinked`;
- the schema creates no GVL: the `AT %I*` / `AT %Q*` variables are declared in
  the PLC code beforehand.

Pass `failClosed=false` for the lenient greenfield resolution of PLC and
master.

## Security model

The server binds to `localhost:5010` only, checks the `Host`/`Origin` headers
on every request, and supports an optional bearer token
(`PTC_XAE_MCP_TOKEN`) for local multi-user machines. It is designed to be
reachable only from the machine it runs on, by whatever process/user can
already reach that port — it is **not** a network service and has no
authentication model beyond that token. Full threat model and details:
[SECURITY.md](SECURITY.md).

**Access policy.** What the connected clients may do is set outside the tools — in *Settings…* (saved to
`%LOCALAPPDATA%\ptc-xae-mcp\policy.json`) or with environment variables; when both are set, the stricter wins:

| Setting | Values | Environment variable |
|---|---|---|
| Access level | `read` (only tools that change nothing), `engineer` (also the project: PLC code, IO, mapping, libraries, build, save), `runtime` (also target systems: activate, login, PLC start/stop, ADS writes, routes, system mode, User Mode Runtime) | `PTC_XAE_MCP_ACCESS` |
| Blocked NetIds | no runtime action on these systems; reading stays allowed | `PTC_XAE_MCP_BLOCKED_NETIDS` (`;`-separated) |
| Allowed NetIds | runtime actions only on these systems | `PTC_XAE_MCP_ALLOWED_NETIDS` |
| Allowed variable writes | variable writes (`twincat_write_ads_variable`, `twincat_hmi_write_symbol`, `twincat_write_init_symbol`, `twincat_persistent_snapshot_restore`) reach only symbols matching one of these patterns, e.g. `MAIN.stTest.*; GVL_Param.r*` (`*` any text, `?` one character, case ignored) | `PTC_XAE_MCP_ADS_WRITE_ALLOW` (`;`-separated) |
| Denied variable writes | these symbols are never written, whatever the allowed list says | `PTC_XAE_MCP_ADS_WRITE_DENY` |
| Human confirmation | `remote` (default): a human confirms activate, restart, PLC start/stop, system mode, login and ADS writes on systems other than this machine; `all`: also activate, restart, stop and mode switches on this machine; `off`: nobody is asked | `PTC_XAE_MCP_CONFIRM` |

`local` in a list means this PC and its User Mode Runtimes. Without any setting everything is allowed, as before.
The symbol lists keep an agent on the commissioning variables (test flags, parameters) of a customer machine while valves,
axes and safety-related signals stay out of reach; a restore that would write one symbol outside the lists is refused as a
whole. Of two sources (window and environment) the allowed lists are intersected and the denied lists added up.
A refused call returns `[Error]` and does nothing; tools above the level are left out of the tool list. Emergency
stops (`twincat_stop`, `twincat_shutdown`, `twincat_force_close_xae`, the IBN abort/disarm/release) always work. No
tool can read the policy file or change the policy; `twincat_get_status` shows it, and the window title names a
restricted level (`READ ONLY`, `ENGINEER`).

**Human confirmation.** The tool parameters `confirm`, `autoConfirmRestart` and `autoConfirmLogin` are set by the agent
and answer XAE dialogs; they are no consent. Before an action with effect on a target system the server asks a *human*:
through MCP elicitation, so the client shows the question (tool, target, arguments) in its own window; a decline or a
cancel does nothing. A client without elicitation gets `[Confirm]` and a token bound to that tool, those arguments and
that target; a human presses *Release* in the *Approvals* tab of this window, and only then does the repeated call with
`confirmationToken` run — once, within 180 s. With the default `remote` nothing is asked for this machine or its User
Mode Runtimes, so local work and the live test suite run unchanged. Dry runs, reads, project changes, the emergency
stops, HMI writes and snapshot restores (which a human already confirms in the window) are never asked.
`twincat_doctor` and `twincat_get_client_info` report the mode and whether the client can be asked in-band.

**Request keys.** A call to `twincat_deploy`, `twincat_activate_config`, `twincat_restart_runtime`, `twincat_activate_boot_project`,
`twincat_persistent_snapshot_restore`, `twincat_write_ads_variable` or any other tool a human is asked about may carry a
`requestKey` (a UUID). A client that timed out while the host went on, and then asks again, would otherwise run the action
twice. With a key the same call never runs twice: a repeat returns the stored result (with a second line saying so), a
request that is still running is reported as running, and a request the host never saw finish (restart, cancel, a call
held by an XAE dialog) answers `[Warn] outcome_unknown` with the live ADS state of the target — it is never retried
by itself; to run it again on purpose, use a new key. The same key with other arguments is an error.
`twincat_receipt_get` shows the receipt. Receipts are kept for seven days in
`%LOCALAPPDATA%\ptc-xae-mcp\receipts.jsonl` (no tool can read or write that file). Without a key everything works as before.

**No telemetry.** No usage statistics, no crash reports, no license check:
nothing is sent to Pneutronic. The app connects to the systems you address
through the tools: TwinCAT targets over ADS (and, when you configure it, the
ADS-over-MQTT broker of your TwinCAT router), a TwinCAT HMI server, and the web
page given to `twincat_hmi_check_liveview`. The only other connection is the
**update check**, which is off by default and only ever runs when you switch it
on in *Settings…* or click *Menu → Check for updates…*; it sends a single
request to github.com with the product name and version and downloads nothing
(see [SECURITY.md](SECURITY.md#update-check-opt-in)).

## Privacy

Tool results go to the MCP client you connect, and the client may send them to
its AI provider. The logs stay on your machine; the activity log contains tool
arguments and results in plain text, including PLC source and variable values.
What is stored where, for how long, how to delete it and which connections the
app opens: [PRIVACY.md](PRIVACY.md).

## Logs

Two rolling log sinks live under `%LOCALAPPDATA%\ptc-xae-mcp\`:

| File | Content |
|---|---|
| `host-<yyyyMMdd>.log` | Global exceptions, server start/stop, session connects, warnings from ASP.NET/Kestrel/the MCP SDK |
| `activity-<yyyyMMdd-HHmmss-fff>.log` | Per-run JSON-lines trace of every MCP tool call with arguments and result |

See [src/README.md](src/README.md#logs) for retention
settings and environment variables, and [PRIVACY.md](PRIVACY.md) for every other file
the app writes. `/health` reports the exact current file paths.

## License and trademarks

Licensed under the Apache License 2.0, see [LICENSE](LICENSE) and
[NOTICE](NOTICE). "Pneutronic XAE MCP", "ptc-xae-mcp", "Pneutronic" and the
Pneutronic logo are trademarks of Pneutronic AG and are not covered by the code
license, see [TRADEMARKS.md](TRADEMARKS.md).

Third-party marks used in this documentation to describe compatibility:

- Beckhoff®, TwinCAT® and TwinSAFE® are registered trademarks of, and
  licensed by, Beckhoff Automation GmbH, Germany.
- EtherCAT® is a registered trademark and patented technology, licensed by
  Beckhoff Automation GmbH, Germany.
- Claude is a trademark of Anthropic PBC.
- Microsoft, Windows, Visual Studio and .NET are trademarks of the Microsoft
  group of companies.

All other names may be trademarks of their respective owners. Their use here
is nominative and implies no affiliation or endorsement. Third-party
components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for the CI/live-test gates.

## Support

Help for this project happens in the open: ask questions in
[Discussions](https://github.com/Pneutronic/ptc-xae-mcp/discussions) and report bugs or ideas in
[Issues](https://github.com/Pneutronic/ptc-xae-mcp/issues), see [SUPPORT.md](SUPPORT.md).
If you would like professional support, or help introducing AI-assisted engineering in your
TwinCAT team, Pneutronic AG (PTC) offers both as a service: [pneutronic.ch](https://www.pneutronic.ch).

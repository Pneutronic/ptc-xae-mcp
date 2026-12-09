# Pneutronic XAE MCP — Connecting an AI client

The server runs on the machine where TwinCAT XAE is installed and listens on
`http://localhost:5010/` only. Start it first; a client connects to the running
server and does not launch it.

## Start the server

- Installed: *Pneutronic XAE MCP* in the Start menu
  (`C:\Program Files\Pneutronic\ptc-xae-mcp\ptc-xae-mcp.exe`).
- Built from source: `src\PtcXaeMcp.WinForms\bin\Release\net10.0-windows\ptc-xae-mcp.exe`.

A plain start (double-click) is enough; the window stays open while the server runs.
Check it with `http://localhost:5010/health` in a browser or with
`curl http://localhost:5010/health` — the answer is JSON with the version, uptime,
connected sessions, log paths and the access policy.

To start it with Windows, put a shortcut to `ptc-xae-mcp.exe` into the startup folder
(`Win+R` → `shell:startup`).

*Menu → Connect a client…* in the window shows the configuration below for the
running server (including the `Authorization` header when `PTC_XAE_MCP_TOKEN` is set)
and tests the connection.

## Claude Code

Install Claude Code as described on [claude.com/claude-code](https://claude.com/claude-code).
Then either run, once:

```powershell
claude mcp add --transport http ptc-xae http://localhost:5010/
```

or put a `.mcp.json` into the folder you start Claude Code from (for example the
TwinCAT project folder):

```json
{
  "mcpServers": {
    "ptc-xae": {
      "url": "http://localhost:5010/"
    }
  }
}
```

Start `claude` in that folder and ask, for example, *"What is the TwinCAT status?"* —
Claude calls `twincat_get_status`. `/mcp` in Claude Code lists the server and its tools;
the server's prompts appear as `/mcp__ptc-xae__<name>`.

### Claude Code inside the TwinCAT XAE Shell

The XAE Shell is a Visual Studio shell with an integrated terminal, so Claude Code can
run next to the project in a terminal profile of its own:

1. **Tools → Options → Environment → Terminal**, **Add** a profile:

   | Field | Value |
   |---|---|
   | Name | `Claude` |
   | Shell location | `C:\WINDOWS\system32\cmd.exe` |
   | Arguments | `/k "cd /d <TwinCAT project folder> && claude"` |

2. **OK**, then pick the profile in the terminal window's drop-down next to `+`.

## GitHub Copilot (agent mode) in VS Code

Add the server to `.vscode/mcp.json` in the workspace (or to the user-level MCP
configuration, see the VS Code documentation on MCP servers):

```json
{
  "servers": {
    "ptc-xae": {
      "type": "http",
      "url": "http://localhost:5010/"
    }
  }
}
```

Open Copilot Chat, switch to agent mode, and the `twincat_*` tools are available.

## Other MCP clients

Any client that speaks MCP over Streamable HTTP connects to `http://localhost:5010/`.
Clients whose name contains Cursor, Visual Studio Code, VS Code, Copilot, Windsurf or
Hermes get the smaller `core` tool profile by default; see the README, section
*Which tools a client sees*, for the profiles and how to change them.

## Notes

- The server is reachable from this machine only. It never listens on a network
  interface, and opening a firewall port does not change that; see
  [SECURITY.md](../SECURITY.md).
- Which actions a client may run (read only, engineering, runtime) and which ones a
  person has to confirm is set in the window's *Settings…*, not by the client; see the
  README, section *Security model*.

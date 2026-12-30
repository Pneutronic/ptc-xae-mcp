# Privacy policy: Pneutronic XAE MCP

Product: Pneutronic XAE MCP (`ptc-xae-mcp`, winget package `Pneutronic.XaeMcp`), version 4.12.1 and later.
Publisher: Pneutronic AG, Switzerland, <https://www.pneutronic.ch>.
Contact for privacy questions: <support@pneutronic.ch>.
Last changed: 2026-12-28.

## Summary

- The app runs on your PC. **Pneutronic AG receives no data from it**: no telemetry, no usage statistics, no crash
  reports, no account.
- The app gives the MCP client **you** connect (for example an AI coding assistant) access to your TwinCAT project and
  controllers. What a tool returns goes to that client, and **the client may send it to its AI provider**. That
  processing is outside this app and outside Pneutronic's control.
- The app writes logs and working files on your PC. The activity log contains tool arguments and results, which can
  include PLC source code and variable values, **in plain text**.
- You can delete all of these files at any time. Uninstalling the app does not delete them.

## 1. What data the app handles

The app is an engineering tool. It does not ask for your name and has no user accounts. The data it handles is mainly
technical, but some of it can identify a person or a company, for example a Windows user name in a file path, an author
name in a source comment, or a user name of an HMI server.

Depending on the tools that are called, the app handles:

- PLC source code, declarations, comments, libraries, visualizations and HMI project files
- project names, file paths, compiler messages and analysis findings
- values of controller variables, recordings, scope data, events and core dump contents
- I/O topology, device identities and serial numbers, license information
- network data of controllers: host names, AMS NetIds, IP and MAC addresses, routes, hardware serial numbers
- user names and groups of a TwinCAT HMI server, and whether a password is set (not the password)
- credentials for an ADS route (passed to the tool) or an HMI server (user name passed to the tool; the password is read
  from an environment variable you name)
- name and version that the connected MCP client reports about itself

## 2. The MCP client and its AI provider

Every tool result, resource and confirmation question is returned to the connected MCP client over a local connection.
The app itself never contacts an AI provider.

What happens next is decided by the client you chose. Most AI assistants send the content of the conversation,
including tool arguments and results, to the provider of the AI model. The provider may process it in another country,
keep it, or use it as its terms allow. Pneutronic AG is not a party to that processing, receives none of it and cannot
delete it. Before you connect a client:

- read the privacy terms of the client and of its AI provider (retention, training use, location),
- make sure you may share the project with them; source code and machine data often belong to a customer,
- use a business agreement or a locally run model where your obligations require it.

To stop sharing, disconnect the client or close the app. For data the provider already holds, contact the provider.

## 3. Data stored on your PC

`%LOCALAPPDATA%\ptc-xae-mcp\`:

| File | Content | Kept |
|---|---|---|
| `activity-*.log` | Every tool call: time, tool, arguments, result (each cut at 8192 characters), success, duration. **Not redacted**, with one exception: the password of `twincat_add_route` is left out (the user name can appear in the entry for its confirmation) | Newest 50 runs and at most 30 days; older files are deleted when a new run starts |
| `activity-*.html` | The same content as a report, written only when you open the report | Until you delete it |
| `host-*.log` | Start and stop, errors, client name, version and session id, access policy, rejected requests; in one case (a call that an XAE dialog had blocked) also the tool result | 30 days |
| `receipts.jsonl` | Only for calls with a `requestKey`: key, tool, a hash of the arguments, target NetId, times, result (up to 256 K characters) | 7 days; expired entries are removed when the app starts |
| `policy.json` | Your access policy: level, NetId lists, variable lists, confirmation mode | Until you delete it |
| `snapshots\` | Values of persistent variables, target NetId, solution name | Until you delete it |
| `move\`, `visu\` | Copies of PLC source and visualizations, made before a change | Until you delete it |
| `library-signatures\`, `static-analysis\` | Library interfaces; analysis findings | Until you delete it, or replaced by the next run |

`%APPDATA%\ptc-xae-mcp\` (kept until you delete it):

| File | Content |
|---|---|
| `ui.json` | Theme, language, window position, tool profile, update-check setting |
| `presets.json` | Console favourites with their arguments **as typed**. Do not save a favourite that contains a password |

`%TEMP%`:

| Files | Content | Kept |
|---|---|---|
| `ptc-xae-mcp\rec\` | Recorded variable values | Files older than 7 days are deleted by a later recording |
| `ptc-xae-mcp\solutions\` | Generated solution files that contain project paths | Until you delete it |
| `tc_security_code_*.png` | Image of a TwinCAT security-code or login dialog | Until you delete it |
| Other working files of single tools | Imports, exports, scope data, browser profile | Normally removed after use |

Files you or the client ask for (exports, recordings, project changes, the sample project in your Documents folder) are
written to the place given in the request and stay there. If the environment variable `PTC_XAE_MCP_REPORTS_MIRROR=1` is
set and the app runs from a source checkout, a second copy of the activity log is written to that checkout.

Recent calls, connected sessions, pending confirmations and approval histories are also held in memory and are gone
when the app closes. The bearer token (section 6) is read from the environment and is not written to disk by the app.

The files are not encrypted by the app. They are protected by the permissions of your Windows profile; use disk
encryption if the PC holds confidential projects.

## 4. Deletion and retention settings

- **Delete everything:** close the app, then delete `%LOCALAPPDATA%\ptc-xae-mcp`, `%APPDATA%\ptc-xae-mcp`,
  `%TEMP%\ptc-xae-mcp` and, in `%TEMP%`, the files `tc_security_code_*.png` and `ptc-xae-mcp-*`. This also resets your
  settings **and your access policy**.
- **Delete only the logs:** *Menu → Open log folder*, then delete the files.
- **Shorter retention:** set the environment variables `PTC_XAE_MCP_LOG_KEEP_RUNS` and `PTC_XAE_MCP_LOG_KEEP_DAYS`
  (minimum 1). Logging cannot be switched off.
- *Clear* in the *Activity* view empties the view and starts a new log file. It does not delete the previous one.
- **Uninstalling** removes the program, not the files above. Delete them yourself if you no longer need them.

Because Pneutronic AG holds none of this data, it cannot look it up, correct it or delete it for you.

## 5. Network connections

The app opens these connections, and no others of its own:

| Connection | When | What is sent |
|---|---|---|
| MCP client, and the app's own Console and connection test, to the app on this PC (`http://localhost:5010`) | While the app runs | Tool calls and results |
| ADS to TwinCAT systems | When a tool addresses a system | Read and write requests, variable values |
| TwinCAT HMI server | When an HMI server tool is called | Requests to the server address given in the call, sign-in data if given |
| Web page in a headless Edge or Chrome | When `twincat_hmi_check_liveview` is called | A normal page request to the address given in the call |
| `github.com` (update check) | **Off by default.** At start if you switch it on, or when you click *Check for updates…* | One request with the product name and version. GitHub sees your IP address |

Some tools make the TwinCAT XAE act on the network: searching for controllers, adding a route, publishing an HMI
project, downloading to a controller. Links in the app open in your browser. TwinCAT, the browser and GitHub follow
their own privacy terms.

Administrators can block the update check for all users, see [SECURITY.md](SECURITY.md#update-check-opt-in).

## 6. Security

- The server listens on this PC only and rejects requests with a foreign `Host` or `Origin` header. The local connection
  is plain HTTP; it does not leave the PC.
- By default every program on this PC that can reach the port can use the tools. Set `PTC_XAE_MCP_TOKEN` to require a
  bearer token, especially on a PC with several users. The status page `/health` answers without the token and shows
  version, log paths and a summary of the access policy.
- The app adds no encryption to ADS. When a route is added, TwinCAT receives the credentials for it without encryption.
  Use controller networks you trust. For an HMI server use `https`; its certificate is checked unless the call
  switches that off.

The full security model is described in [SECURITY.md](SECURITY.md).

## 7. Your consent and your control

The app shares data only with clients that connect to it, and nothing connects until you or your administrator set up a
client. The installer does not configure any client. By connecting a client you decide that it may read what the tools
return. **The default settings allow all tools, and reading is never confirmed one call at a time.** You can limit this:

- *Settings…* → access level `read`, `engineer` or `runtime`, and lists of allowed or blocked controllers and variables
  for writing. These limit actions and writing; they do not hide data from reading.
- Human confirmation for actions on controllers (default: for systems other than this PC).
- The tool profile limits which tools a client is offered. It is not an access control.
- The update check needs your opt-in or your click.

If you handle personal data of other people with the app, for example HMI user names, you are responsible for having the
right to do so and to pass it to the client you use.

## 8. When you contact us

If you write to us or open an issue on GitHub, we receive what you send and use it to answer you and to fix the problem.
Issues and discussions on GitHub are public. Remove customer names, source code and network details from logs before you
send them. You can ask us at the address above what we hold about you from such contact and ask us to delete it.

## 9. Changes

This policy lives at <https://github.com/Pneutronic/ptc-xae-mcp/blob/master/PRIVACY.md>. The address stays the same, and
every earlier version can be read in the history of the file. A change in how the app handles data is described here and
in [CHANGELOG.md](CHANGELOG.md).

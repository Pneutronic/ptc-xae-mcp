# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow
[Semantic Versioning](https://semver.org/). Release notes with the full list
of pull requests are on the GitHub Releases page.

Versions up to 2.1.0 were developed in earlier repositories; their issue and
pull-request numbers refer to those.

## [Unreleased]

## [5.0.0] - 2027-01-02

### Changed
- The MCP SDK is now version 2.5.0, and the server also answers clients on MCP protocol revision 2026-07-28. Such a client has no session; the human confirmation reaches it as a multi round-trip request: the call ends with the question and the client repeats it with the answer. An answer counts once, only for the call it was asked for and only for 180 s, else the request goes through the Approvals tab as before. Clients that open with `initialize` keep their session and are asked as before.
- Every tool call now sends a progress notification each 15 s while it runs, not only the builds, when the client sent a progress token. Claude Code on revision 2026-07-28 gives up on a call that stays silent for 60 s.
- A client without a session is counted in the window and in `/health` by its name and version, and it hears that the tool list changed over `subscriptions/listen`.

### Fixed
- `twincat_xae_dialogs` no longer lists undocked tool and document windows as dialogs, and `twincat_xae_dialog_answer` cannot press their buttons. While a real dialog was open they were even reported as blocking. In the 32-bit XAE the same goes for the border shadows of its windows. Modal and non-modal dialogs and message boxes without an owner are listed as before.
- With an undocked document window in front, the tools that find the XAE window without the Automation Interface took that window for the main window.

## [4.14.0] - 2026-12-30

Fixes #178, #180, #181, #182.

### Added
- Forcing digital I/O channels for a guided I/O check (#182): `twincat_io_force_request` proposes a channel list and waits for the answer (`approved`, `denied`, `expired`), `twincat_io_force_set` forces one channel of it, `twincat_io_force_release` ends one or all forces, `twincat_io_force_list` shows the forces and the remaining time, `twincat_io_watch` waits for a channel to change. A person releases exactly this list for 10 minutes in the window; no tool can, also with the human confirmation off. TwinSAFE and FSoE channels, channels linked to anything but a PLC, drives, analog boxes and unknown types are locked. One output at a time unless the release names more; a force ends after at most 60 s, with the window and with the host. Every force is recorded on disk first and read back in the XAE and over ADS, its release too; one that cannot be ended is shown in red and blocks new forces. An output that no running PLC writes goes back to its value before the force.

### Changed
- `twincat_save_project` compares the source file of every PLC object written by this server with the text the XAE holds. A file that still has the old text is an `[Error]` naming it. A `File.SaveAll` that fails while changes are unsaved is reported instead of ignored (#179).
- `twincat_ethercat_scan_compare` returns `assignmentAmbiguous`: true when another box of the same product could be the missing or extra one (#180).

### Fixed
- The MCP server no longer stops when a client ends its session while idle sessions are pruned. The window stayed open, but port 5010 was dead until a restart. If the server ever stops by itself, the window now says so.
- The path of an independent PLC project (`_Config\PLC\*.xti`) is resolved against the folder of the `.xti`. Since 4.13.0 the library tools failed on such projects with "which does not exist" (#178).
- `twincat_ethercat_scan_compare`: a missing station is reported as one block instead of being mixed with the terminals of the next station, and the E-bus coupler of a CX is recognised when the scan names it `EK1200` without a suffix (#180).
- EtherCAT master and slave reads over ADS no longer send a loopback NetId from the project to the local router when the target is remote: the target's prefix is used. If `twincat_ethercat_read_identities` gets no answer, it names the local NetId in the project as the likely cause (#181).

## [4.13.0] - 2026-12-29

Fixes #166, #167, #168, #169, #170, #171, #172, #173, #174, #175.

### Added
- New tool `twincat_add_tmc_file`: adds an existing `.tmc` file to the project's type system (`AdditionalTmcFile`), with the GUIDs and events of its event classes unchanged. A file outside the project folder is copied next to the `.tsproj`; GUID and name collisions are refused before anything is written (#174).
- New tool `twincat_plc_exclude_from_build` reads or sets `ExcludeFromBuild` on a PLC object, and `twincat_plc_create` takes `excludeFromBuild`. `expectSymbols` names an excluded object as the reason, and a task call to an excluded PROGRAM is refused (#175).

### Changed
- `twincat_start_scope_record` and `twincat_stop_scope_record`, scope export and save, removing a scope project, logout, add route and restart runtime report success only when the effect was read back, and say so when it could not be confirmed (#169).

### Fixed
- `twincat_plc_project_create`, `_add_existing`, `_import` and `twincat_plc_instance_from_tmc` refuse on a stand-alone PLC solution (`.tspproj`, also the one generated around a bare `.plcproj`) instead of calling the XAE. After a failed call the result names a folder that may have stayed behind (#166).
- Event classes: create, update and take-over read back the type just written, so a class named like its function block no longer fails with "reads back without events". A failed read-back no longer claims that nothing was saved. Same-named event classes and `.tmc` types are told apart (#167).
- `twincat_task_configure` brings the PLC project's task object (`.TcTTO`) in line with a new cycle time. Before, it kept the old value; at the next open the XAE then dropped the link of the task reference, the task showed as `kind=other` and the PLC did not build. The XAE takes the value over only together with a priority change, so the priority is set to a free value and back. The tool and `twincat_plc_task_create` warn when the values still differ; a skipped context step and task references without a readable `LinkedTask` are reported, with the way to repair them (#168).
- `twincat_start_scope_record` returns the XAE's reason as `[Error]` instead of "Recording started", and refuses a measurement project that holds a recorded `.svdx`, with the hint to run Extract Configuration (#169).
- Library tools find the `.plcproj` through the project path stored in the solution, so PLC projects added in place outside the solution folder work, with and without `plcProjectName` (#170).
- A PLC build is judged by the compile information of the project that was built. Solution builds, `twincat_release_check`, the boot-project proof and the persistent snapshot also see PLC projects outside the solution folder (#171).
- `twincat_open_license_manager_and_request_trial` retries bringing the XAE to the foreground, names a Windows refusal first with what to do, and waits for a busy XAE after a project reload (#172).
- `twincat_link_variables` names the next step when a PLC instance has no process-image nodes, and its description gives the path form of a PLC variable. A build warns about `AT %I*`/`%Q*` variables without process-image nodes (#173).
- `twincat_solution_create` starts the 64-bit XAE when it is installed; it could start the 32-bit one, which does not match the project it creates.

## [4.12.1] - 2026-12-23

Fixes #163, #164.

### Added
- `twincat_plcopen_export` and `twincat_plcopen_import` take `plcProjectName`; the result names the PLC project when the solution has several (#164).

### Fixed
- `twincat_plcopen_import`: `Replace` and `Rename` were swapped (the type library numbers them 1 and 2). `Replace` therefore left the existing objects alone, created `<Name>_1` copies in the project root and reported them as replaced; `Rename` imported over the existing objects. `Replace` now replaces an object in the folder it is in. A `<Name>_1` copy that was not asked for is an `[Error]` that names it, and so is a `Rename` that made no copy (#163).
- `twincat_plcopen_import` with `conflictMode=None` refuses a file with existing objects before the logout and names them, instead of handing it to the XAE (#163).
- `twincat_plcopen_export` writes the folders of the objects into the file (the XAE leaves them out), so an import creates new objects in the same folders and not in the project root. An object the XAE exported without content (an empty `data` element, seen for a PROPERTY) is reported as `[Error]`; the import refuses such a file with the object's name. A failed export keeps an existing file (#163).
- `twincat_plc_search` and `twincat_plc_list` cover every PLC project of the solution, not only the first. The search result names the PLC projects searched when there are several, and a `pathPrefix` that is in no PLC project or does not exist is an `[Error]` instead of "0 elements searched". `twincat_locate_step` reads ENUM labels from the PLC project of the POU (#164).

## [4.12.0] - 2026-12-22

Fixes #159, #160, #161.

### Added
- New tool `twincat_plc_ams_port`: reads or sets the AMS port of a PLC project's instance, reads it back and saves. The XAE takes any value without an error (70000 is stored as 4464, a port another PLC or a task has is accepted), so a value outside 1..65535 and a port in use are refused before anything is written. `twincat_plc_project_create`, `_add_existing` and `_import` name the port the XAE assigned (#159).
- New tool `twincat_plc_project_remove`: removes a PLC project from the open solution and keeps its files on disk (the XAE's "Remove"). The result names the `.plcproj` that stays, the instance file (`.xti`) the XAE deletes with the project, and the instance settings that are lost (#160).
- New tool `twincat_event_class_take_over`: takes event classes that exist only in a PLC project's `ExternalTypes.tmc` over into the `.tsproj` type system, with GUID and content unchanged; the entry in `ExternalTypes.tmc` stays as the pin. A `guid` parameter on `twincat_event_class_create` would not do: the XAE's `CreateType` returns without an error for a GUID it already knows and changes nothing (#161).

## [4.11.2] - 2026-12-21

Fixes #154, #155.

### Fixed
- `twincat_build_plc`, `twincat_rebuild_plc`, `twincat_build_solution` and `twincat_rebuild_solution` no longer run the build again when the XAE answers "busy" while the result is read afterwards (Output window, build status, compile artifact). That busy used to reach the retry around the whole call, which replayed Clean and Build: seen live, one PLC rebuild ran about 20 times in a row, took a minute instead of seconds, and the Error List of the last run lacked the compiler's pragma warning. Each read now waits for the XAE on its own; when the XAE stays busy, the call reports it as blocked instead of building again.
- `twincat_set_device_disabled` names the XAE's Simulation Mode of the device when the saved project has it on (`SimulationMode="true"`): enabling then answers `[Warn]` instead of a plain "enabled", disabling adds a note. Disabled does not change that switch, and the Automation Interface cannot read or write it, so it is read from the saved `.tsproj` / `.xti` (#154).
- `twincat_activate_config` refuses, with nothing activated, when the project's target is no longer the one `twincat_set_target` set in this session (the XAE can put it back on the local system, e.g. after its prompt "Update NetIds of I/O devices"). The result names the target, and warns when the target changed during the activation (#155).
- `twincat_broadcast_search` waits out a busy XAE while it switches the target back after the search, and reports a target it could not restore. A busy there used to replay the search, which then took the local NetId for the original one and left the target on the local system (#155).

## [4.11.1] - 2026-12-20

Fixes #147, #148, #149.

### Fixed
- `twincat_read_event_logger` returned empty `events` and `activeAlarms` next to a correct `loggedCount` and `activeAlarmCount`: the entries of the EventLogger's collections were read by a late-bound `Item[i]`, which does not bind to their indexer, and every failure was swallowed. The collections are now enumerated, with the typed indexer as fallback. A count with not one readable entry is reported as `[Error]` instead of an empty list (#149).
- `twincat_open_project` finds the instance file of a further PLC project in the `_Config` folder named after its `.xti` (`_Config\PLC\PLC_Test.xti` → `_Config\PLC_Test\PLC_Test Instance.xti`) and no longer refuses the solution as missing a reference (#148).
- `twincat_activate_config(autoConfirmRestart=true)`: when `StartRestartTwinCAT()` fails with `E_UNEXPECTED` right after `ActivateConfiguration()` and the target still reads Run (no restart began), it is called once more after 3 s; the result says so. A target that already left Run is not restarted a second time. A failure message names the call that failed (`ActivateConfiguration()` or `StartRestartTwinCAT()`) (#147).

## [4.11.0] - 2026-12-18

Fixes #131, #135–#141, #143.

### Added
- New tool `twincat_plc_boot_autostart`: reads or sets "Autostart Boot Project" of one PLC project (`ITcPlcProject.BootProjectAutostart`), reads it back and saves. Without it a PLC stays in STOP after every activation (#135).
- `twincat_login` takes `plcProjectName`: logs in to exactly that PLC project through its own online settings instead of the XAE's active PLC project, and reads the result from that project's `LoggedIn` (#135). New parameter `updateBootProject` for the download confirmation; `adsPort` defaults to the port of the named PLC.
- `twincat_set_library_version` takes `indirectPlaceholder=true` to pin a placeholder that a referenced library brings along, without creating a direct reference (`<PlaceholderResolution>` in the `.plcproj`, read back). `twincat_list_library_references` lists these pins (`indirectPins` in JSON) (#136).
- `twincat_configure_ethercat_slave` takes `allowRemoval` (#139).
- New tool `twincat_safety_project_add_existing`: adds an existing TwinCAT Safety project (`.splcproj`) to the open solution, as COPY, MOVE or IN_PLACE (the Automation Interface's `CreateChild` on the SAFETY node). Refuses a name or project file already in the solution and a non-empty target folder; reads the new project back from the SAFETY node and from the saved `.tsproj`.
- New tool `twincat_safety_target_system`: reads the target system of a safety project from its `TargetSystemConfig.xml` (type, linked I/O device, FSoE address, AmsNetId). With `targetType` and/or `ioDevice` it sets them on the project's "Target System" property page of the TwinSAFE editor and in the editor's own device dialog, saves and reads the file back (type and the ObjectId of the I/O device). When the project was linked to another device the editor asks whether to delete that device's process image; `previousProcessImage` (KEEP or DELETE) answers it, without it such a change is refused before anything is touched.
- New tool `twincat_safety_alias_device_io`: reads which physical I/O item a hardware alias device is linked to (the `.sds` ObjectId, resolved to its I/O tree path) and links it to another one through the alias device's editor (Linking tab and its "physical channel" dialog); the `.sds` is read back and its ObjectId compared with that of the I/O item. Standard alias devices are refused.
- None of the three computes a checksum, verifies, downloads or activates the safety project: the TwinSAFE editor writes the files, and a person runs "Verify Complete Safety Project" afterwards.

### Fixed
- `twincat_add_scope_channel`: the read-back of a freshly created acquisition is retried for up to 3 s; the first call no longer fails with `read back '<unreadable>'` although the value landed (#141).
- `twincat_activate_config`: on `E_ACCESSDENIED` the target's system service is read first; an unreachable target is reported as such (with `twincat_umr_start` and the instance name for a User Mode Runtime that is not started) instead of "not running as administrator" (#131).
- `twincat_configure_ethercat_slave`: ConsumeXml replaces the PDO list of a box. An XML that names PDOs but leaves existing ones out is refused before anything is written, and PDOs that are gone after a write are listed (#139).
- `twincat_link_variables`: on `TSM_E_ITEMNOTFOUND` the message names the deepest part of the path that resolves and its children (PDO and slot-module names from the device XML where the tree lists none), with a hint for devices with slot modules such as the EP6228 (#138).
- `twincat_apply_schema` is all-or-nothing for the EtherCAT tree (#143). Every `vInfo` is checked against the installed ESI before the XAE is touched; a `vInfo` no ESI resolves (a placeholder such as `unknown`) is refused with the list of those nodes and nothing is created. If the run fails after it started building the tree (a box, the solution build with its compile errors, linking, export, cancellation), it removes exactly the nodes it created, never one that was there before, reports them and proves by read-back that the master has the children it had before; when the build had saved the new nodes, the restored tree is saved too. A retry no longer fails on a master that is not empty.
- A generated solution around a stand-alone PLC project (`.tspproj`) carries the platform the project is saved for; without it the XAE opened it on `TwinCAT OS (ARMV7-A)`.

### Changed
- The descriptions of `twincat_set_library_version`, `twincat_add_library_reference` and `twincat_remove_library_reference` say that the call saves the solution (Save All) and that `twincat_close_project(saveFirst=false)` does not undo it (#137).
- A dialog that a tool opened itself and is filling in is no longer reported as an XAE dialog that holds the call (no `[Blocked]` answer while it works in it).

## [4.10.0] - 2026-12-14

### Added
- New tool `twincat_realtime_settings`: reads the real-time settings (SYSTEM > Real-Time): every real-time CPU with its base time and load limit, plus the base times the XAE offers.
- New tool `twincat_set_base_time`: sets the real-time base time of a real-time CPU (`.tsproj` `<Cpu BaseTime>`). Only the values the XAE 3.1.4026 offers are taken (0.05, 0.0625, 0.1, 0.125, 0.2, 0.25, 0.3333, 0.5 and 1 ms; the XAE itself also takes 0, which is refused here). Refused while a task's cycle time is not a whole multiple of the new base time; logs out, reads back and saves.
- New tool `twincat_plc_refresh_contexts`: makes the XAE re-read the task contexts (cycle time, priority) of PLC instances by disabling and enabling the instance again through the XAE's own XML interface; nothing is written into the Contexts list, links stay. An already disabled instance is left alone; one that cannot be enabled again is reported.

### Fixed
- `twincat_task_configure` now also sets a new cycle time in the task context of every PLC instance that calls the task (`.tsproj`/`.xti` `Contexts/Context/CycleTime`, in ns). The XAE 3.1.4026 updates the priority there but not the cycle time, and a PLC build refreshed it only when the TMC content changed (not an up-to-date build, a rebuild or reopening the solution), so the project kept the old value. The instance is now disabled and enabled again so that the XAE reads the context from the task itself (`twincat_plc_refresh_contexts`); only when the read-back still shows the old value, the complete context list is written with only that value changed (a partial one strips the context), read back element for element, and put back with a `[Warn]` when the XAE does not take it.

### Changed
- `twincat_task_configure` warns after a new cycle time when it is not a whole multiple of the base time.

## [4.9.0] - 2026-12-10

### Added
- New tool `twincat_safety_run_commands`: creates function blocks and assigns variables in a TwinSAFE group through the command line of the graphical group editor, so the editor itself builds the logic and writes the group file. A script is a list of statements ending with `;`: `<type> <instance> <network>` (for example `safeEstop FBEStop1 Network1`) and `<fb>-><port> = <variable>`. The script is checked against the saved group first (network, free instance name, port, port still free), runs as one editor transaction (all statements or none; a refused statement is named), is saved by the editor and read back from the file statement by statement. Connections between blocks and block parameters stay with the editor.
- New tool `twincat_safety_link_variables`: links variables of a TwinSAFE group to alias-device inputs and outputs through the editor's own mapping dialog, one link per line (`<variable> <- <alias device> | <io>` for an input, `<variable> -> <alias device> | <io>` for an output). Checks first that the variable and the alias device exist and that the variable has nothing on that side yet; presses OK only when the dialog shows exactly the one IO as selected; a failed link drops all links of the call. The editor saves and every link is read back from the group file (variable, side, SDSID). Alias devices are not created.
- Both tools save a group that does not validate yet (variables not linked or not used so far): the editor's question "There were validation errors, continue save?" is answered with Yes and the result carries a `[Warn]` line.

## [4.8.0] - 2026-12-09

Fixes #125 and #126.

### Added
- New tool `twincat_safety_rename_alias_device`: renames a standard alias device of the TwinCAT Safety project (for example the defaults `Standard In Var 1` …). The XAE renames the `.sds` item like F2 in the Solution Explorer, so the TwinSAFE editor updates the `.splcproj` entry and its project checksum; the SDSID and the `.sds` content stay. Checks the device and the new name first and reads the files back after; hardware alias devices are refused.

### Fixed
- The safety tools (`twincat_safety_list`, `twincat_safety_read_io_map`, `twincat_safety_read_program`, `twincat_safety_add_alias_device`) find a TwinSAFE project that the XAE 4026 writes inline into the `.tsproj` (`<Safety><Project PrjFilePath="…">`, no `.xti`). Before, they answered "No TwinCAT Safety project".
- The safety tools decode the MSBuild escaping the XAE writes into `.splcproj` include paths (`%28`/`%29` for parentheses): an alias device such as `Box 1 (EL1918).sds` is read instead of being reported as a missing file, which also kept `twincat_safety_add_alias_device` from reloading. Paths the server writes are escaped the same way (#126).
- `twincat_get_error_list` and the build, check-all-objects and release-check results take the severity the XAE Error List itself shows. After a TwinSAFE Verify every row carries the same `ErrorLevel`, so Safety errors were reported as warnings and a check with `minLevel='error'` saw none. The list is now read once per severity with only that filter on, and the user's filters are restored afterwards; rows hidden by the window's filters (for example all messages) are no longer left out (#125).

### Documentation
- README, SECURITY.md, CONTRIBUTING.md, `src/README.md` and the integration guide brought up to date: winget is no longer offered as an install path (releases are distributed through GitHub Releases), TwinCAT 3.1.4024.22 is listed next to 4026 as tested, the file-path checks name the current tools, the integration guide is in English and uses `/health`, the double-click start and the current Claude Code installation, and references to issue numbers of the earlier repositories are gone.

## [4.7.0] - 2026-12-08

Fixes #93, #99, #115, #116, #117, #118, #119, #120, #121 and #122.

### Added
- New tool `twincat_read_coe_object`: reads a CoE object of an EtherCAT slave live over ADS, sub-index by sub-index, with sizes and types from the ESI (for example the TwinSAFE logic terminal state and diagnosis objects 0xF188 to 0xF193). Read-only (#117).
- New tool `twincat_rename_io_node`: renames an I/O tree node below TIID (EtherCAT device, box or terminal), verifies the new path resolves and the old one is gone, and saves (#116).
- `twincat_read_ads_variable`, `twincat_read_ads_variables_batch` and `twincat_write_ads_variable` handle one-dimensional arrays of primitive types (BOOL, BYTE..LWORD, SINT..LINT, REAL, LREAL, TIME, TOD, DATE, DT, LTIME) as JSON arrays (#119).

### Changed
- `twincat_write_ads_variable` reads the value back a second time after 250 ms and reports a value the PLC overwrites in its next cycle as not landed (#121).
- `twincat_plc_move` recreates the empty folders of a re-imported POU (the PLCopen export leaves them out) and says that the Get/Set accessors of its PROPERTYs get new Ids with the import; the result no longer claims that all GUIDs are unchanged (#115).
- The build, rebuild and check-all-objects tools send a progress notification every 15 s so a client with a fixed idle timeout keeps waiting; the first build of a new PLC project on TwinCAT 3.1.4024 can take over 5 minutes (#99).

### Fixed
- `twincat_plc_check_all_objects` goes ahead when the XAE rejects the Error List clear (seen right after `twincat_open_project` on 3.1.4024) and the list can still be read: the entries from before are left out of the result and the result says so (#93).
- `twincat_hmi_check_bindings` checks domain-prefixed server symbols (`ADS.PLC1.MAIN.bStart`) against the mapped symbols; an unmapped one is a warning (the live view would show E_SCHEMA_UNKNOWN_DEFINITION). Before, every reference that started with a server domain was skipped (#122).
- `twincat_ethercat_scan_compare` no longer reports the E-bus coupler of a CX (EK1200-5xxx) as an extra box, and removes the `_Config/IO/PtcScanTmp_*` folder the XAE leaves behind for the temporary scan device (#118).
- `twincat_safety_*` find a Safety project that is nested in the .tsproj (`<Safety><Project File="X.xti"/>`), not only a top-level `.splcproj` of the solution (#120).

## [4.6.3] - 2026-12-06

Fixes #94 and #109–#113 from the retest of 4.6.2 against TwinCAT 3.1.4024.22.

### Fixed
- `twincat_save_project` after `twincat_plc_rename`: the editor of an action, method or other member reports its
  document as `<file>;<member>`. The save now reads the timestamp of that file and compares its content, so such a
  document no longer stays `[Error] Save did NOT reach the disk` when the file already holds the XAE's state (#94).
- `twincat_plc_delete` closes an open editor of the object before the delete. A left-over editor blocked every later
  save with "bufferAdapter is not a VsTextDocData". When the XAE throws during the delete but the object is gone, the
  read-back decides: the result is a success and names the XAE's error (#109).
- `twincat_open_project` held by XAE dialogs (e.g. one Safety notice per TwinSAFE project of a newer version) says how
  to go on: answer the dialogs, then check with `twincat_get_active_project`. For a project saved for a 64-bit target
  it names `twincat_set_target` with `TwinCAT RT (x64)`, because the platform switch did not run (#110).
- `twincat_get_status` names every PLC of the solution (`| PLC: A, B`), not only the first (#111).
- The Safety error "Fehler beim Erstellen oder Laden des Safety Projekts …" (OK only, e.g. an alias device type the
  installed TwinSAFE or ESI files do not know) is no longer known-destructive, so `twincat_xae_dialog_answer` can
  close it (#112).
- `twincat_get_status` probes again when the last probe found no project while an XAE is running (at most every
  15 s). A probe that ran into an XAE dialog no longer leaves "Project: Not available" until the next open (#113).

## [4.6.2] - 2026-12-04

Fixes #94–#98 from the test against TwinCAT 3.1.4024.22.

### Fixed
- `twincat_save_project` after `twincat_plc_rename`: a document the XAE reports saved whose file was not rewritten
  counts as saved when its declaration and implementation equal the XAE's object ("already on disk"). A file that
  differs, or cannot be compared, stays `[Error] Save did NOT reach the disk` (#94).
- `twincat_open_project` on a `.tsproj` without `.sln` no longer rewrites the generated solution while the XAE may
  hold its own version of it (e.g. after the x64 switch). That raised "the solution file was changed outside the
  environment" on the next open. It is written when missing, when it names another project or when it lacks the
  platform the `.tsproj` is saved for (#95).
- `twincat_release_check` reads only the static-analysis report of the open solution: the report file name carries a
  short hash of the solution path, so another copy of the project (same name, other folder) no longer counts (#96).
  Reports of earlier versions are not found any more; run `twincat_plc_static_analysis` once.
- The Safety notice that a `.splcproj` was created with a newer version (OK only) is no longer known-destructive, so
  `twincat_xae_dialog_answer` can press OK. After an open, setting the x64 platform is tried a second time when the
  first attempt did not land; if it still does not, the result names `twincat_set_target` (#97).
- `twincat_get_status` lists a PLC added with `twincat_plc_project_add_existing`, `_create`, `_import` or
  `twincat_plc_instance_from_tmc`: these refresh the status like `twincat_open_project` (#98).
- The live test of `twincat_release_check` also ignores the XAE's `<solution>.~u` user file and the `.suo`, and names
  the files that changed (#104).

## [4.6.1] - 2026-12-04

Fixes #103 and #104 from the live test of the dependency updates (#74, #75).

### Fixed
- `twincat_xae_dialogs` and `twincat_xae_dialog_answer` see an ownerless message box of the XAE, such as its
  assertion box ("Assertionsfehler: … Ignorieren=Fortsetzen"). Such a box on top was taken for the XAE main window
  and skipped; the main window is now the first visible ownerless window that is not a message box (#103).
- When a call was answered `[Blocked]` by a dialog that is no longer open, `twincat_xae_dialogs` says so: the call
  then waits for the XAE itself, and `twincat_force_close_xae` frees the lock if it does not return (#103).
- The live test of `twincat_release_check` ignores the XAE's `.vs` folder, whose file index is written at any time
  (#104).

### Changed
- Dependencies: `Beckhoff.TwinCAT.Ads` 7.0.453, `ModelContextProtocol` 1.4.2, `Microsoft.Data.Sqlite.Core` 9.0.23
  (#75), `actions/setup-dotnet` 6.1.0 (#74).

## [4.6.0] - 2026-12-04

Tested against TwinCAT 3.1.4024.22 as well as 4026. Fixes #80–#83: a new tool for an empty solution, the 64-bit
platform on the first open, the fixture script. Fixes #90–#92 from the test against 4024.22. Adds a tool for the
diagnosis history of EtherCAT slaves (#100).

### Added
- `twincat_solution_create` creates a new solution with one empty TwinCAT project from the installed project
  template, like File > New > TwinCAT Project. It launches the XAE if none runs and works on 4024 and 4026 (#81).
- `twincat_read_diag_history` (read-only, online over ADS) reads the Diagnosis History (CoE `0x10F3`) of an EtherCAT
  slave, as the XAE's Diag History tab shows it: newest message first, type, text ID, time, parameters and the
  message text from the ESI. It reads through the EtherCAT master while the runtime runs: no PLC code, no login, no
  stop, nothing is acknowledged. The summary names the oldest error read, the first fault of a TwinSAFE terminal.
  Only some terminals have `0x10F3` (mostly TwinSAFE and complex terminals); for a slave whose ESI lacks it the tool
  refuses before any ADS read (#100).

### Changed
- `twincat_open_project` sets `TwinCAT RT (x64)` when the XAE opens a project saved for a 64-bit target
  (`Target64Bit="true"`) with `TwinCAT RT (x86)`. That happens on the first open without a `.suo`, and a save
  then drops `Target64Bit` from the `.tsproj`. The result says so; if the platform does not change, the warning
  stays (#83).
- `tests/Fixtures/create_fixture.py` uses only the MCP server, no longer pywin32. It runs with the `mcp` 1.x and
  2.x client, uses the current `twincat_link_variables` parameters and finds the PLC project node on 4024 and
  4026 (#80).

### Fixed
- The `twincat_plc_rename` note for `updateReferences=false` names 4024.22 as well: the XAE renames the callers
  there too (#82).
- `twincat_plc_static_analysis` without a SARIF export (below 3.1.4026.20) runs Check all objects first and refuses
  on compile errors. On 4024 the analysis does not compile by itself, so an empty Error List read as "clean" and
  `twincat_release_check` turned green for a project with compile errors (#90).
- `twincat_solution_create` creates a new `destDir` itself; the 4024 XAE does not. When the XAE fails, the
  half-created solution is closed without saving and what the attempt wrote is removed, so the call can be
  repeated (#91).
- `twincat_plc_project_create` finds the 4024 templates (`<install dir>\Components\Plc\PlcTemplates` and
  `…\PlcTemplate`); the install dir is also read from the registry's `TwinCAT3\3.1` subkey. A failed create removes
  the project folder it left behind, and for a `.plcproj` path as template it names the template names to use
  instead (#92).

## [4.5.1] - 2026-12-03

Fixes findings of a test against TwinCAT 3.1.4024.22 (#79, #83–#88).

### Changed
- `twincat_locate_step` resolves ENUM step labels (`Axis_Step.HW_READY:`) by the member's value, read from the
  ENUM's DUT in the PLC project (#87).
- `twincat_plc_static_analysis` saves the result of its Error-List fallback (XAE without `ExportToSarif`, below
  3.1.4026.20) as a SARIF report, so `twincat_release_check` can judge static analysis there too (#79).
- `twincat_open_project` warns when a referenced project file path is longer than 259 characters (#84).

### Fixed
- `twincat_plc_static_analysis` reports an `[Error]` instead of "no findings — clean" when the Error List holds
  compile errors after the run, i.e. when the analysis cannot have run (#85).
- A build of a `.tsproj` opened without `.sln` no longer reports "failed" for want of a compile artifact:
  `*.compileinfo`, the boot application and the sources are searched next to the project, not in the generated
  solution's temp folder (#86). The same applies to `twincat_release_check`.
- The solution generated for a `.tsproj` selects the platform the project is saved for (`Target64Bit="true"` →
  `TwinCAT RT (x64)`), and `platformWarning` / the open result warn when the active platform does not fit
  `Target64Bit`, also with the target offline (#83).
- The XAE notice "At least one project file missing!" with only an OK button is no longer classified
  `known-destructive`, so `twincat_xae_dialog_answer` may close it (#84).
- `twincat_get_status` and the log name a PLC that is not called "PLC" (#88).

## [4.5.0] - 2026-12-01

`twincat_write_ads_variable` writes input-mapped symbols (`AT %I*`) for simulation (#71). Fixes a false failure of
`twincat_install_library` (#69) and makes `amsNetId="project"` follow an unsaved `twincat_set_target` (#70).

### Changed
- `twincat_write_ads_variable` writes input-mapped symbols (`AT %I*`) instead of refusing them (#71). The value
  holds in simulation, when the input is unlinked or its device/terminal is disabled; the result then carries a
  `note`. A linked input on active I/O is overwritten by the next I/O cycle, and a read-back that catches it says so.

### Fixed
- `twincat_install_library` no longer reports a failure when the repository stores the file under a versioned
  extension such as `.compiled-library-ge33` (#69); the read-back now finds that byte-identical copy.
- `amsNetId="project"` follows an unsaved `twincat_set_target`: the target is asked of the XAE first, the `.tsproj`
  on disk is only the fallback (#70). `twincat_plc_start` / `twincat_plc_stop` document `"project"`, and a call
  without `amsNetId` that fails on the local system names the project target and how to address it. The local
  system stays the default, so a NetId-less call is never redirected to a plant.

## [4.4.0] - 2026-11-29

New toolset `motion`: write and read TwinCAT Motion Designer projects without the XAE. `twincat_variant_set_item`
sets the Simulation Mode of an NC axis or I/O device per variant (#50).

### Added
- TwinCAT Motion Designer (TE5910) projects, new toolset `motion`, without the XAE: `twincat_motion_design_create`
  writes one servo axis as a `.tnzip` from given values (belt, spindle or rotary load case, horizontal or vertical,
  profile out-dwell-back-dwell, gearbox ratio, process force, motor, drive with accessories such as AX5805, DC link of
  an EL72 / AX5000 / AX8000 with extra modules such as AX8620); `twincat_motion_design_read` summarises a `.tnzip`,
  `.tcmdproj` or `config.xml` without its contact data. No sizing and no product selection in the tools.

### Fixed
- `twincat_variant_set_item` sets the Simulation Mode per variant instead of refusing it on XAE 3.1.4026 (#50). It
  is the XAE's context-menu "Simulation Mode" of an NC axis with a real drive or of an I/O device such as the
  EtherCAT master. The mode is not in the item's XML; the tool turns on the item's variant flag for it
  (`PvSimulation`) and writes the value per variant into the project's variant items, where the XAE keeps it.
  The new parameter `simulation` replaces `axisSimulation` (still accepted with the same meaning), and the result
  lists `simulation` per variant instead of `axisSimulation`. Items without a Simulation Mode, such as an NC task or
  an axis with the simulation encoder, are refused before any change.

## [4.3.2] - 2026-11-27

`twincat_open_project` opens a bare `.plcproj` (a library repository), a project-wide `twincat_plc_search` no longer
crashes the XAE at an interface property, and `twincat_plc_edit_entries` no longer doubles a `//` comment.

### Added
- `twincat_open_project` opens a bare `.plcproj`, e.g. a library repository without a TwinCAT project around it.
  The XAE loads a PLC project only inside a TwinCAT project, so the server generates a stand-alone PLC project
  (`.tspproj`) and a solution under `%TEMP%\ptc-xae-mcp\solutions\` that point at the `.plcproj` where it is. Its
  sources are edited and saved in place; the build output (`_Boot`) goes next to the generated files. Until now the
  library had to be edited through a host solution in the same repository.

### Fixed
- File paths of other tools (`declarationFile`, `filePath`, `outputPath`, …) may lie in the directory and git
  repository of a project file opened on its own (`.tsproj`, `.tspproj`, `.hmiproj`, `.plcproj`). Until now its
  generated solution under `%TEMP%` made them "outside every allowed directory". The library tools find the
  `.plcproj` of such a project too.
- `twincat_plc_edit_entries`: a `comment` passed with its own markers (`// x`, `(* x *)`, `/* x */`) is written
  once. Until now `// x` became `// // x`; a comment of only markers removes the comment.
- `twincat_open_project` refuses, before it starts or asks the XAE, to open a project in a TcXaeShell that has no
  TwinCAT integration (the shell does not register the TwinCAT project type). Until now a TwinCAT 4026 project went
  to a 64-bit shell installed without it: the XAE showed the `.tsproj` as unsupported, stopped at a "review project
  changes" dialog and opened no System Manager. The answer names the shell and the next step, and suggests the other
  shell (`host=32`/`host=64`) when that one has the integration.
- `twincat_doctor` lists the installed TcXaeShells and warns about one without the TwinCAT integration.
- `twincat_plc_search` no longer crashes TcXaeShell when it reaches a PROPERTY of an INTERFACE (#66). Reading the
  declaration of the property's Get/Set accessor killed the XAE (unhandled C++ exception, `0xe06d7363`), and unsaved
  changes were lost. Interface accessors have no text of their own: the search passes over them, and
  `twincat_plc_read`, `twincat_plc_write`, `twincat_plc_replace_text` and `twincat_plc_list_entries` /
  `twincat_plc_edit_entries` refuse them with `[Error]` before touching the XAE. A member read now asks only for the
  sections its kind has (no implementation of an interface property or method).

## [4.3.1] - 2026-11-25

A close that hangs answers instead of holding the XAE for good, an open with a short path no longer refuses its own
solution, and the Settings dialog is split into tabs.

### Changed
- *Settings…* is split into three tabs: **General** (theme, language, window position, update check), **MCP access**
  (tool profile, access level, human confirmation, NetId and symbol lists) and **Server** (the read-only environment
  settings). The OK/Cancel bar stays at the bottom, so the buttons are visible on a small screen or at a high display
  scale; a tab scrolls when its content does not fit. The human confirmation sits right under the access level, above
  the rarely used lists.

### Fixed
- `twincat_close_project` no longer hangs for good: a close that neither returns within 180 s nor shows an XAE dialog
  answers `[Error] … the XAE looks hung` with `twincat_force_close_xae` as the next step. Until now the call never
  answered and held the operation lock, so every later call failed with "An operation is already in progress". The
  lock stays held until the hung call really returns (ending the XAE does that); later calls and
  `twincat_xae_dialogs` now name the hung call and the way out.
- `twincat_open_project`: an `E_UNEXPECTED` (0x8000FFFF) error names `twincat_force_close_xae`; seen live after a
  close that hung, when every open failed until the XAE was ended.
- `twincat_open_project` with an 8.3 short path (e.g. `C:\Users\SOMEUS~1\…` under `%TEMP%`) while no XAE ran: the XAE
  started with that solution, reported it under its long path, and the open answered `[Error] A solution is already
  open` for its own solution. Solution paths are now compared with short names expanded, also for the warning about a
  solution opened with missing references.

## [4.3.0] - 2026-11-25

Working without questions: the human confirmation "off" now also covers the HMI write popup. The platform of the
project is reported and checked before an activation, NC scope channels work, and `expectSymbols` plus four HMI
authoring tools are fixed (#61).

### Added
- `twincat_get_active_project` reports the active solution platform and the target: `targetPlatform`, `targetNetId`
  and, when they cannot fit (ARM for a User Mode Runtime), `platformWarning`. `twincat_open_project` and
  `twincat_activate_config` name them in their result too (#58).

### Changed
- The human confirmation **off** (*Settings… → MCP access*, or `PTC_XAE_MCP_CONFIRM=off`) now also skips the HMI write
  popup. Until now every HMI write asked, whatever the setting said. The stricter of window and environment still wins,
  so `PTC_XAE_MCP_CONFIRM=remote` or `all` keeps the popup. A write without the popup is listed in the Approvals tab as
  *not asked (confirmation off)*, and its tool result says `notAskedConfirmOff`. With `remote`, `all` or no setting,
  every HMI write is asked as before (#62).
- `twincat_activate_config` refuses a platform that cannot fit the target (ARM or an unknown platform for a User Mode
  Runtime) with `[Error]` before anything is written, instead of failing later with `Error loading boot project`
  (AdsError 1804). `TwinCAT RT (x64)` on a User Mode Runtime and ARM on the local PC only warn; a remote device is
  not judged (#58).
- `twincat_add_scope_channel` creates and checks the DataPool acquisition before the chart, axis group and channel, so a
  failure no longer leaves a half-made channel. NC symbols (tree path `TINC^…`, port 501) get a plain ADS acquisition
  under the symbol name. A `sampleTimeMs` without `sampleMode` now means `Fixed Sampletime` and says so; it used to fail
  with a hint (#59).

### Fixed
- `twincat_build_plc` / `twincat_build_solution` (`expectSymbols`): a library data type is found as
  `<Namespace>.<Type>` too. The .tmc keeps the namespace in an attribute (`<Name Namespace="MyLib">ST_Button</Name>`);
  the bare name keeps working, a wrong namespace is still reported missing.
- `twincat_hmi_check_bindings`: a `%f%` body that is an expression (`'Max: ' + %i%LimitMax%/i%`,
  `%ctrl%Header::Height%/ctrl% + 50`) is no longer reported as a missing project function, and the `fn` of a
  `ControlApiFunction` trigger action (a method of the target control, e.g. `open`) is not checked against the
  project's functions. Symbols inside such expressions are still checked.
- `twincat_hmi_describe_controls` / `twincat_hmi_place_control`: packages restored into `<projectDir>\Packages`
  (the `.sln` lies in the project folder) are found; this used to report every package as "not restored".
- `twincat_hmi_write_file` / `twincat_hmi_apply_bundle`: a write keeps the line endings of the file on disk when it uses
  one kind only (all CRLF or all LF), so a source with LF line endings no longer converts a CRLF file. A file with mixed line
  endings takes the source's line endings, so it can be normalised; for such a file a line-ending-only difference is a
  change, not "Nothing to do".
- `twincat_hmi_delete_item` removes the deleted item's entry (e.g. under `content`) from `Properties/tchmiconfig.json`.
  TE2000's DeleteChild left it there, and Save All did not remove it; the tool now makes TE2000 save its config,
  which recomputes those lists from the project items, and lists the entry in `removedConfigEntries`. An entry that
  survives this is reported with a `[Warning]` and in `staleConfigEntries`.

### Known limits
- The Scope tree cannot be cleaned up through the Automation Interface on TE130x 4026.22: `ProjectItem.Delete()` and
  `Remove()` return without error and change nothing. There is therefore no tool to remove a scope channel; use the
  Scope editor, or `twincat_remove_scope_project` and create the project again (#59).

## [4.2.1] - 2026-11-22

The host window, its dialogs, the confirmation texts and the prompts come in ten languages (English, German, French, Italian, Spanish, Brazilian Portuguese, Dutch, Polish, Turkish,
Simplified Chinese); the installer comes in 13.

### Added
- Host language: *Settings… → Language* (applied when you press OK) or the environment variable
  `PTC_XAE_MCP_LANGUAGE` (`en`, `de`, `fr`, `it`, `es`, `pt`, `nl`, `pl`, `tr`, `zh`). Without a choice the language of the installer wizard, then the
  Windows display language, then English decides. A value the app has no texts for is skipped and named in the settings
  list. Texts of a language that no native speaker has checked yet are marked *translation not yet reviewed* in the
  language list. Tool results, error messages, tool names and tool descriptions stay English on purpose.
- The six prompts (`plc-change`, `commission-ethercat`, `diagnose-runtime`, `run-tcunit`, `scope-measure`, `doctor`) in the nine other languages; a prompt without a text in the chosen language is shown in English.
- The installer wizard in English, German, French, Italian, Spanish, Brazilian Portuguese, Dutch, Polish, Turkish,
  Czech, Russian, Japanese and Korean (Inno Setup's own language files). The language of the wizard is left for the app
  (`HKLM\SOFTWARE\Pneutronic\ptc-xae-mcp`, value `InstallLanguage`) as its language for the first start; a reinstall in
  another language removes the uninstall shortcut of the old one.

### Changed
- The text of the desktop-shortcut task in the installer now comes from Inno Setup's own wording in every language
  (German: "Desktop-Symbol erstellen" instead of "Desktop-Verknüpfung erstellen").
- The status chips, the Approvals tab and the confirmation dialogs follow the language at once when the setting is saved;
  a dialog that is already open keeps its language until it is opened again.

## [4.2.0] - 2026-11-22

Hardware setup of a machine: real-time and I/O tasks, a Profinet device, the EtherCAT scan compared with the
configuration, and project variants. The installer now speaks English and German.

### Added
- `twincat_task_list` lists every real-time task under SYSTEM > Tasks and the NC tasks SAF/SVB with kind (plc, io, nc,
  other), process image, priority, cycle time, AMS port, auto start and disabled flag (#48).
- `twincat_task_configure` changes priority, cycle time, AMS port and/or the disabled flag of one task, the NC SAF/SVB
  tasks included. Collisions with another task's priority or AMS port are refused before anything changes; every value
  is read back (#48).
- `twincat_io_task_create` creates a task with process image for I/O devices, e.g. with AMS port 301. The XAE gives a
  new image task priority 1; the tool writes the requested or next free priority right away (#48).
- `twincat_profinet_device_add` creates a Profinet device (RT) on an EL6631-0010: the I/O device bound to the terminal
  and its Profinet box from the newest EL6631 GSDML file, with a selectable DAP (#49).
- `twincat_profinet_list_modules` and `twincat_profinet_module_add` list the modules a Profinet device's DAP offers and
  place one in a slot (#49).
- `twincat_io_device_sync_task` reads or sets the sync task of an I/O device such as the Profinet device and warns when
  no task has the AMS port it points to (the cause of "target port not found" at activation). The setting is not
  reachable through ConsumeXml, so the device is exported, changed and imported again with its links reconnected (#49).
- `twincat_ethercat_scan_compare` runs the XAE Scan on an EtherCAT master in config mode, without an activated
  configuration, and compares the real network with the configured boxes by position and identity (vendor, product
  code, revision): identical, or per box `missing`, `extra`, `different_product`, `different_revision`. A box inserted
  or pulled in the middle is one difference, not one per box behind it. The scan runs on a temporary device on the same
  adapter that is removed again, also after an error; the project is left unchanged and nothing is saved (#47).
- `twincat_variant_create` and `twincat_variant_delete` create and delete project variants (optionally as a member
  of an existing variant group). The variant list is read back after the write and a write that does not land is
  rolled back; the active variant cannot be deleted.
- `twincat_variant_set_item` sets `disabled` and/or the NC axis simulation flag of a tree item for one variant:
  it turns the item's variant-dependent flag on, switches to the variant, writes and reads back, switches back to
  the original variant (also after an error) and saves. The result lists the value in every variant.
  `axisSimulation` is refused before any change when the XAE does not expose the axis simulation flag; XAE 3.1.4026
  does not (it is not part of the axis XML, and the variant-dependent parameter flag does not make the axis type
  per variant) (#50).

### Changed
- `twincat_plc_task_create` now also refuses a priority used by an NC task (SAF/SVB under TINC).
- The installer is available in English and German. The wizard follows the language of Windows (English is the
  fallback), `/LANG=english` or `/LANG=german` forces one; the shortcut names and the desktop-icon task are
  translated too (#56).

## [4.1.0] - 2026-11-19

HMI authoring and TF2000: check pages offline and in a headless live view, place controls, check group rights, diagnose
and publish to a TF2000 server. Tested in the 32-bit and the 64-bit XAE and against a licensed TF2000 server.

### Added
- `twincat_hmi_list_components` indexes an HMI project from its saved files: views, contents, user controls with their
  parameters (propertyName, markup attribute, type, required, default), functions with arguments, languages, themes, and
  which page uses which user control, content or function.
- `twincat_hmi_check_bindings` checks every symbol expression of the pages (`%s%`, `%i%`, `%pp%`, `%ctrl%`, `%f%` and
  trigger functions, `%l%`), user-control hosts (target exists, required parameters set, bindings only on bindable
  parameters), region targets and duplicate control ids. Findings carry file, line(s), severity and a "did you mean".
- `twincat_hmi_list_localization` lists the localized texts per language with missing, undefined and unused keys;
  `twincat_hmi_set_localized_texts` sets or removes texts in existing languages with one confirmation.
- `twincat_hmi_place_user_control` puts a project user control on a view or content (`TcHmiUserControlHost`, parameters
  by name, objects and arrays as JSON), or replaces the host with the same id.
- `twincat_hmi_scaffold_symbol_view` generates a content with one row per field of a server symbol (checkbox, numeric
  input, textbox or read-only textblocks; two-way bindings for inputs). The shape comes from the symbol's current value
  or from a sample; `dryRun` writes nothing.
- `twincat_hmi_check_liveview` loads the live view in a headless Chromium (Edge, Chrome or a Playwright download) and
  reports exceptions, console and network errors, whether a view appears and the rendered controls; optionally another
  view, a PNG screenshot and a JavaScript expression evaluated in the page.
- `twincat_hmi_describe_controls` lists the controls of the project's HMI packages (from each control's
  `Description.json`: type, container or not, design size) or one control's attributes along its base chain (attribute,
  propertyName, type, bindable, read-only).
- `twincat_hmi_place_control` places any of these controls on a page, into the root or a container control, or
  replaces a control of the same type. Attributes are checked against the control's description (unknown with a "did
  you mean", read-only, layout, bindings on non-bindable ones); a region whose target content is missing is noted.
- `twincat_hmi_check_access` checks, from the saved server configuration, whether the user groups may read every server
  symbol the pages bind and write every symbol a page writes (TwoWay binding, state symbol, WriteToSymbol action). The
  engineering server grants local clients everything, so missing rights otherwise show only on the TF2000 runtime.
  Also reports REQUIREAUTH of the published server, groups without users and users without a password. With `endpoint`
  (and a login) the rights come live from a running TF2000 server instead of the project's files.
- `twincat_hmi_server_diagnostics` talks to an HMI server (TF2000 runtime or the engineering server) through its
  WebSocket API: version, license state with used clients/targets, extensions, outdated symbols, sessions, event counts,
  active and unconfirmed alarms, newest events. Login with a user and the name of an environment variable holding the
  password; a self-signed certificate only on request. Repeated events are grouped in the summary; a user without
  rights is told what is not readable instead of seeing extensions "not running".
- `twincat_hmi_scaffold_symbol_view` turns an array of structs into a datagrid (one column per simple field, edits
  written back to the symbol) instead of skipping it.
- `twincat_hmi_publish` publishes the HMI project to a TF2000 server with a publish profile saved in the XAE (target,
  user and password, which the XAE keeps encrypted — the Automation Interface does not take a plain password). It reads
  the target before and after and reports success only when the target then names this project. No publish callback is
  passed: the XAE keeps it and calls it on later builds, which hung the XAE once the MCP host had restarted; success is
  proven by the target's "Publish finished" event instead. A popup asks first. The XAE rewrites
  `Properties/tchmipublish.config.json` during a publish; the tool restores it afterwards.
- `twincat_hmi_list_project_datatypes` lists the project datatypes of an HMI project (`Properties/tchmi.project.Schema.json`):
  kind, namespace and its source (attached TMC file or ADS runtime), `$ref` targets, dangling `$ref`s left behind after
  a type was deleted, and how `tchmi.project.Schema.tpl.json` differs.
- `twincat_hmi_create_project_datatype` creates the project datatype for a PLC STRUCT or ENUM of an attached TMC file
  (TE2000 "Create new project datatype → based on a remote type"), including enum fields, nested structs and arrays
  (`<PLC>.ARRAY_1..n_OF-<Type>` with `startOffset`), and asks the HMI server to refresh its project definitions. Refuses
  a type that already exists, also under another name; identical sub-types are reused.
- `twincat_hmi_switch_mapping_to_plc` moves mappings from the engineering-only `TMC` domain to an ADS runtime (TE2000
  "Switch Mapping to PLC"): same mapped name, domain ADS, internal path re-rooted at the runtime. Each mapping is read
  through the server afterwards; one the runtime does not know gets its old entry back.

### Fixed
- Without TwinCAT HMI Engineering (TE2000), `twincat_login` and other tools that have nothing to do with the HMI failed
  with "Could not load file or assembly 'TcHmiAutomation'" (#43). A cached lambda of the HMI code shared a
  compiler-generated class with the lambdas of every other tool, so the first of them loaded the HMI assembly. The HMI
  code now has its own class: without TE2000 only the `twincat_hmi_*` tools refuse, with "TE2000 is not installed".
- `twincat_set_library_version` on a placeholder wrote `Tc2_Standard, 3.3.3.0 (Beckhoff Automation GmbH), * (Beckhoff
  Automation GmbH)` into the `.plcproj`, and the next build failed (#46). `SetEffectiveResolution` takes placeholder,
  library, version and distributor as four arguments; it got the whole resolution string as the library name. The
  tool now passes the four parts and reads the version back: a version that did not take effect is an `[Error]`.
- `twincat_add_ethercat_box` and `twincat_apply_schema` could not add a box of another vendor than Beckhoff ("Invalid
  item sub type", #52): the XAE refuses such a box by its ESI Type. `twincat_list_ethercat_box_catalog` now lists
  these boxes as `V<vendorId>_P<productCode>_R<revision>` (8 hex digits each), which the XAE accepts, and a bare
  third-party Type is translated to that form through the local ESI files.
- With a client that declines a confirmation request without showing it, `twincat_activate_config`,
  `twincat_set_system_mode` and the other confirmed actions answered "Declined by the human" although nobody had seen a
  question (#51). A refusal faster than 1 s is no longer taken as a human's "No": the request goes to the Approvals
  tab of the server window, where a human releases it.
- `twincat_create_nc_task` with the name `NC-Task SAF` created `NC-Task SAF SAF`: the XAE appends ` SAF` itself (#53).
  A trailing ` SAF` or ` SVB` is now removed and reported, and the description says so.
- `twincat_umr_start` started a second process for a Usermode Runtime instance that was already running when another
  process (another server, `Start.bat`, a service) had started it. It now asks the instance's NetId over ADS (port 10000,
  1 s timeout) first and refuses the start when it answers.
- `twincat_hmi_enable_runtime_tmc` failed on an ADS runtime that never had a `TMC` object (the server refuses a write
  to a leaf below a missing object). The tool now writes the object as a whole in that case.
- `twincat_hmi_write_symbol` no longer reports a write to a server configuration symbol (`ADS.Config::…`,
  `TcHmiSrv.Config::…`) as "through to the PLC" (`writesToPlc` is now false).
- `twincat_hmi_read_symbols` explains `HMI_ADS_E_USING_TMC` as TMC mode (types and mappings, no values) instead of
  "PLC presumably unreachable".
- The JSON answers of the HMI tools keep quotes, `<`, `>` and umlauts readable instead of JSON unicode escapes.

### Changed
- The server-side TMC route (`twincat_hmi_enable_runtime_tmc` / `_disable_runtime_tmc`) is verified on a live HMI
  engineering server (TE2000 14.17.22.1, server 24.0.7.0): offline mappings get their final `ADS.<runtime>.*` names
  and read from the PLC after switching back, without re-mapping. `twincat_hmi_map_symbol` points at this route when
  it refuses the `TMC` domain.

## [4.0.0] - 2026-11-16

Breaking change: `twincat_apply_schema` no longer creates a GVL; see the migration table below.

### Breaking
- **`twincat_apply_schema` no longer creates a GVL.** The central GVL (`twincat.gvlName`, one `AT %I*/%Q*` variable per
  IO point) is removed; an IO point names the PLC member it links to instead. Component-based PLC code declares its IO
  as `AT %I*/%Q*` members inside the component FBs (often directly instantiated library FBs, also arrays of them), and
  a caller had to skip the GVL and link every member by hand with `twincat_link_variables`.

  | Removed | Use instead |
  |---|---|
  | schema `twincat.gvlName`, `twincat.overwriteExistingGvl` and the tool parameter `overwriteExistingGvl` | declare the `AT %I*/%Q*` variables in the component and set `ioPoints[].symbol` to the member's full instance path |
  | a schema that still carries one of the two fields | `twincat_validate_schema` and the apply run report an `[Error]` naming the field and this migration; nothing is ignored silently |
  | `ioPoints[].varName` as the PLC variable name (it was the GVL member) | `varName` is an optional label for log, report and CSV; default: the `symbol`, else `<terminalName> Ch<channel>` |
  | the duplicate-`varName` check | a duplicate `symbol` is an error (two points would link the same variable) |
  | CSV export first column `varName` | `symbol;varName;direction;type;terminal;channel;group;description;plcPath;ioPath` |

### Added
- **Symbol lists for variable writes in the access policy.** `policy.json` (`adsWriteAllow`, `adsWriteDeny`), the
  environment (`PTC_XAE_MCP_ADS_WRITE_ALLOW`, `PTC_XAE_MCP_ADS_WRITE_DENY`) and *Settings…* take glob patterns on the
  full symbol path (`MAIN.stTest.*`, `GVL_Param.r*`; case ignored). With an allowed list `twincat_write_ads_variable`,
  `twincat_hmi_write_symbol` (ADS domain, by its PLC path) and `twincat_write_init_symbol` write only matching
  symbols; a denied pattern wins. `twincat_persistent_snapshot_restore` is refused as a whole, naming the symbols,
  when one symbol it would write does not match (use `include` to narrow it). An empty allowed list allows nothing;
  without lists everything is allowed as before. Merging two sources intersects the allowed lists and unites the denied
  lists. No tool can read or change them; `twincat_get_status` shows them.
- **A human confirms actions with effect on a target system.** Before `twincat_activate_config`,
  `twincat_restart_runtime`, `twincat_set_system_mode`, `twincat_plc_stop`, `twincat_activate_boot_project` (not a dry
  run), `twincat_umr_set_mode`, `twincat_plc_start`, `twincat_login` (not `login_without_change`),
  `twincat_write_ads_variable` and `twincat_add_route` the server asks a person, not the agent: through MCP
  elicitation (tool, target and arguments in the client's own window), or, for a client that cannot be asked, a
  `[Confirm]` answer with a `confirmationToken` that a human releases with a *Release* button in the *Approvals* tab
  (bound to tool, arguments and target; valid 180 s; works once). `PTC_XAE_MCP_CONFIRM` / `confirm` in `policy.json` /
  *Settings…*: `remote` (default: only systems other than this machine and its User Mode Runtimes — local work and the
  live suite are not asked), `all` (also activate, restart, stop and mode switches on this machine), `off`; the stricter
  of window and environment applies. A call the access policy refuses is not asked about. `twincat_doctor` and
  `twincat_get_client_info` report the mode and whether the client can be asked in-band. The existing `confirm`,
  `autoConfirmRestart` and `autoConfirmLogin` parameters still answer XAE dialogs and are no consent. Snapshot restores
  and HMI writes keep their confirmation popup in the window and are not asked twice.
- **`requestKey` and receipts: a request runs once.** Every tool a human is asked about, and
  `twincat_persistent_snapshot_restore`, take an optional `requestKey` (UUID). The same key with the same arguments
  and target never runs twice: a repeat returns the stored result plus a note, a request still running answers
  `[Receipt] running`, and a request the host never saw finish (restart, cancel, a call held by an XAE dialog) answers
  `[Warn] outcome_unknown` with the live ADS state of the target and is never retried by itself (use a new key). The same
  key with other arguments is an `[Error]`; a refusal that did nothing (access policy, a confirmation request, a busy
  host) leaves the key free. Receipts go to `%LOCALAPPDATA%\ptc-xae-mcp\receipts.jsonl`, append-only, kept 7 days; no
  tool can read or write the file. New tool **`twincat_receipt_get(requestKey)`** (read-only, toolset `meta`). Without a
  key nothing changes. The built-in workflow prompts recommend a key for activation.
- **`ioPoints[].symbol`** (optional): the full PLC instance path of an `AT %I*/%Q*` variable, e.g.
  `MAIN.fbCyl.LimitSwitchWorkingPosition` or `MAIN.aCyl[1].bOut`. Grammar: identifiers separated by `.`, each
  optionally followed by index groups of signed integers — `[1]`, `[0]`, `[-1]`, `[2,3]`, `[2][3]`,
  `MAIN.aStation[2].aCyl[1].fbValve.bOut`. Not accepted: `^`, blanks (`[2, 1]` does not resolve in the process image, write
  `[2,1]`), `[01]`, `[]`, constants or expressions as an index, ranges.
- **Linking is exact.** A point with a symbol links to `<instance>^<task> Inputs|Outputs^<symbol>`, an input point only
  in the input folders and an output point only in the output folders. An array element is a flat name of the process
  image (`MAIN.aCyl[1].bIn`), so `aCyl[1]` never reaches `aCyl[10]` or `aCyl[1].bIn2`. Nothing found names the folders
  tried and says to build the PLC (`twincat_build_plc`) and apply again; the same symbol in two tasks is an
  ambiguity error and nothing is linked. A member of a STRUCT-typed `AT` variable (`MAIN.fbX.stIn.bB`, with
  `stIn AT %I* : ST_In`) is a child node of the variable in the process image; when the flat name is not there, the
  symbol is looked up that way (`…^MAIN.fbX.stIn^bB`), still exactly.
- **A point without `symbol` only builds the hardware** and is counted as `notLinked` in the result (information, not a
  failure), so a schema can build the EtherCAT tree first and link later. The PLC build before linking runs only when
  linking is enabled and at least one point has a symbol.
- **Signal testbench: four read-only ADS tools that watch live values by notification, not polling.**
  `twincat_ads_wait_until` waits until up to 8 conditions (`<symbol> == != < <= > >= <value>`, or `<symbol> changed`)
  hold, all or any, for at most 300 s. `twincat_ads_expect` checks a window: `stable` (no value changes), `within` (the
  conditions hold inside the window) or `never` (they do not); a violation ends it at once and is named in
  `firstViolation`; a runtime that stops during the window is an error, not a pass. `twincat_ads_record` records 1 to 32
  scalar symbols for at most 120 s and answers min/max/time-weighted mean, edge counts, pulse widths, periods and change
  intervals, with the runtime's own time stamps (exact to a task cycle) and a CSV of every change (default
  `%TEMP%\ptc-xae-mcp\rec`, older than 7 days removed). `twincat_ads_snapshot_compare` compares any symbols (structs and
  arrays leaf by leaf, input-mapped variables included) with a snapshot file or an inline baseline, with a tolerance, or
  captures them to a file readable by `twincat_persistent_snapshot_compare`. The limits are fixed in code and refused with
  their value when exceeded. None of them writes to the PLC. The long calls hold the dispatcher lock only while the
  notifications are registered.
- **Two workflow tools replace the chains an agent assembled from four to six single tools** (toolset `build`).
  **`twincat_deploy`** runs, in a fixed order, the build (the PLC project, or the whole solution with `buildSolution`),
  `expectSymbols`, a check of the project's target, `twincat_activate_config` with a restart of TwinCAT into the new
  configuration, a check over ADS that the target's system reads Run, a check that the PLC runtime reads Run (put into Run
  over ADS when it does not, unless `startPlc=false`) and, with `lifeSign` conditions (those of `twincat_ads_wait_until`),
  a wait for a sign of life. The first step that fails ends the run and nothing after it starts: a build with errors is never
  activated, and an activation that cannot be shown to have taken effect is never followed by a PLC start. The answer is a
  step table `{ step, ok, durationMs, message }` (a failure: `[Error] twincat_deploy stopped at step '…'` and the same JSON
  with `notRun`). The human confirmation and the request key apply to the call as a whole (class *always*, a runtime action
  on the project's target): a human is asked once, not per step, and a retry with the same `requestKey` answers from the
  receipt. A failure before the activation says that nothing was done on the target, so its key stays free.
  **`twincat_release_check`** (read-only) answers one traffic light per technical finding before a hand-over: Error List
  against the newest PLC source, Check all objects, the last static-analysis report, libraries installed and pinned,
  required licenses against the target, boot project (files), PLC runtime state, open XAE dialogs. It never builds, saves or
  starts anything; what it cannot read without doing so (Check all objects and a new static analysis compile and save) is
  `unknown`, never green, and names the tool that would show it. `overall` is the worst item (red, then unknown, then yellow).

### Fixed
- **Analog channels can be linked by `apply_schema`** — an analog terminal names its channel after the PDO
  (EL3174: `AI Standard Channel 1^Value`), not `Channel 1`, and channel variables are not listed as tree children, so
  the point was unresolved even with `ioLeaf`. An `ioLeaf` that is a tree path is now looked up exactly before any
  channel-name candidate: relative to the terminal (`"ioLeaf": "AI Standard Channel 1^Value"`) or absolute from
  `TIID^`. A path that does not exist is an error naming it, never a guess; a plain name keeps its old role.
- **Analog channels are found without `ioLeaf`.** When a terminal has no `Channel N` node, `apply_schema` reads the
  terminal's PDO list: the PDO of the channel (from the selected PDO assignment, else the active PDO named
  `… Channel N`, so channel 1 never hits channel 10) and in it the one entry whose bit width fits the point's `type`
  (`INT` on an EL3174 → `AI Standard Channel 1^Value`, on an EL4004 output → `AO Outputs Channel 1^Analog output`).
  No entry or several (a `BOOL` on an analog input: eight status bits) is an error listing the entries as ready
  `ioLeaf` values (`AI Standard Channel 1^Status^Error`); a plain `ioLeaf` name (`Error`) picks that entry. The built
  path is confirmed in the tree; excluded alternative PDOs (`AI Compact Channel 1`) are never used. Digital terminals
  keep their `Channel N^Input` path.
- **`twincat_build_plc(expectSymbols)` keeps `PRG.aGrid[2,1].bOut` as one name** — the list was split at every comma,
  also inside the brackets of a multi-dimensional index.

## [3.2.2] - 2026-11-16

### Changed
- **Shorter tool descriptions.** tools/list costs about 30 % fewer tokens: about 45 000 instead of 65 000 for all
  tools, about 26 000 instead of 35 000 for the `core` profile; the HMI tools are halved (about 5 200 instead of
  10 700). The descriptions keep what a caller needs
  (purpose, preconditions, side effects, confirmations, limits, which tool to use instead, parameter formats) and
  drop COM interface names, history and repetition. Every first sentence fits in 80 characters, so clients that
  list only the first sentence (Hermes Agent) show it whole. Tool names, parameters and defaults are unchanged.
- **Leaner input schemas.** An optional parameter is listed without the `"null"` type and the `default: null` the
  SDK generates; a parameter that `required` does not name is optional anyway. Arguments bind as before.

### Fixed
- **Hermes Agent sees tool descriptions** (#40) — Hermes lists MCP tools in a tool-search catalog of about 4000
  tokens. With all 202 tools only the names fit, so the model saw no descriptions and no parameters until it called
  `tool_describe`. Hermes (client name containing "hermes") now gets the `core` profile, whose 108 tools are listed
  with the first sentence of their description. The README explains the Hermes settings for more toolsets.

## [3.2.1] - 2026-11-13

### Fixed
- **Visualization texts after reopening the project** — `twincat_visu_apply` and `twincat_visu_edit_elements` wrote
  the text-list id "0" for every text. The XAE gives texts their own ids only in memory and saves a taken-over file
  with the ids it was given, so after the project was opened again every element showed the text of id 0. The tools
  now write the ids themselves on every write: a text the global text list already has keeps that id, a new text gets
  a free id above every id of the project, the same text shares one id. Rewriting a page (e.g. with an unchanged
  `interface`) repairs one written by an earlier version. Checked on 4026.22: page rewritten, project saved, closed and
  opened again, texts correct online. The tools do not write the global text list; the XAE adds the row for a new text
  under the id from the file when it takes the page over.

## [3.2.0] - 2026-11-12

### Added
- **PLC visualizations (.TcVIS): read, create, change** — four new tools in the PLC toolset. The content of a
  visualization is not reachable through the Automation Interface, so the tools read and write its file and let the
  XAE import it.
  - `twincat_visu_list_element_types`: the element types and properties the tools understand (needs no XAE).
  - `twincat_visu_read`: a visualization as JSON — interface (`VAR_IN_OUT`), extent, revision, whether the tools may
    write it, and every element with id, type, position, size, text and text variable, colours, toggle-colour,
    colour, invisible, movement and rotation variables, tap and toggle variables, a Frame's referenced visualization
    and parameters, and its other input actions.
    An element the tools do not support appears with type and id as `supported: false`.
  - `twincat_visu_apply`: create a visualization or replace its whole page from JSON (Rectangle, RoundedRectangle,
    Ellipse, Line, Label, TextField, Button, Frame; `copyFrom` copies an element of these types).
  - `twincat_visu_edit_elements`: add, update, remove or copy single elements and replace the interface; every other
    element, also one the tools do not support, stays byte for byte as it was. A Polygon is read only.
  - Properties per type, each seen working in the integrated visualization on a running PLC (static and with the
    variable switched): simple shapes (rectangle, rounded rectangle, ellipse) — position and size, text and text
    variable, frame and fill colour, alarm frame and fill colour with `toggleColorVariable`, `invisibleVariable`,
    `fillColorVariable`/`frameColorVariable`/`textColorVariable` (a DWORD `16#AARRGGBB` expression such as
    `SEL(bOn, 16#FFC0C0C0, 16#FF00C000)`), `moveXVariable`/`moveYVariable` and `rotationVariable`; TextField — the same
    without movement and rotation; Button — text, text variable, `textColorVariable`, `invisibleVariable` and
    movement; Label — static text and `invisibleVariable`; Line — start and end point (`height` may be negative),
    `lineColor`, `invisibleVariable` and movement. A line is written with the point list the visualization draws it
    from.
  - Inputs for manual operation on Button and the simple shapes: `tapVariable` (TRUE while pressed) and
    `toggleVariable` (each click inverts it), written as the element's Tap/Toggle input configuration; a Button is
    drawn pressed while its variable is TRUE.
  - Frames: `{ "type": "Frame", …, "visualization": "<name>", "parameters": { "<VAR_IN_OUT>": "<expression>" } }`
    places another visualization of the project, e.g. one block visualization per component with the component's FB
    instance as parameter. The tools find the visualization in the project, read the `VAR_IN_OUT` variables of its
    interface (every one needs a value) and write the frame's reference list the way the XAE keeps it. Frames can be
    moved, resized, made invisible, given new parameters or another visualization, copied with their own parameters
    and removed.
  - Writing: `kind` (VISU) is checked against the node, the request and the file format are checked and the PLC
    project must have a visualization manager (the XAE adds one silently when a visualization appears without one;
    the tools refuse and name the `twincat_plc_create` call instead) — all before the automatic logout. Then the
    editor is closed, the object deleted and the file imported under the same name (object id kept; writing the
    project file in place raced the XAE's file watcher, and with the editor open it raised a blocking prompt), the
    project file is read back, the previous file is kept under `%LOCALAPPDATA%\ptc-xae-mcp\visu` and imported again
    when the XAE refuses the new one. `expectedRevision` refuses a write over a change made since the read.
  - Verified on TwinCAT 3.1.4026.22: files from 3.1.4024 and 3.1.4026 (TcPlcObject format 1.1.0.1) are written,
    others are only read. With a target visualization the PLC compiles the written pages without errors.
  - Not supported: creating, copying or changing a Polygon; frames that switch between several visualizations and
    frame parameters other than `VAR_IN_OUT`; input actions other than tap and toggle and their options; inputs on
    Label, TextField and Line; tooltips; deactivating inputs by variable; scaling and rotation of the interior; a Label's text
    variable, colours and movement, a TextField's movement and rotation, a Button's fill, frame and alarm colours and
    rotation (the visualization did not show them); bars, tables, trends and images (they are read and kept as they
    are).
- The neutral live-suite fixture has a visualization manager and a page `VISU_Fixture` (`create_fixture.py`).

## [3.1.0] - 2026-11-06

### Breaking
- **One paging convention for every list tool.** Parameters `limit` and `offset` (default 0). `limit` omitted = the
  tool's default page, `limit=0` = as many as the tool returns (its maximum), a larger `limit` is cut to the maximum;
  a negative `limit` or `offset` is refused before anything is read. JSON results carry `total`, `offset`,
  `returned`, `has_more` and `next_offset` (null on the last page) right before their item list; text results end
  with the line `Page: offset 0, returned 100 of 340; has_more true, next_offset 100`. Call again with
  `offset=next_offset` while `has_more` is true. The old parameter names are removed and refused by name with the
  valid parameters listed.

  | Tool | Old | New (default / maximum) |
  |---|---|---|
  | `twincat_list_ethercat_box_catalog` | `maxResults` (100, cap 1000); JSON `totalMatches`, `truncated` | `limit` (100 / 1000), `offset`; `total`, `has_more`, `next_offset` |
  | `twincat_read_event_logger` | `maxEvents` (0 = 100, no cap) | `limit` (100 / 1000), `offset` on the logged events, newest first; `total` is null while the logger holds more than was read; at most the newest 10000 are searched; `activeAlarms` stays complete; `loggedCount` = events read for this page |
  | `twincat_list_ads_symbols` | `limit` (500, cap 5000); JSON `count`, `truncated` | `limit` (500 / 5000), `offset`; `total` (null when the walk stopped at 100000 symbols) |
  | `twincat_persistent_snapshot_compare` | `limit` = cap per list | `limit` (200 / 5000), `offset`: one window over `differences`, `onlyInSnapshot`, `onlyOnPlc`, `typeMismatches`; `total` = the longest list; per-list sizes in `differenceCount`, `onlyInSnapshotCount`, `onlyOnPlcCount` and the new `typeMismatchCount` |
  | `twincat_hmi_list_mapped_symbols` | no paging; JSON `total` (all mapped), `count` (filtered) | `limit` (500 / 5000), `offset`; `total` = the filtered symbols, `mappedCount` = all mapped (was `total`); `count` removed |
  | `twincat_read_coe_dictionary` | everything; JSON `objectCount` | `indexFilter` stays, plus `limit` (100 / 1000), `offset`; `objectCount` replaced by `total` |
  | `twincat_plc_search`, `twincat_plc_static_analysis` | `limit` 1–1000 (0 refused), summary "Showing a–b; more with offset=n" | `limit` (100 / 1000; 0 = 1000), `offset`; the last line is the page footer |
  | `twincat_plc_list`, `twincat_get_error_list` | `limit` (0 = all), footer only when paged | unchanged |

  Not paged: `twincat_get_log` (`maxChars`) and `twincat_read_scope_file` (`maxPoints`, decimation).

### Added
- **A call held by an XAE dialog no longer hangs.** While a tool runs, the server looks every 0.5 s for an XAE dialog
  that blocks the XAE and asks something (a button other than Cancel; progress and wait windows do not count). When
  one stays for 3 s, the call answers `[Blocked] XAE dialog '<title>' (id …, <class>; buttons: …)` and names what to do:
  `twincat_xae_dialog_answer` or the XAE, and only a person for a known-destructive dialog. The XAE call itself keeps
  running; until it returns no other call starts, and each one is refused with `[Error]` naming the dialog and the next
  step (`twincat_xae_dialogs` and `twincat_xae_dialog_answer` still work). When the XAE call returns, its result is
  written to the activity log as `<tool> (late result)` and the next call can run. `twincat_xae_dialogs` names the call
  that waits for a dialog. Calls from the window's own buttons behave as before. `PTC_XAE_MCP_DIALOG_WATCH=off`
  switches this off (every call then waits for the XAE as before).
- `ptc_test_hold_xae_dialog` (only with `--diagnostics`): a test hook for the live suite that opens Tools > Options
  inside a COM call, so a call held by an XAE dialog can be tested.
- **EventLogger event classes** (#29). `twincat_event_class_create` creates an event class (name, display text, events
  with id, name, severity and text) in the TwinCAT type system and keeps it in the .tsproj (`PersistentType`, so it
  survives save and reopen although nothing references it); the PLC reaches its events as `TC_EVENTS.<class>.<event>`
  at once. `twincat_event_class_read` lists the event classes of the project (built-in ones on request) or shows one
  with its events and the PLC projects that pin it. `twincat_event_class_update` changes the display text and/or the
  complete event list with the GUID kept (DeleteType + CreateType, so the PLC follows at once); a class from a TMC
  file is refused, because a second definition with the same GUID is what makes the XAE report "A different data
  type … with same GUID exists already".
- `twincat_plc_add_global_data_type` (#29): "Add Global Data Type" for a data type of the project's type system — a
  STRUCT, ENUM, ALIAS or an event class kept in the .tsproj — into a PLC project, so a library saved from it carries
  the type (`externaltypes.auxiliary`); for an event class its users get `TC_EVENTS.<class>`. Every project data type
  it uses (struct members, enum and alias base types, nested) is taken along, so `ExternalTypes.tmc` is
  self-contained; built-in types are not copied, and a type from a library, a TMC file or a PLC is named in a warning
  instead. It writes what the XAE command writes — the types into `ExternalTypes.tmc` next to the .plcproj and the
  .plcproj entry — while the solution is saved, closed and reopened (the XAE has no automation call for it), and
  reads the `ExternalTypes.tmc` node of every pinned type back from the tree. Refused before anything changes: a
  built-in, library, TMC or PLC type, and a collision — the PLC project already has a DUT, POU or interface of the
  name of a type to pin, or `ExternalTypes.tmc` holds another type of that name or GUID. Pinning unchanged types again
  changes nothing. Updating a pinned event class writes the pin again: the type system drops it on the update, which
  left `ExternalTypes.tmc` empty; the other pins of the file are written back with it.
- **Tool profiles per client.** Every tool belongs to one toolset (`meta`, `project`, `build`, `plc`, `ads`,
  `runtime`, `license`, `io`, `hmi`, `scope`, `nc`, `safety`, `ibn`). A client sees the toolsets of its profile:
  `all`, or `core` (`meta`, `project`, `build`, `plc`, `ads`, `runtime`, about half the tools) for clients that cope
  badly with many tools. The profile is chosen by the client's self-reported name (Claude: `all`; Cursor, VS Code,
  Copilot, Windsurf: `core`; any other client: `all`), unless the window (Settings → Tool profile) or
  `PTC_XAE_MCP_TOOLSETS` (`all`, `core` or a list such as `plc,hmi`) sets one for every client. A call to a hidden
  tool is refused with `[Error]` naming its toolset. `twincat_get_client_info` and `/health` show the profile in force.
- **Access policy.** An access level — `read` (only tools that change nothing), `engineer` (also the project:
  PLC code, IO tree, mapping, libraries, build, save) or `runtime` (also target systems: activate, login, PLC
  start/stop, ADS writes, routes, target, system mode, User Mode Runtime, trial licenses) — plus blocked NetIds (no
  runtime action on them, reading stays allowed) and allowed NetIds (runtime actions only on them; `local` = this PC
  and its User Mode Runtimes). Set in the window (Settings, saved to `%LOCALAPPDATA%\ptc-xae-mcp\policy.json`) or
  with `PTC_XAE_MCP_ACCESS`, `PTC_XAE_MCP_BLOCKED_NETIDS`, `PTC_XAE_MCP_ALLOWED_NETIDS`; when both are set the
  stricter wins. No tool can change it, and the file tools cannot reach `policy.json`. It is checked before every
  tool call, also from the tool console; tools above the level are left out of the tool list, and connected clients
  are told to reload it when the window changes the policy. Emergency stops (`twincat_stop`, `twincat_shutdown`,
  `twincat_force_close_xae`, the IBN abort/disarm/release) are never blocked. Without any setting nothing changes
  (`runtime`, no lists). A restricted level is named in the window title; `twincat_get_status` shows the policy.
- `twincat_plc_list(limit, offset)` and `twincat_get_error_list(minLevel, limit, offset)`: page through a large
  project or a long Error List; the last line then gives `total`, `has_more` and `next_offset`. `minLevel` keeps only
  errors or errors and warnings. Without these arguments the output is unchanged.
- `twincat_plc_read(paths)`: reads up to 50 elements of one kind in a single call, each under a `=== <path> ===`
  line; an element that cannot be read is reported as its `[Error]` while the others are still read.

- **MCP prompts**: step-by-step workflows a user picks in the client (in Claude Code as a slash command):
  `plc-change` (find, read, change with revision, build with `expectSymbols`, check), `commission-ethercat`,
  `diagnose-runtime` (reads only), `run-tcunit`, `scope-measure`, `doctor`. A prompt about a toolset the client's
  profile hides is not listed.
- **MCP resources** to pull context into the chat without a tool call (in Claude Code with `@`):
  `ptc-xae://status`, `ptc-xae://plc/elements`, `ptc-xae://plc/element/{path}` (one element's text and revision,
  path URI-encoded), `ptc-xae://build/errors`, `ptc-xae://toolsets`. Each read goes through the matching tool, so
  the access policy, the single-operation lock and the activity log apply.

- `twincat_xae_dialogs` (read-only) lists the dialogs the XAE has open — id, title, texts, buttons, whether it
  blocks the XAE — and classifies each as `known-safe`, `unknown` or `known-destructive` (confirms an activation,
  restart, download, login, delete, safety or license action). `twincat_xae_dialog_answer(id, button)` presses a
  button and reports whether the dialog closed and whether another followed; it refuses a known-destructive dialog
  and a destructive button on any dialog — a person answers those in the XAE. Both use Win32 and UI Automation (so
  also the shell's WPF prompts such as "save changes?"), no COM, and answer while another call is blocked by the
  dialog (verified live with the reload prompt for a file changed on disk and with a "save changes?" prompt stacked
  on a Go To dialog).

### Changed
- The most frequent errors name the next step on a second line `Next: …`: no XAE, no solution open, a PLC path that
  does not exist (with how to find the real, localized path).
- `twincat_plc_read`: `path` and `kind` are no longer marked required in the schema (because of `paths`); a call
  without either path is refused as before.

### Fixed
- A failed `twincat_goto_line` / `twincat_show_step` no longer leaves the XAE modal. When the Go-To dialog did not
  lead to a confirmed cursor, the XAE could re-open the dialog after the verdict, and keys that reached the editor
  could open "Variable deklarieren"; both stayed open and blocked every later call (seen in a live run). For a few
  seconds after a failure every Go-To dialog is now cancelled and any other non-destructive dialog that blocks the
  XAE is closed with its Cancel button; the result names what was cancelled.

## [3.0.0] - 2026-11-06

### Breaking
- **Removed the tools the `twincat_plc_*` verbs replaced** (they answered with a deprecation notice since 2.4.0).
  An MCP client that still calls one gets "unknown tool":

  | Removed | Use instead |
  |---|---|
  | `twincat_list_pous`, `twincat_list_pou_members` | `twincat_plc_list` (`kind`, `parentPath`) |
  | `twincat_read_pou`, `twincat_read_gvl`, `twincat_read_pou_member` | `twincat_plc_read(path, kind)` |
  | `twincat_write_pou_body`, `twincat_write_gvl`, `twincat_write_pou_member` | `twincat_plc_write(path, kind, …)` |
  | `twincat_create_pou`, `twincat_create_dut`, `twincat_create_gvl`, `twincat_create_interface`, `twincat_add_pou_member` | `twincat_plc_create(kind, subtype, parentPath, name, …)` |
  | `twincat_delete_plc_object`, `twincat_rename_plc_object` | `twincat_plc_delete`, `twincat_plc_rename` |
  | `twincat_open_plc_object`, `twincat_close_plc_object` (diagnostics) | `twincat_open_object`, `twincat_close_object` |

- **Removed the parameter aliases** `v1`, `v2`, `offs1`, `offs2` of `twincat_link_variables` /
  `twincat_unlink_variables` (use `variable1TreePath`, `variable2TreePath`, `bitOffset1`, `bitOffset2`) and `netId`
  of `twincat_add_route` / `twincat_set_target` (use `amsNetId`, now required).
- **An argument a tool does not declare is refused** with `[Error]` and the tool's parameters, before the tool runs.
  It used to be dropped without a word. Names compare case-insensitively.

### Added
- `twincat_plc_check_all_objects` (#27): "Check all objects" of a PLC project compiles every object, also functions,
  FBs and GVLs no task's program reaches — `twincat_build_plc` compiles only what a task reaches, so an uncalled
  function with errors builds with 0 errors, and in a library project nothing is checked. Runs through the
  Automation Interface (`ITcPlcIECProject2.CheckAllObjects`) and leaves the XAE behind the user's work; clears the
  Error List first, runs the build preflights and lists the errors with file and line. Only an XAE without that call
  needs the XAE command, which selects the PLC project and brings the XAE to the front: `bringToFront=true`.
- `twincat_plc_search` (read-only): searches the declarations and implementations of every POU, member, INTERFACE,
  DUT and GVL instead of reading element by element — literal or regular expression, case-insensitive by default,
  `wholeWord`, `scope`, `pathPrefix`, `kind`, paged with `limit`/`offset`. Each hit names element, section, line and
  column as `twincat_plc_read` counts them, the element's revision and an excerpt. Graphical implementations are
  listed as skipped.
- `twincat_plc_replace_text`: replaces one exact piece of a declaration or implementation and leaves the rest
  byte-identical. Not found (with where it nearly matched), found several times (with the lines), a stale
  `expectedRevision`, a missing section or a graphical implementation are refused before the automatic logout; the
  result shows the changed lines and the new revision.
- `twincat_plc_move` (#31): moves a POU, INTERFACE, DUT or GVL into another folder of the same PLC project, or a
  METHOD, ACTION, PROPERTY or TRANSITION into a folder inside its POU/INTERFACE, keeping the object GUIDs. The
  element (for a member: its POU) is exported as PLCopen XML, placed in the target folder in the file's project
  structure, deleted and imported into the same PLC project — no clipboard, the XAE stays in the background. A wrong
  kind, a missing or non-folder target, the current folder, a name already in the target and a member target outside
  its POU are refused before the logout. The move is verified by read-back (new path, old path gone, unchanged text
  of the element and every member, unchanged object GUIDs); a failure after the delete re-imports the original into
  its old folder. The exports are kept under `%LOCALAPPDATA%\ptc-xae-mcp\move`.
- `twincat_plc_project_info` (#28): reads the Project Information of a PLC project (Title, Version, Company, Author,
  DefaultNamespace, Description, Released) and sets the fields that are given; a library needs the Title. Every set
  field is read back before the project is saved; a version that is not four numbers is refused before the write.
- `twincat_save_as_library` saves a compiled library (#30): an `outputPath` ending in `.compiled-library` goes
  through `ITcPlcIECProject6.SaveAsLibrary2`, `.library` stays the source library. New `encrypt` (compiled library
  only) and `overwrite`. The result reports the size of the file read back; a refusal for a missing Title names
  `twincat_plc_project_info`.
- `twincat_plc_task_create` (#32): a real-time task under TIRT with cycle time and priority, the PLC task reference
  linked to it and optionally the PROGRAM it calls. A name in use, a priority another task has, a cycle time that is
  not a positive multiple of 100 ns and an unknown PLC or PROGRAM are refused before anything changes; without
  `priority` the next free one is taken. Cycle time, priority and link are read back; a failed later step names
  what was already created.
- `twincat_library_signatures` (read-only): the public API of the referenced libraries — function blocks,
  functions, types and global lists with inputs, outputs and constants — as the XAE serialises it
  (`ITcPlcLibraryManager2.ProduceAllLibrarySignatures`), written to a file outside the project. `typeName` returns
  one type's signature inline, `library` narrows to one library, `plcProjectName` picks the PLC; referenced
  libraries missing from the export are named.
- `twincat_plc_static_analysis`: runs the PLC Static Analysis (TE1200) through the Automation Interface and reports
  the findings compactly — counts per level, the most frequent rules, and level, rule, file, line and message per
  finding (`minLevel`, `limit`/`offset`). Read from the SARIF export (TwinCAT 3.1.4026.20 or later, outside the
  project); an XAE that cannot export SARIF is answered from the Error List's SA entries with the reason.
- `twincat_doctor` (read-only, answers while another call holds the XAE): MCP version, TwinCAT System Service, local
  AMS NetId, TcXaeShell instances, a dialog blocking the XAE, the open solution and the allowed file-path roots, each
  with ok / warn / fail and the next step. Never starts an XAE or a runtime; an XAE that does not answer within 5 s
  is reported.
- `twincat_tcunit_results(junitPath)`: also writes the results as a JUnit XML file for a CI server.
- `twincat_plc_edit_entries(expectedRevision)`: refuses the edit when the element changed since it was read; the
  result ends with the new revision.

### Changed
- `twincat_save_as_library` refuses an `outputPath` with another extension than `.library` or `.compiled-library`,
  and an existing file unless `overwrite=true` (which deletes it first), before anything is saved.
- Tool descriptions and error messages that pointed to a removed tool name the `twincat_plc_*` replacement.

## [2.6.1] - 2026-11-05

### Added
- `twincat_plc_create` takes `implementation` (#22): the body of a new POU, METHOD, ACTION, TRANSITION, GET or SET
  is written right after it was created and read back like `twincat_plc_write`. Before, a body passed along was
  dropped without a word. For an element without a body (DUT, GVL, a PROPERTY itself) it is an `[Error]` before
  anything is created.
- `plcProjectName` on `twincat_list_library_references`, `twincat_check_libraries_installed`,
  `twincat_add_library_reference`, `twincat_remove_library_reference` and `twincat_set_library_version` (#24): the
  PLC (by its name or its project name) whose references are meant. Before, the live path acted on the first PLC
  project and the file path refused a solution with several PLC projects as ambiguous.

### Changed
- **The XAE is no longer brought to the foreground on its own.** `twincat_open_object`,
  `twincat_plc_read(openInEditor)`, `twincat_goto_line` and `twincat_show_step` raised it in front of the user's
  work on every call; they now take `bringToFront` (default false) for when a person asks where something is.
  Without it a PLC object opens behind the user's work. **Callers of `twincat_goto_line`, `twincat_show_step` and
  of `twincat_open_object` on a system-manager or Scope node must pass `bringToFront=true`:** without it these are
  an `[Error]` unless the XAE already is in front, because the XAE comes forward by itself when it shows them
  (selecting such a node in the Solution Explorer, expanding a collapsed node, focusing an editor pane).
- `twincat_plc_rename` of a POU or member (#23) refuses a new name that is already a variable of the element or,
  for a member, of its POU (the XAE accepts it and only the next build fails), and warns when the body still
  assigns the return value to the old name.

### Fixed
- File paths (e.g. `twincat_save_as_library`'s `outputPath`) may lie anywhere in the git repository that holds the
  open solution, not only below the solution's folder (#26): a solution in `<repo>\Source\<project>\` could not
  save its library to `<repo>\Library\`.
- `twincat_add_library_reference(asPlaceholder=true)` adds the placeholder (#25). It failed for every library with
  "Default Placeholder '<name>, * (<distributor>)' could not be found", because the whole resolution was passed
  as the placeholder name.

## [2.6.0] - 2026-11-05

### Added
- `expectSymbols` on `twincat_build_plc`, `twincat_build_solution`, `twincat_rebuild_plc` and
  `twincat_rebuild_solution`: after the build every name is looked up in the PLC project's `.tmc` — a symbol, a
  data type, a program or GVL, or a member path into an instance such as `MAIN.fbAxis.nState` (inherited members
  included). A missing name makes the result an `[Error]` that says why: TwinCAT compiles only what a task's
  program reaches, unless `{attribute 'linkalways'}` is set, so 0 errors do not prove that new code was compiled.
- `twincat_login(mode='online_change')` verifies the change on the PLC: it reads
  `TwinCAT_SystemInfoVarList._AppInfo.OnlineChangeCnt` over ADS before and after the login and the first task's
  cycle counter twice afterwards. `onlineChange.verdict` is `applied`, `not_needed`, `not_applied` (the result is
  then `success=false`), `download` or `unknown`; `onlineChange.plcCycling` says whether the application runs.
- `twincat_plc_read` reports a revision (a hash of declaration and implementation);
  `twincat_plc_write(expectedRevision)` refuses the write, before the automatic logout, when someone else changed
  the element since it was read. The write result names the new revision.
- `twincat_tcunit_results` (read-only, online over ADS): waits until the TcUnit runner has stored its results,
  then returns `verdict` (`passed`, `failed`, `no_tests`, `unknown`), totals, suites and the failed test cases
  with their messages (`includePassed` adds the passed ones). Values are read by variable handle with known types.
  It warns when online changes followed the download, because TcUnit runs its tests only once after the start.

### Changed
- Build results list errors and warnings in full but only the first ten messages, with a note how many more
  the Error List holds. The XAE's Error List keeps every message since its start; hundreds of device-description
  notices had pushed the compiler verdict out of the result.

### Fixed
- `twincat_logout` and `twincat_login` report the state the XAE settles in. When the XAE rejected a call
  while it was still logging in or out, the whole tool was retried: a logout it had just done came back as
  "already offline — no-op" (`wasOnline=false`), and a login could execute the Login command a second time.
  Now only the rejected call is retried, and the result waits until the same login state is read twice in a
  row (the XAE shows both commands disabled or rejects calls for seconds in between). The login dialog
  watcher stays up until then, so confirmations that follow the login dialog are answered too.
- The PLC Login/Logout commands are looked up by their last known name instead of walking every XAE
  command: `twincat_get_plc_online_state` and the logout before every PLC write take well under a second
  instead of several seconds.
- The 32-bit XAE shell is found in the 32-bit registry view.
- `amsNetId="project"` with a Local target (the `.tsproj` has no `TargetNetId`) resolves to the local system
  instead of refusing.

## [2.5.0] - 2026-11-02

### Added
- `twincat_read_ethercat_startup` (read-only, offline): the complete Startup list of EtherCAT boxes as the
  Startup tab shows it — CoE, SoE, EoE and FoE mailbox commands, both the entries TwinCAT generates (fixed, in
  angle brackets in the tab) and the projected ones. `twincat_read_coe_startup` sees only CoE and reports 0
  entries for a SoE drive (Rexroth IndraDrive, Beckhoff AX5000). SoE entries come decoded: IDN in `S-0-0015` /
  `P-0-3231` notation, DriveNo, element, value (2/4/8 data bytes), SoE list header and the IDNs of the AT/MDT
  lists; EoE adds the virtual port (MAC, IP, subnet, gateway, DNS). Without `treePath` every box below every
  EtherCAT master is read and only boxes with entries are listed; `includeFixed` and `protocol` filter.
- `twincat_read_soe_parameter` (read-only, online over ADS): reads SoE parameters (IDNs) live from a SoE drive.
  With `idns` it returns those IDNs at a `driveNo` with the requested elements (value, name, attribute, unit, min,
  max, default, data status); with the attribute the value is interpreted (display format, decimal places, write
  protection). Without `idns` it reads every SoE entry of the box's Startup list from the drive and compares it
  with the project (projected, actual, match; AT/MDT lists without their maximum length). An ADS error of one
  IDN is recorded on that IDN; a drive that does not answer is an error with NetId and port. The SoE element
  parameter of the existing SoE reader is generalised (default unchanged).

### Fixed
- No XAE crash from the remaining tree lookups on a referenced stand-alone PLC project (`.tspproj`), the
  follow-up to 2.4.0 (#14). Every lookup of a path below such a PLC (`TIPC^<plc>^<project>^...`) on the main
  System Manager now walks the tree child by child instead of calling `LookupTreeItem`: the schema apply
  (`twincat_apply_schema`), the GVL writer and the linker, which look paths up themselves, as well as the
  instance settings, the link diagnosis and `twincat_set_device_disabled`. An inline PLC keeps the single
  direct lookup. The library tools were not affected: they look the `References` node up on the stand-alone
  project's own System Manager, where that lookup is safe (verified live on a referenced project).
- `twincat_apply_schema` links the IO of a referenced stand-alone PLC project. Paths below the instance's own
  `<plc> Instance` node (the process image, `PlcTask Inputs`/`Outputs`) are looked up directly again: that node
  lives in the main System Manager, the lookup there is safe, and the image folders are reachable by path only,
  so the walk added in 2.4.0 answered "no image folder found". After the build the apply also reloads the
  stand-alone project's TMC into that instance (`ReloadTmc`), so the new GVL is in its process image before the
  linker looks for it.

### Changed
- `setup\build-winget-manifest.ps1` takes the `ReleaseDate` from the GitHub release (publication date) instead of the day
  it is run, and `-Verify` compares the SHA-256 with the digest GitHub reports for the release asset before writing.
- `Microsoft.Data.Sqlite.Core` 9.0.21 → 9.0.22.

## [2.4.0] - 2026-10-28

### Added
- Opt-in update check in the host window: *Menu → Check for updates…* and, in *Settings…*, *Check for a new release at start* (off by default, `checkForUpdates` in `ui.json`). It sends one `HEAD` request to the GitHub latest-release URL, compares the version in the redirect and reports the result in the run log, the header and the menu (which then opens the release page). Nothing is downloaded or installed, and there is no MCP tool for it. Administrators switch it off for the machine with the policy `HKLM\SOFTWARE\Policies\Pneutronic\ptc-xae-mcp\DisableUpdateCheck=1`; `PTC_XAE_MCP_UPDATE_CHECK=0` does the same for one process. See SECURITY.md, "Update check (opt-in)".
- `setup\build-winget-manifest.ps1` writes the three winget manifests (`Pneutronic.XaeMcp`) for the installer and `.sha256` built by `build-installer.ps1`, ready for a pull request to microsoft/winget-pkgs. Once published, `winget install Pneutronic.XaeMcp` and `winget upgrade Pneutronic.XaeMcp` install and update the app with the hash check done by winget.

### Changed
- README, "No telemetry": the update check is the one documented, opt-in exception to "no network connections of its own".

### Fixed
- The PLC element tools (`twincat_plc_read`, `_write`, `_create`, `_delete`, `_rename`), the POU member tools
  and the editor tools that open an element no longer crash the XAE when the PLC is a referenced stand-alone
  project (`.tspproj`). For such a PLC (its instance node has no `NestedProject`) a path below the instance
  (`TIPC^<plc>^<project>^...`) is walked child by child from `TIPC`, the way `twincat_plc_list` enumerates,
  with the project root taken from the stand-alone project's own System Manager, instead of being passed to
  `LookupTreeItem`, which hung for tens of seconds, answered "PLC tree path not found" and then took
  TcXaeShell.exe down with 0xc0000005 in `TwinCAT System Manager.x64.dll`. An inline PLC keeps the single
  direct lookup, so nothing changes there. Reported and analysed in #9 (GLTR94). The library tools still look
  the `References` node up directly and keep the crash on a referenced project.

## [2.3.0] - 2026-10-27

### Added
- `twincat_open_project` takes `host` (`auto` | `64` | `32`, default `auto`). `64` opens a project whose TcVersion selects the 32-bit XAE in the 64-bit XAE on purpose; the result says which host was chosen and why, and the TcVersion in the `.tsproj` is not rewritten. The call is refused, before anything is opened, when the requested XAE is not installed or an XAE of the other bitness is already running (the MCP never runs two XAEs).
- After a switch to Run, `twincat_set_system_mode` and `twincat_umr_set_mode` also read the state of the PLC runtime on AMS port 851 and give it 15 s to report Run. If it does not, the result still succeeds (the system is in Run) but carries a `[Warn]` naming what the PLC reads and the usual cause (`Autostart Boot Project` off, boot project not started).

### Changed
- `twincat_open_project` names the XAE host (32-bit or 64-bit TcXaeShell) that the project's `TcVersion` selects, and warns when the project resolves to the 32-bit XAE although the 64-bit XAE is installed, or when the running XAE is not the selected one.
- A tool that fails with a binding error on the XAE ("… does not contain a definition for …") now appends the attached XAE host and the usual cause, a solution open in an XAE of the wrong bitness. The NC tools (`twincat_list_nc_tasks_axes`, `twincat_create_nc_task`, `twincat_create_axis`, `twincat_configure_axis`, `twincat_read_axis_params`) use the same error path as the other tools.

### Fixed
- `twincat_get_status` names the XAE that is actually attached instead of the one the project's TcVersion would select. A 4024 project opened on purpose in the 64-bit XAE was reported as "32-bit"; the line now says which shell runs and adds "but TcVersion selects the 32-bit XAE" when they differ.
- `twincat_get_status` reports `XAE: Not active` once the shell has exited. It used to keep the last snapshot ("Active", the old project and host) until the next open or close.

## [2.2.0] - 2026-10-23

### Added
- Persistent snapshot: capture, compare and restore the remanent data (PERSISTENT and RETAIN) of a
  running PLC over ADS. New tools `twincat_list_ads_symbols`, `twincat_persistent_snapshot_save`,
  `_compare`, `_restore` and `_restore_status`. The remanent leaves come from the compiled `.tmc` (as the
  compiler resolved them) or from the runtime's `IsPersistent` flags; the snapshot is a flat JSON file
  with a per-leaf type (arrays by declared index). A restore is a dry run by default; with
  `dryRun=false` it only raises a proposal. Nothing is written until a human confirms the new popup in the
  Approvals view, which shows the PLC state (RUN/STOP) and the differences. After the confirm the host
  re-plans against the PLC, writes with ADS sum commands and reads every leaf back. There is no MCP tool
  that confirms.
- `twincat_ipc_read_inventory` reads the Device Manager (MDP over ADS, AMS port 10000, index group 0xF302) of a Beckhoff IPC: BTN/BIC, every module with its tables (TwinCAT version and System ID, installed Beckhoff software, OS, mainboard, disks, NICs, CPU, memory), enumerated dynamically, read-only. A target without Device Manager answers with a structured `mdpUnavailable`.
- `twincat_ethercat_read_identities` reads the online identity (VendorId, ProductCode, RevisionNo, SerialNo), state and link of every EtherCAT slave from the master over ADS and joins it with the projected boxes by fixed address. The master answers on port 0xFFFF of the NetId from the device XML. The master reports serial 0 for most slaves, so by default (`includeCoe`) the CoE device info (name, hardware and firmware version, serial 0x1018:04) is read per slave through the master. With `includeDeviceDetails` (default true, needs `includeCoe`) each slave also reports its BIC/BTN (CoE 0x10E2), its safety identity (CoE 0xF980) with an effective unique safety identifier (0xF980:02, BTN, 0x1018:04, or the host drive serial for AX5805/AX5806; a safety device without any is flagged `safetySerialMissing` and warned about, and `safetyIdentityComplete` turns false), the OCT motor and feedback name plate (CoE 0x9009/0x9008) and, for AX5000 drives, the SoE parameters per channel (firmware, hardware, serial, configured type, safety option, digital motor name plate). The result carries summary counts. All masters under TIID by default; a master that does not answer is a structured `masterUnreachable`. Read-only.
- `twincat_list_library_repositories` lists the XAE library repositories (name, folder). With `includeFiles` every library reference of the PLC project is resolved to a concrete library (effective resolution of the library manager, fixed version, or newest installed) and to its file(s) in the repository, each with its SHA-256. If the library manager does not expose its repositories, the standard managed-library folders are listed instead (`source: filesystem-fallback`, with a warning).
- `twincat_list_library_references` shows, per reference, the concrete library it resolves to (`resolvedName`, `resolvedVersion`, `resolvedDistributor`) and how that was determined (`resolution`: effective, fixed, newest-installed, unresolved). The text output gets a `[resolved: ...]` suffix on each line; the new optional `format: "json"` returns the full records.
- Both inventory tools take `timeoutMs` (default 5000) and repeat a read once on an ADS timeout. Slaves or masters that could not be read completely are reported (`readStatus`, status `partial`) instead of being left out; a safety device whose identity could not be read is `safetyIdentityUnknown`, kept apart from `safetySerialMissing`. EtherCAT bridges such as the EL6695 are reported as `blackChannel`, not as safety devices. A relative master NetId (`0.0.0.0.x.y`) takes the target's first four octets; passive boxes (end caps, the CPU's own E-bus coupler) are marked `passive`.
- `twincat_reload_device_descriptions` makes the XAE re-read the EtherCAT device descriptions (ESI files under `Config\Io\EtherCAT`) by raising its "Reload Device Descriptions" command by GUID/ID, so it works on any XAE language. A vendor ESI placed there is otherwise unknown to the XAE until it is restarted, and `twincat_add_ethercat_box` fails for its type with "Invalid item sub type". A dialog the XAE shows is reported, never answered.
- `twincat_read_scope_file` (experimental) reads a saved scope recording (.svdx) without the XAE through the official `TC3ScopeExportTool.exe` (TE130x Scope View / TF3300 Scope Server), run headless: per channel name, symbol, comment, data type, sample time, NetId/port, scaling, sample count, first/last time and min/max/mean; with `includeValues` the values of selected channels in a time window, decimated to min/max per bucket so spikes survive (`maxPoints`, default 500). Times are ms since the recording start, start/end UTC.
- `twincat_convert_scope_file` (experimental) converts a .svdx into an export file (format from the target extension) with the same tool; an existing target is refused unless `overwrite=true`.

### Changed
- Every build (`twincat_build_plc`, `_rebuild_plc`, `_build_solution`, `_rebuild_solution`) checks the PLC library references first: a missing or wrongly versioned library prefixes the result with `[Warn] Build result not conclusive` (the build still runs).
- A build refuses with `[Error]` when a PLC source file (.TcPOU/.TcGVL/.TcDUT/.TcIO) changed on disk outside the XAE since the project was loaded: the XAE would build its in-memory state, and the build's save could write it over the change. The files are compared with the declaration/implementation texts the XAE holds, so a save from the XAE never counts. `ignoreStaleFiles=true` builds anyway with `[Warn]`; reload with `twincat_open_project(closeCurrentFirst=true)`.
- `twincat_open_project` checks every `File="….xti"` reference (devices, boxes, axes, PLC projects) before the XAE loads anything and refuses a project with missing files, which would open broken and damage the .tsproj when saved. `allowMissingReferences=true` opens with `[Warn]`; save and close-with-save repeat it.
- `twincat_link_variables` names the cause when TwinCAT refuses a link. For a mismatch it reports type, bit size and direction of both variables, with a PDO hint for differing types and a direction hint for two inputs (or two outputs) on the same side; for a missing path it names the path that does not resolve, for `TSM_E_INVALIDITEMTYPE` the path that is no variable. Without readable variable definitions the message stays the plain one, plus the HRESULT name.
- `twincat_add_ethercat_box` says, when it cannot create a box, whether the ESI for that type is on disk (reload the device descriptions, then retry) or absent (place the vendor's ESI first).
- `twincat_get_error_list` lists identical entries (level, text, file, line) once with a `(2× in the Error List)` note and gives the total and the distinct count; its description points alarm diagnosis at `twincat_read_event_logger`.

### Fixed
- `amsNetId="project"` (and every tool that reads the project's TargetNetId) found no target when a `.tsproj` had been opened directly, because the generated solution lives in another folder. The solution's projects are now asked for their `.tsproj` paths as well.

## [2.1.0] - 2026-10-21

### Changed
- The build and the installer no longer ship Microsoft's `envdte`, `envdte80`, `stdole`,
  `Microsoft.VisualStudio.Interop` or `Microsoft.VisualStudio.Imaging.Interop.14.0.DesignTime`
  assemblies. They are licensed for use with Visual Studio only. The host now loads them at
  runtime from the TcXaeShell installation, which every XAE machine already has (64-bit shell
  first, then the 32-bit XAE). `setup\build-installer.ps1` refuses a publish folder that contains
  any of them (#3, #17).
- `twincat_umr_set_mode` switches the UMR over ADS on the instance's NetId (WriteControl on
  port 10000, as `twincat_set_system_mode`) and succeeds only once ReadState confirms the mode,
  about 22 s on a UMR. New optional `timeoutSeconds` (default 60, 5..300). If the instance's NetId
  is unknown, it now returns an `[Error]` and sends nothing (#15, #16).
- IBN Live: ABORT, RELEASE-ALL and Disarm (GUI buttons and `twincat_ibn_abort` /
  `_release_all` / `_disarm`) no longer wait for the dispatcher lock. They now work while a
  build or an activation is running, instead of answering "busy". A coordinator-level I/O gate
  keeps them ordered with the other IBN writes, and the stop paths also write
  `bStepReq:=FALSE` (#1, #14).
- Dependencies: ModelContextProtocol.AspNetCore 1.4.1, Beckhoff.TwinCAT.Ads 7.0.389,
  Microsoft.Data.Sqlite.Core 9.0.21, plus test-only packages (#8).

### Fixed
- `twincat_umr_set_mode` reported "Run" while the system stayed in Config: it only wrote `r`
  to the UMR's stdin (#15, #16).
- `twincat_umr_start` ignored a NetId fixed in the instance's `Start.bat` and always started
  with `-i path`, so the UMR came up with the NetId from its `TcRegistry.xml`. Anything
  addressing the fixed NetId then failed with `TargetMachineNotFound`. The result now names
  the effective NetId (#4, #13).
- IBN Live races closed (#1, #14):
  - An abort during the arm write is no longer undone.
  - A confirmed step request can no longer land after an abort.
  - A heartbeat can no longer re-enable after an abort.
  - The NetId resolved at arm time is reused, so the stop paths never touch COM.
- IBN Live: a proposal belongs to exactly one arm window. Re-arming rejects pending proposals,
  and a confirm checks the proposal's own expiry (#2, #14).
- `docs/mcp-capabilities.md` regenerated; it had missed `twincat_set_system_mode` (#16).

## [2.0.1] - 2026-10-21

First release built from the public repository.

### Added
- `twincat_set_system_mode {amsNetId, mode: config|run, timeoutSeconds?}` switches a target's
  TwinCAT system to Config or Run over ADS (WriteControl Reconfig / Reset on port 10000) and
  reports success only when ReadState confirms the mode. It closes the gap where
  `activate_config` cannot restart a runtime that is already running (#5, #6). Verified on a
  User Mode Runtime: Run → Config → Run in about 22 s each.
- `twincat_hmi_import_file`: when TE2000 reports an error although the file was added (seen for
  `.js`), the import only counts if the copy on disk is byte-identical (`engineError`,
  `verifiedOnDisk`). For `.js` and `.css` the result says how `tchmiconfig.json` lists the file
  in `dependencyFiles` and that `twincat_hmi_build` is needed (#7).
- The CI workflow can be started by hand from the Actions tab (#9).

### Changed
- Dependabot opens at most one grouped pull request per month for NuGet minor/patch, NuGet
  major and GitHub Actions; the CI actions moved to checkout 7, setup-dotnet 6 and
  upload-artifact 7.

### Fixed
- `THIRD-PARTY-NOTICES.md` no longer lists `tools/twincat-validator/`, which is not part of
  this repository; the validator is an optional, separately installed MCP server.

## [2.0.0] - 2026-10-20

Version 2.0 is the first release of the slim host window (introduced in 1.5.0) under the new
PTC brand icon. No MCP tool changed since 1.5.0.

### Changed
- New app icon: "PTC" in grey on white with the red bar over the C, as above the C of the
  PNEUTRONIC word mark (exe, window, installer). `tools/gen_app_icon.ps1` generates
  `favicon.ico` (16–256 px) without dependencies.
- The header logo is larger, and it opens https://pneutronic.ch; the menu has a
  "pneutronic.ch" entry.

### Fixed
- Dark theme (#300): the tab strip, header logo, check boxes, number fields, drop-down lists,
  panel scroll bars and every dialog (including the IBN and HMI confirm popups and their
  title bars) are now dark; before, parts of them stayed white or showed black text.

## 1.5.0 - 2026-10-20

The host window is rebuilt for the open-source release (tracking #275): one header and three
views instead of 16 tabs.

### Added
- **Console view**: run any MCP tool by hand through the real MCP path — search, a form
  generated from the input schema, raw JSON, favourites with a *Getting started* set,
  confirmation before every tool that is not read-only, *Run again* from the Activity view.
- **Approvals view**: IBN Live (arm, ABORT / RELEASE-ALL, countdown, audit log, a TopMost
  confirm popup without a default button) and the history of HMI write approvals; a badge
  on the tab and a header chip while something is pending.
- *Menu*: *Open sample project* (the neutral fixture ships with the app and is copied to
  Documents), *Connect a client…* (`.mcp.json` snippet, `claude mcp add` command, connection
  test), *Settings…* (theme, remembered window position; server settings shown with the
  environment variable that sets each).
- Every tool declares `readOnlyHint` / `destructiveHint` (MCP tool annotations).
- `CODE_OF_CONDUCT.md` (Contributor Covenant 2.1), `SUPPORT.md`, `CHANGELOG.md`, issue and
  pull-request templates, `CODEOWNERS`, Dependabot configuration, a Developer Certificate of
  Origin requirement in `CONTRIBUTING.md`, a safety notice and a no-telemetry statement in
  the README, and `docs/oss-launch.md` with the repository settings for the public launch.
- `THIRD-PARTY-NOTICES.md` now lists the transitive Microsoft interop assemblies,
  `TcHmiAutomation.dll`, the test fixtures' provenance and the development tools under `tools/`.

### Changed
- **IBN Live is armed only in the host window.** `twincat_ibn_arm` is no longer offered to
  MCP clients; it remains test support on a `--diagnostics` host only.
- The MCP server starts on every launch, also on a plain double-click.
- The MCP tools no longer depend on the window (`ServerHost` owns the session, the lock and
  the shared services); `twincat_get_status` reads a status snapshot and no longer reports a
  schema state.
- The in-GUI test runner is gone; single-step and narration are shown only with `--diagnostics`.
- Status colours follow the theme (also after a theme switch); the window opens at a
  comfortable default size and remembers its position.
- `TcHmiAutomation.dll` (Beckhoff TE2000) is no longer copied into the build output or the
  installer. Like the EventLogger interop it is a compile-time reference only and is loaded at
  runtime from the local TE2000 installation (`-p:BundleBeckhoffDlls=true` restores the copy).
- The neutral HMI fixture shows a placeholder image instead of the Beckhoff logo from the
  TE2000 starter template; `tests/Fixtures/create_hmi_fixture.py` writes it.
- `setup/build-installer.ps1` no longer defaults to an internal team share; pass `-ShareDir`
  to compare against earlier builds.
- CI actions are pinned to commit SHAs and the workflow token is read-only.

### Fixed
- On a machine without TE2000, every `twincat_hmi_*` tool now fails with "TwinCAT HMI Engineering
  (TE2000) is not installed on this machine" instead of a bare assembly-load error.
- `TwinCatPaths.GetTwinCatDir` returned the install directory itself when the registry value
  ends with a separator; the TcXaeShell and Scope-template paths were only found through their
  hardcoded fallbacks, and the TE2000 directory not at all.

### Removed
- The tabs Schema, Lifecycle, Libraries, Fieldbus, PLC Code, IO Mapping, Build, ADS Vars,
  Measurement, Runtime, Motion, Safety, Core Dumps and HMI — every function remains an MCP
  tool and can be run from the Console view.
- Stale build logs (`test-baseline.txt`, `test-output.txt`) and the remaining customer and
  machine-specific references in docs, commands and tests.

## 1.4.0 - 2026-10-11

### Added
- `twincat_hmi_enable_runtime_tmc` / `twincat_hmi_disable_runtime_tmc`: server-side `USE_TMC`, so
  `ADS.<rt>.…` symbols map without a running PLC (#161, #258).
- Internal HMI symbols: `twincat_hmi_list_internal_symbols`, `twincat_hmi_add_internal_symbol`,
  `twincat_hmi_remove_internal_symbol`, `twincat_hmi_map_offline_symbol` (#165, #244).
- `twincat_hmi_list_plc_tmc_candidates` (#166, #237) and `twincat_list_ethercat_box_catalog` (#85, #236).
- Neutral HMI fixture for Stage HMI (#242); TMC attach/detach integration stage (#251).

### Changed
- `twincat_get_license_info` reads the target's license server over ADS (#55, #257).
- `twincat_open_project` also accepts `.tsproj` / `.tspproj` / `.hmiproj` (#229).
- `twincat_open_object` opens EtherCAT device editors and Scope views (#124, #255).
- `twincat_get_status` shows the TwinCAT System Service state; ADS tools refuse with a
  "reboot" hint while `TcSysSrv` is stopped (#231, #232).
- `twincat_plc_rename` reports whether callers were renamed (#239, #243, #256).
- `twincat_configure_ethercat_slave` reads the node back after `ConsumeXml` (#152, #235).
- Display name "Pneutronic XAE MCP" and a logo-based application icon (#228, #264).

### Fixed
- `activate_config`: late licence/restart dialogs are declined, `E_ACCESSDENIED` carries a hint (#230, #234).
- Login answers the "running application must be replaced" box (#204, #238).
- Required-license tools close the solution before editing the `.tsproj` (#246).
- Scope: Show-Title enum, read-only record mode, trigger-symbol limits, stacked-axes key (#201, #241).
- HMI: `.js` import result and `dependencyFiles` (#247, #253); `write_file` refuses
  `tchmiconfig.json` (#248); `map_symbol` refuses the engineering-only TMC domain (#160, #252).

## 1.3.1 - 2026-10-09

### Fixed
- `twincat_open_license_manager_and_request_trial` opens SYSTEM > License first (#226).

### Added
- `setup\build-installer.ps1` writes a `.sha256` next to the installer (#225).

## 1.3.0 - 2026-10-08

### Added
- Generic PLC object tools `twincat_plc_*` with a mandatory `kind` (#213, #214); the old
  `*_pou` / `*_gvl` / `*_pou_member` tools are deprecated.
- PLC project lifecycle (#216), PLC instance settings (#217), TwinCAT HMI tools (#196–#198),
  ADS STRING support, PLC start/stop and boot project (#143), version in the GUI (#223).

### Changed
- Central COM layer with busy detection, deadlines and modal-dialog detection (#171).
- Fail-closed offline guard, delete whitelist and read-back after every write (#148, #152, #175, #188).
- XAE dialogs are answered instead of blocking: rename refactoring (#218), save prompt (#219), Go-To (#177).
- The local AmsNetId is read from the AMS router (#221); `activate_config` reports success only
  when the target reads Run (#199).
- Apache-2.0 license; the commercial licensing system and its backend are removed (#173, #194).

## 1.2 - 2026-08-27

### Added
- Editor navigation: `twincat_locate_step`, `twincat_goto_line`, `twincat_show_step` (#139).

[Unreleased]: https://github.com/Pneutronic/ptc-xae-mcp/compare/v4.12.0...HEAD
[4.12.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.12.0
[4.11.2]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.11.2
[4.11.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.11.1
[4.11.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.11.0
[4.10.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.10.0
[4.9.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.9.0
[4.8.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.8.0
[4.7.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.7.0
[4.6.3]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.6.3
[4.6.2]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.6.2
[4.6.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.6.1
[4.6.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.6.0
[4.5.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.5.1
[4.5.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.5.0
[4.4.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.4.0
[4.3.2]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.3.2
[4.3.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.3.1
[4.3.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.3.0
[4.2.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.2.1
[4.2.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.2.0
[4.1.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.1.0
[4.0.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v4.0.0
[3.2.2]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v3.2.2
[3.2.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v3.2.1
[3.2.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v3.2.0
[3.1.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v3.1.0
[3.0.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v3.0.0
[2.6.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.6.1
[2.6.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.6.0
[2.5.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.5.0
[2.4.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.4.0
[2.3.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.3.0
[2.2.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.2.0
[2.1.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.1.0
[2.0.1]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.0.1
[2.0.0]: https://github.com/Pneutronic/ptc-xae-mcp/releases/tag/v2.0.0

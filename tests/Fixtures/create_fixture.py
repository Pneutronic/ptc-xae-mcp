"""Re-creates the neutral live-suite fixture tests/Fixtures/PtcXaeMcpFixture.

Drives the TwinCAT XAE (TcXaeShell, 4024 or 4026) only through the repo's own MCP
server on http://localhost:5010: a new solution (twincat_solution_create), the PLC
project, POUs/DUTs/GVLs/interface, a PLC visualization, a disabled EtherCAT master
+ EK1100, NC task, save. The server launches the XAE if none runs.

Requirements: Windows, TwinCAT XAE 4024 or 4026, ptc-xae-mcp.exe --http-server
listening on port 5010 (version with twincat_solution_create), Python 3.11+ with
the `mcp` package (1.x or 2.x client API).

WARNING: closes the solution currently open in the XAE WITHOUT saving.

Usage:
  python tests/Fixtures/create_fixture.py [--out <dir>] [--force]

Only sources are committed (see PtcXaeMcpFixture/.gitignore). The integration
suite never opens this copy directly: it copies it to %TEMP% per run
(src/PtcXaeMcp.IntegrationTests/FixtureLayout.cs). Keep the names below in sync
with FixtureLayout.cs.
"""
import argparse
import asyncio
import contextlib
import os
import re
import shutil
import sys

SERVER = "http://localhost:5010/"
NAME = "PtcXaeMcpFixture"
PLC = "FixturePlc"
PLC_TEMPLATE = "Standard PLC Template"
ETHERCAT_MASTER = "Device 1 (EtherCAT)"

# ── ST sources (neutral names only) ─────────────────────────────────────────

GVL = """{attribute 'qualified_only'}
VAR_GLOBAL
	bEnable : BOOL;
	bInputSignal AT %I* : BOOL;
	nCount : UINT := 2;
	nCycleCount : UDINT;
	fValue : LREAL := 1.5;
	sText : STRING := 'fixture';
	aNames : ARRAY[0..3] OF STRING(20) := ['alpha', 'beta', 'gamma', 'delta'];
END_VAR
"""

# IbnLive probe (issue #200): the test-PRG contract the twincat_ibn_* tools talk to
# (IbnLiveCoordinator). The fixture has no test PRG: MAIN only reads these symbols,
# so a written command bit moves nothing.
GVL_IBN_PROBE = """{attribute 'qualified_only'}
VAR_GLOBAL
	bEnable : BOOL; // heartbeat: TRUE while armed, FALSE on disarm/abort/release_all
	bStepReq : BOOL; // the single command bit, written only by a human-confirmed proposal
	bAbort : BOOL; // panic/home: TRUE on disarm/abort/release_all
	bChainRunning : BOOL; // status read by twincat_list_active_chains
	nActiveChain : INT;
	nCurrentStep : INT;
	bFault : BOOL;
END_VAR
"""

# plc-instance-settings: init symbols (values live on the PLC instance, not in the source) and a
# retain variable (a RetainSrc data area). Read by MAIN so they stay in the process image.
GVL_INSTANCE_SETTINGS = """{attribute 'qualified_only'}
VAR_GLOBAL
	{attribute 'TcInitSymbol'}
	nInitParam : DINT := 10;
	{attribute 'TcInitSymbol'}
	fInitGain : LREAL := 1.5;
END_VAR
VAR_GLOBAL RETAIN
	nRetainCounter : UDINT;
END_VAR
"""

DUT_ENUM = """{attribute 'qualified_only'}
{attribute 'strict'}
TYPE E_FixtureMode :
(
	Idle := 0,
	Running := 1,
	Done := 2
) INT;
END_TYPE
"""

DUT_STRUCT = """TYPE ST_FixtureRecord :
STRUCT
	nId : UDINT;
	fValue : LREAL;
	sLabel : STRING(40);
	eMode : E_FixtureMode;
END_STRUCT
END_TYPE
"""

DUT_ALIAS = "TYPE T_FixtureName : STRING(40); END_TYPE"

# persistent-snapshot: remanent data of every kind the snapshot carries. PERSISTENT struct (nested struct,
# ENUM, STRING, WSTRING, TIME, DT, array with lower bound 1), a PERSISTENT array of structs, and an FB with a
# VAR PERSISTENT and a VAR RETAIN local, instanced twice (once inside an array). MAIN reads them so they
# stay in the symbol table.
DUT_PERSISTENT_INNER = """TYPE ST_PersistentInner :
STRUCT
	nCount : INT;
	fOffset : LREAL;
END_STRUCT
END_TYPE
"""

DUT_PERSISTENT_RECIPE = """TYPE ST_PersistentRecipe :
STRUCT
	stInner : ST_PersistentInner;
	eMode : E_FixtureMode;
	sName : STRING(20);
	wsName : WSTRING(20);
	tDelay : TIME := T#1S500MS;
	dtStamp : DT;
	aPos : ARRAY[1..5] OF LREAL;
END_STRUCT
END_TYPE
"""

FB_PERSISTENT_CELL_DECL = """FUNCTION_BLOCK FB_PersistentCell
VAR PERSISTENT
	nPersistentCount : DINT;
END_VAR
VAR RETAIN
	nRetainCount : DINT;
END_VAR
VAR
	nTransient : DINT;
END_VAR
"""

FB_PERSISTENT_CELL_IMPL = "nTransient := nPersistentCount + nRetainCount;\n"

GVL_PERSISTENT = """{attribute 'qualified_only'}
VAR_GLOBAL PERSISTENT
	stRecipe : ST_PersistentRecipe;
	arCal : ARRAY[1..3] OF ST_PersistentInner;
END_VAR
VAR_GLOBAL
	fbCell : FB_PersistentCell;
	aCells : ARRAY[1..2] OF FB_PersistentCell;
END_VAR
"""

FB_DECL = """FUNCTION_BLOCK FB_StepChain
VAR_INPUT
	bStart : BOOL;
END_VAR
VAR
	Step : INT;
	tonWait : TON;
	nRuns : UDINT;
END_VAR
"""

# FB_Base-style step chain: CASE Step OF with numeric labels, a commented-out
# step, a comma list and an ELSE branch (what twincat_locate_step expects).
FB_IMPL = """CASE Step OF
	0: // idle
		IF bStart THEN
			Step := 10;
		END_IF

	10: // wait a moment
		tonWait(IN := TRUE, PT := T#100MS);
		IF tonWait.Q THEN
			tonWait(IN := FALSE);
			Step := 1010;
		END_IF

	// 20: commented-out step, must never match

	1010: // work
		nRuns := nRuns + 1;
		Step := 1020;

	1020, 1030: // finish
		Step := 0;

ELSE
	Step := 0;
END_CASE
"""

MAIN_DECL = """PROGRAM MAIN
VAR
	fbStepChain : FB_StepChain;
	stRecord : ST_FixtureRecord;
	eMode : E_FixtureMode;
	sName : T_FixtureName := 'fixture';
	bInput : BOOL;
	sFirstName : STRING(20);
	bIbnProbeIdle : BOOL;
	fInstanceProbe : LREAL;
	stRecipeProbe : ST_PersistentRecipe;
	arCalProbe : ARRAY[1..3] OF ST_PersistentInner;
END_VAR
"""

# Every GVL symbol is referenced so none is stripped from the ADS symbol table.
MAIN_IMPL = """fbStepChain(bStart := GVL_Fixture.bEnable);
GVL_Fixture.nCycleCount := GVL_Fixture.nCycleCount + 1;
GVL_Fixture.fValue := GVL_Fixture.fValue + 0.001;
bInput := GVL_Fixture.bInputSignal;
sFirstName := GVL_Fixture.aNames[0];
stRecord.nId := GVL_Fixture.nCount;
stRecord.fValue := GVL_Fixture.fValue;
stRecord.sLabel := GVL_Fixture.sText;
stRecord.eMode := eMode;

// IbnLive probe: only read here, so every GVL_IBN_Probe symbol stays in the ADS symbol table.
bIbnProbeIdle := NOT (GVL_IBN_Probe.bEnable OR GVL_IBN_Probe.bStepReq OR GVL_IBN_Probe.bAbort
	OR GVL_IBN_Probe.bChainRunning OR GVL_IBN_Probe.bFault)
	AND GVL_IBN_Probe.nActiveChain = 0 AND GVL_IBN_Probe.nCurrentStep = 0;

// plc-instance-settings: only read here, so the init symbols and the retain variable stay in the image.
fInstanceProbe := GVL_InstanceSettings.fInitGain * DINT_TO_LREAL(GVL_InstanceSettings.nInitParam)
	+ UDINT_TO_LREAL(GVL_InstanceSettings.nRetainCounter);

// persistent-snapshot: the remanent symbols are read here so they stay in the image and the ADS symbol table.
GVL_Persistent.fbCell();
GVL_Persistent.aCells[1]();
GVL_Persistent.aCells[2]();
stRecipeProbe := GVL_Persistent.stRecipe;
arCalProbe := GVL_Persistent.arCal;

PRG_IntegrationScratch(); // [INTEGRATION-TEST-HOOK] do not remove manually
"""

# PLC visualization (twincat_visu_*): a small page with one element of most types, bound to fixture symbols.
VISU_PAGE = """{
  "elements": [
    { "type": "Rectangle", "x": 10, "y": 10, "width": 300, "height": 30, "text": "Step %d", "textVariable": "MAIN.fbStepChain.Step",
      "fillColor": "#E0E0E0", "alarmFillColor": "#C0FFC0", "toggleColorVariable": "GVL_Fixture.bEnable" },
    { "type": "Label", "x": 10, "y": 50, "width": 140, "height": 20, "text": "Value" },
    { "type": "TextField", "x": 160, "y": 50, "width": 150, "height": 20, "text": "%.3f", "textVariable": "GVL_Fixture.fValue" },
    { "type": "Line", "x": 10, "y": 80, "width": 300, "height": 0, "lineColor": "#000000" },
    { "type": "Ellipse", "x": 10, "y": 90, "width": 20, "height": 20, "fillColor": "#808080", "alarmFillColor": "#00C000",
      "toggleColorVariable": "GVL_Fixture.bEnable" },
    { "type": "RoundedRectangle", "x": 40, "y": 90, "width": 60, "height": 20, "text": "Count", "moveXVariable": "GVL_Fixture.nCount",
      "invisibleVariable": "NOT GVL_Fixture.bEnable" },
    { "type": "Button", "x": 210, "y": 120, "width": 100, "height": 30, "text": "Enable",
      "textColorVariable": "SEL(GVL_Fixture.bEnable, 16#FF000000, 16#FF00C000)" }
  ]
}
"""

SCRATCH_DECL = "PROGRAM PRG_IntegrationScratch\nVAR\nEND_VAR"
SCRATCH_IMPL = ("; // integration-test scratch POU. Body is freely overwritten and "
                "restored by the live test suite. Never put real logic here.")


# ── MCP helpers ─────────────────────────────────────────────────────────────

@contextlib.asynccontextmanager
async def open_streams(url):
    """The read and write streams of the streamable HTTP transport, for both client APIs of `mcp`:
    2.x has streamable_http_client (two streams, timeouts on the http_client it is given), 1.x
    streamablehttp_client (three streams, timeout arguments). A build takes minutes: 600 s either way."""
    try:
        from mcp.client.streamable_http import streamable_http_client
    except ImportError:
        from mcp.client.streamable_http import streamablehttp_client
        async with streamablehttp_client(url, timeout=600, sse_read_timeout=600) as (r, w, _):
            yield r, w
        return
    import httpx2
    from mcp.shared._httpx_utils import create_mcp_http_client
    async with create_mcp_http_client(timeout=httpx2.Timeout(600, read=600)) as http:
        async with streamable_http_client(url, http_client=http) as streams:
            yield streams[0], streams[1]


def is_error(res):
    """CallToolResult.is_error (mcp 2.x) or .isError (1.x)."""
    return bool(getattr(res, "is_error", getattr(res, "isError", False)))


def plc_project_root(listing):
    """The PLC project node from a twincat_plc_list listing: 'TIPC^<PLC>^<PLC> Project' on 4026,
    'TIPC^<PLC>^<PLC>Projekt' on a German 4024 - with or without a space, localized."""
    m = re.search(r"(TIPC\^" + re.escape(PLC) + r"\^[^\^\r\n]+?)\^(?:POUs|DUTs|GVLs)\b", listing)
    if m is None:
        raise SystemExit(f"PLC project node not found in twincat_plc_list:\n{listing}")
    return m.group(1)


async def with_mcp(steps):
    from mcp import ClientSession

    async with open_streams(SERVER) as (r, w):
        async with ClientSession(r, w) as s:
            await s.initialize()

            async def call(tool, allow_error=False, **args):
                for attempt in range(6):
                    res = await s.call_tool(tool, args)
                    text = "\n".join(c.text for c in res.content if getattr(c, "type", "") == "text")
                    failed = is_error(res) or text.startswith("[Error]")
                    # Freshly created nodes are sometimes briefly "not found" (XAE busy).
                    if failed and ("not found" in text or "0x8001010A" in text) and attempt < 5:
                        await asyncio.sleep(2)
                        continue
                    print(f"  {tool}: {text.splitlines()[0] if text else ''}")
                    if failed and not allow_error:
                        raise SystemExit(f"{tool} failed: {text}")
                    return text
            await steps(call)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), NAME))
    ap.add_argument("--force", action="store_true", help="delete --out first")
    a = ap.parse_args()
    out = os.path.abspath(a.out)
    keep = os.path.join(out, ".gitignore")
    gitignore = open(keep, encoding="utf-8").read() if os.path.exists(keep) else None
    if os.path.exists(out):
        if not a.force:
            raise SystemExit(f"{out} exists - pass --force to recreate it.")
        shutil.rmtree(out)
    sln = os.path.join(out, NAME + ".sln")

    # 1. A new solution with the TwinCAT project and the PLC project (closes whatever is open, without saving).
    #    twincat_solution_create needs an empty directory: the kept .gitignore goes back afterwards.
    root = None

    async def create(call):
        nonlocal root
        await call("twincat_solution_create", destDir=out, name=NAME, closeCurrentFirst=True)
        await call("twincat_plc_project_create", name=PLC, template=PLC_TEMPLATE)
        root = plc_project_root(await call("twincat_plc_list", kind="FOLDER"))
    asyncio.run(with_mcp(create))
    if gitignore is not None:
        with open(os.path.join(out, ".gitignore"), "w", encoding="utf-8") as f:
            f.write(gitignore)
    print(f"PLC project root: {root}")

    # 2. Content via the repo's MCP tools.
    async def content(call):
        dut, gvl, pou = f"{root}^DUTs", f"{root}^GVLs", f"{root}^POUs"
        await call("twincat_plc_create", kind="DUT", subtype="ENUM", parentPath=dut, name="E_FixtureMode", declaration=DUT_ENUM)
        await call("twincat_plc_create", kind="DUT", subtype="STRUCT", parentPath=dut, name="ST_FixtureRecord", declaration=DUT_STRUCT)
        await call("twincat_plc_create", kind="DUT", subtype="ALIAS", parentPath=dut, name="T_FixtureName", declaration=DUT_ALIAS)
        await call("twincat_plc_create", kind="DUT", subtype="STRUCT", parentPath=dut, name="ST_PersistentInner", declaration=DUT_PERSISTENT_INNER)
        await call("twincat_plc_create", kind="DUT", subtype="STRUCT", parentPath=dut, name="ST_PersistentRecipe", declaration=DUT_PERSISTENT_RECIPE)
        await call("twincat_plc_create", kind="POU", subtype="FUNCTION_BLOCK", parentPath=pou, name="FB_PersistentCell")
        await call("twincat_plc_write", path=f"{pou}^FB_PersistentCell", kind="POU", declaration=FB_PERSISTENT_CELL_DECL, implementation=FB_PERSISTENT_CELL_IMPL)
        await call("twincat_plc_create", kind="GVL", parentPath=gvl, name="GVL_Fixture", declaration=GVL)
        await call("twincat_plc_create", kind="GVL", parentPath=gvl, name="GVL_Persistent", declaration=GVL_PERSISTENT)
        await call("twincat_plc_create", kind="GVL", parentPath=gvl, name="GVL_IBN_Probe", declaration=GVL_IBN_PROBE)
        await call("twincat_plc_create", kind="GVL", parentPath=gvl, name="GVL_InstanceSettings", declaration=GVL_INSTANCE_SETTINGS)
        await call("twincat_plc_create", kind="INTERFACE", parentPath=pou, name="I_FixtureDevice")
        await call("twincat_plc_create", kind="MEMBER", subtype="METHOD", parentPath=f"{pou}^I_FixtureDevice", name="Reset", returnType="BOOL")
        await call("twincat_plc_create", kind="POU", subtype="FUNCTION_BLOCK", parentPath=pou, name="FB_StepChain")
        await call("twincat_plc_write", path=f"{pou}^FB_StepChain", kind="POU", declaration=FB_DECL, implementation=FB_IMPL)
        # FB whose members live in a sub-folder (fix/pou-members-in-folders); the members then go into the folder.
        await call("twincat_plc_create", kind="POU", subtype="FUNCTION_BLOCK", parentPath=pou, name="FB_FolderMembers")
        fb_path = f"{pou}^FB_FolderMembers"
        await call("twincat_plc_create", kind="FOLDER", parentPath=fb_path, name="Members")
        members = f"{fb_path}^Members"
        await call("twincat_plc_create", kind="MEMBER", subtype="PROPERTY", parentPath=members, name="Enabled", returnType="BOOL")
        await call("twincat_plc_create", kind="MEMBER", subtype="METHOD", parentPath=members, name="Reset", returnType="BOOL")
        await call("twincat_plc_create", kind="POU", subtype="PROGRAM", parentPath=pou, name="PRG_IntegrationScratch")
        await call("twincat_plc_write", path=f"{pou}^PRG_IntegrationScratch", kind="POU", declaration=SCRATCH_DECL, implementation=SCRATCH_IMPL)
        await call("twincat_plc_write", path=f"{pou}^MAIN", kind="POU", declaration=MAIN_DECL, implementation=MAIN_IMPL)
        # PLC visualization: the manager (the integrated visualization needs one) and a page written with the visu
        # tools. The two renames make XAE save the page itself, so the fixture holds a page as XAE writes it.
        visus = f"{root}^VISUs"
        await call("twincat_plc_create", kind="VISU", subtype="MANAGER", parentPath=root, name="VisualizationManager")
        await call("twincat_visu_apply", path=f"{visus}^VISU_Fixture", kind="VISU", page=VISU_PAGE)
        await call("twincat_plc_rename", path=f"{visus}^VISU_Fixture", kind="VISU", newName="VISU_FixtureTmp")
        await call("twincat_plc_rename", path=f"{visus}^VISU_FixtureTmp", kind="VISU", newName="VISU_Fixture")
        await call("twincat_save_project")
        # Build BEFORE adding EtherCAT: it creates the PLC process image the link
        # below needs, and a master without a task link would pop a modal
        # "needs Sync Master" message box during this build.
        await call("twincat_build_solution")
        await call("twincat_add_ethercat_device", name=ETHERCAT_MASTER)
        master = f"TIID^{ETHERCAT_MASTER}"
        coupler = f"{master}^Term 1 (EK1100)"
        await call("twincat_add_ethercat_box", parentPath=master, vInfo="EK1100", name="Term 1 (EK1100)")
        await call("twincat_add_ethercat_box", parentPath=coupler, vInfo="EL1008", name="Term 2 (EL1008)")
        await call("twincat_add_ethercat_box", parentPath=coupler, vInfo="EL3174", name="Term 3 (EL3174)")
        instance = root.rsplit("^", 1)[0] + f"^{PLC} Instance"
        await call("twincat_link_variables",
                   variable1TreePath=f"{instance}^PlcTask Inputs^GVL_Fixture.bInputSignal",
                   variable2TreePath=f"{coupler}^Term 2 (EL1008)^Channel 1^Input")
        # Disabled on purpose: activating the fixture must not need an EtherCAT
        # adapter (an enabled master without one fails IO init with a modal
        # "Zielsystem meldet fatalen Fehler"). Topology, CoE (offline ESI
        # dictionary), links and open_object work on a disabled device.
        await call("twincat_set_device_disabled", treePath=master, disabled=True)
        await call("twincat_create_nc_task", name="NC-Task 1")
        await call("twincat_save_project")
        await call("twincat_build_solution")
        await call("twincat_save_project")
        await call("twincat_close_project", saveFirst=True)

    asyncio.run(with_mcp(content))
    print(f"Fixture created: {sln}")


if __name__ == "__main__":
    sys.exit(main())

using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms;
using PtcXaeMcp.WinForms.TwinCat;
using PtcXaeMcp.WinForms.TwinCat.Apply;

namespace PtcXaeMcp.Tests;

/// <summary>
/// #143: twincat_apply_schema is all-or-nothing for the EtherCAT tree. (1) Every vInfo is resolved against the
/// installed ESI catalogue before anything is created; a placeholder is refused with the full list and nothing is
/// touched. (2) A failure after the topology builder started removes exactly the nodes this run created — never a
/// node that was there before — and a read-back proves the master is back to the state the run found.
/// </summary>
public class ApplySchemaAtomicityTests
{
    private const string Master = "TIID^Device 1 (EtherCAT)";
    private const string OtherMaster = "TIID^Device 2 (EtherCAT)";

    private static readonly IReadOnlyList<EsiCatalogDevice> Catalog =
    [
        new("EK1100", "EK1100-0000-0018", "EK1100 EtherCAT Coupler", 0x044C2C52, 0x00120000, 2, "Beckhoff", "Beckhoff EK11xx.xml"),
        new("EL1008", "EL1008-0000-0017", "EL1008 8Ch. Dig. Input", 0x03F03052, 0x00110000, 2, "Beckhoff", "Beckhoff EL1xxx.xml"),
        new("EL2008", "EL2008-0000-0017", "EL2008 8Ch. Dig. Output", 0x07D83052, 0x00110000, 2, "Beckhoff", "Beckhoff EL2xxx.xml"),
        new("Red-y", "V00000B02_P0000D7F2_R00000001", "Red-y", 0x0000D7F2, 0x00000001, 0x0B02, "Vendor", "Vendor.xml"),
    ];

    private static EthercatNode Box(string name, string vInfo, params EthercatNode[] children) =>
        new() { Name = name, VInfo = vInfo, Children = [.. children] };

    // ---- (1) validation first ---------------------------------------------------------------

    [Fact]
    public void VInfoCheck_ListsEveryPlaceholder_AndPassesInstalledOnes()
    {
        EthercatNode root = Box("A1 (EK1100)", "EK1100",
            Box("A2 (EL1008)", "EL1008-0000-0017"),
            Box("A3 (EL1008)", "EL1008-0000-0099"),          // unknown revision → base type EL1008 is installed
            Box("V1 (valve island)", "unknown",
                Box("V2 (FB)", "MPA-FB-VI")),
            Box("M1 (drive)", "ACS880-11-038A-3"),
            Box("F1 (flow)", "Red-y"),                       // third-party bare Type
            Box("F2 (flow)", "V00000B02_P0000D7F2_R00000001"));

        IReadOnlyList<UnresolvedVInfo> unresolved = SchemaVInfoCheck.FindUnresolved(root, Catalog);

        unresolved.Select(u => (u.Name, u.VInfo)).Should().Equal(
            ("V1 (valve island)", "unknown"),
            ("V2 (FB)", "MPA-FB-VI"),
            ("M1 (drive)", "ACS880-11-038A-3"));
        unresolved[1].SchemaPath.Should().Be("A1 (EK1100)^V1 (valve island)^V2 (FB)");
        string text = SchemaVInfoCheck.Describe(unresolved, @"C:\TwinCAT\3.1\Config\Io\EtherCAT");
        text.Should().Contain("3 EtherCAT node(s)").And.Contain("nothing was created")
            .And.Contain("'V1 (valve island)' [vInfo=unknown]").And.Contain("[vInfo=MPA-FB-VI]").And.Contain("[vInfo=ACS880-11-038A-3]");
    }

    [Fact]
    public void VInfoCheck_SkipsTheCxPseudoRoot_ButChecksItsChildren()
    {
        EthercatNode root = Box("CX5140", "CX5140", Box("A1 (EK1100)", "EK1100"), Box("X (x)", ""));

        SchemaVInfoCheck.FindUnresolved(root, Catalog)
            .Should().ContainSingle().Which.Should().Be(new UnresolvedVInfo("CX5140^X (x)", "X (x)", ""));
    }

    [Fact]
    public async Task Runner_RefusesAnUnresolvedVInfo_BeforeTouchingTheXae()
    {
        string schema = Path.Combine(Path.GetTempPath(), $"ptc-143-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(schema, """
            {
              "twincat": { "deviceName": "Device 1 (EtherCAT)", "plcProjectName": "PLC" },
              "ethercat": { "root": { "name": "A1 (EK1100)", "vInfo": "EK1100",
                "children": [ { "name": "V1 (valve island)", "vInfo": "unknown" }, { "name": "A2 (EL1008)", "vInfo": "EL1008" } ] } },
              "ioPoints": [ { "terminalName": "A2 (EL1008)", "channel": 1, "direction": "I", "type": "BOOL" } ]
            }
            """);
        bool xaeAsked = false;
        var session = new FakeTwinCatSession { IsConnected = true, SolutionOpen = true, HasOpenSolutionHook = () => xaeAsked = true };
        var log = new List<string>();
        try
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => NativeTwinCatRunner.RunAsync(session, schema,
                new RunnerOptions { AutoConfirmBuild = true, EsiCatalogOverride = (@"C:\esi", Catalog) }, log.Add, CancellationToken.None));

            ex.Message.Should().Contain("'V1 (valve island)' [vInfo=unknown]").And.Contain("nothing was created")
                .And.NotContain("A2 (EL1008)");
            xaeAsked.Should().BeFalse("the vInfo check runs before the XAE is attached");
            session.CallLog.Should().BeEmpty();
            log.Should().NotContain(l => l.Contains("Rollback"));
        }
        finally
        {
            File.Delete(schema);
        }
    }

    // ---- (2) rollback of exactly the nodes this run created ------------------------------------

    private static FakeSysManTree TreeWithNeighbours()
    {
        var tree = new FakeSysManTree();
        tree.Add("TIID");
        tree.Add(Master, itemType: 5, subType: 111);
        // A second master with its own boxes: nothing of it may be touched.
        tree.Add(OtherMaster, itemType: 5, subType: 111);
        tree.Add($"{OtherMaster}^B1 (EK1100)", itemType: 5, subType: 9099);
        tree.Add($"{OtherMaster}^B1 (EK1100)^B2 (EL1008)", itemType: 5, subType: 9099);
        return tree;
    }

    [Fact]
    public void FailureMidApply_RollsBackOnlyTheNodesThisRunCreated()
    {
        var tree = TreeWithNeighbours();
        tree.RejectedVInfos.Add("EL9999");             // the third box fails like a missing ESI
        IReadOnlyList<string> before = ApplyRollback.SnapshotChildren(tree.Get(Master));
        var builder = new EtherCatTopologyBuilder(tree);

        builder.Build(tree.Get(Master), Box("A1 (EK1100)", "EK1100",
            Box("A2 (EL1008)", "EL1008"),
            Box("A3 (EL9999)", "EL9999"),
            Box("A4 (EL2008)", "EL2008")));
        builder.MissingNodes.Should().ContainSingle(n => n.IsDirectFailure);
        builder.CreatedNodePaths.Should().Equal(
            $"{Master}^A1 (EK1100)", $"{Master}^A1 (EK1100)^A2 (EL1008)", $"{Master}^A1 (EK1100)^A4 (EL2008)");

        ApplyRollbackResult result = ApplyRollback.Run(tree, Master, before, builder.CreatedNodePaths);

        result.Verified.Should().BeTrue(result.Describe());
        result.Removed.Should().Equal($"{Master}^A1 (EK1100)");   // the subtree goes with its top-most created node
        tree.Deleted.Should().Equal($"{Master}^A1 (EK1100)");
        tree.Get(Master).ChildCount.Should().Be(0);
        tree.Exists($"{OtherMaster}^B1 (EK1100)^B2 (EL1008)").Should().BeTrue();
        result.Describe().Should().Contain("created 3 EtherCAT node(s)").And.Contain("Rollback verified by read-back");
    }

    [Fact]
    public void Rollback_KeepsANodeThatWasThereBefore()
    {
        // Lenient mode on a master that already had a box: only the new sibling goes.
        var tree = TreeWithNeighbours();
        tree.Add($"{Master}^Old (EK1100)", itemType: 5, subType: 9099);
        IReadOnlyList<string> before = ApplyRollback.SnapshotChildren(tree.Get(Master));
        var builder = new EtherCatTopologyBuilder(tree);
        builder.Build(tree.Get(Master), Box("New (EK1100)", "EK1100", Box("N2 (EL1008)", "EL1008")));

        ApplyRollbackResult result = ApplyRollback.Run(tree, Master, before, builder.CreatedNodePaths);

        result.Verified.Should().BeTrue(result.Describe());
        tree.Deleted.Should().Equal($"{Master}^New (EK1100)");
        ApplyRollback.SnapshotChildren(tree.Get(Master)).Should().Equal("Old (EK1100)");
    }

    [Fact]
    public void Rollback_NeverTouchesAPathOutsideTheMaster()
    {
        var tree = TreeWithNeighbours();

        ApplyRollbackResult result = ApplyRollback.Run(tree, Master, [], [$"{OtherMaster}^B1 (EK1100)"]);

        tree.Deleted.Should().BeEmpty();
        result.Verified.Should().BeFalse();
        result.Failed.Should().ContainSingle().Which.Should().Contain("left alone");
    }

    [Fact]
    public void Rollback_ThatCannotDelete_IsReportedAsNotVerified()
    {
        var tree = TreeWithNeighbours();
        IReadOnlyList<string> before = ApplyRollback.SnapshotChildren(tree.Get(Master));
        var builder = new EtherCatTopologyBuilder(tree);
        builder.Build(tree.Get(Master), Box("A1 (EK1100)", "EK1100"));
        var failingTree = new DeleteFailsTree(tree);

        ApplyRollbackResult result = ApplyRollback.Run(failingTree, Master, before, builder.CreatedNodePaths);

        result.Verified.Should().BeFalse();
        result.Failed.Should().ContainSingle().Which.Should().Contain("XAE refused the delete");
        result.StillPresent.Should().Equal($"{Master}^A1 (EK1100)");
        result.Describe().Should().Contain("Rollback NOT verified").And.Contain("now: A1 (EK1100)");
    }

    private sealed class DeleteFailsTree(FakeSysManTree inner) : WinForms.TwinCat.Tree.ISysManTree
    {
        public WinForms.TwinCat.Tree.ITreeNode? Lookup(string path) => inner.Lookup(path);
        public void Delete(WinForms.TwinCat.Tree.ITreeNode node) => throw new InvalidOperationException("XAE refused the delete");
        public void LinkVariables(string pathA, string pathB) => inner.LinkVariables(pathA, pathB);
    }
}

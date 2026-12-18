using PtcXaeMcp.WinForms.TwinCat.Tree;

namespace PtcXaeMcp.WinForms.TwinCat.Apply;

/// <summary>
/// Outcome of <see cref="ApplyRollback.Run"/>: what this apply had created, what was removed again, what
/// could not be removed, and the read-back that proves (or disproves) the master is back to the state the
/// apply found.
/// </summary>
internal sealed record ApplyRollbackResult(
    string MasterPath,
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Failed,
    IReadOnlyList<string> StillPresent,
    IReadOnlyList<string> MasterChildrenBefore,
    IReadOnlyList<string> MasterChildrenAfter,
    string? ReadBackError)
{
    /// <summary>
    /// True only when the read-back proved it: none of the created nodes resolves any more and the master
    /// lists exactly the children it had before the apply.
    /// </summary>
    public bool Verified =>
        ReadBackError is null && Failed.Count == 0 && StillPresent.Count == 0 &&
        MasterChildrenAfter.SequenceEqual(MasterChildrenBefore, StringComparer.OrdinalIgnoreCase);

    /// <summary>Multi-line report for the tool result.</summary>
    public string Describe()
    {
        var lines = new List<string>();
        if (Created.Count == 0)
        {
            lines.Add($"Rollback: this apply had created no EtherCAT node under '{MasterPath}'.");
        }
        else
        {
            lines.Add($"Rollback: this apply had created {Created.Count} EtherCAT node(s) under '{MasterPath}':");
            lines.AddRange(Created.Select(p => "   + " + p));
            lines.Add($"Rollback removed {Removed.Count} top-level created node(s) (their children with them):");
            lines.AddRange(Removed.Select(p => "   - " + p));
        }
        foreach (string failed in Failed) lines.Add("   ! not removed: " + failed);
        foreach (string present in StillPresent) lines.Add("   ! still in the tree: " + present);
        if (ReadBackError is not null) lines.Add("   ! read-back failed: " + ReadBackError);

        string before = MasterChildrenBefore.Count == 0 ? "<empty>" : string.Join(", ", MasterChildrenBefore);
        string after = MasterChildrenAfter.Count == 0 ? "<empty>" : string.Join(", ", MasterChildrenAfter);
        lines.Add(Verified
            ? $"Rollback verified by read-back: '{MasterPath}' has the children it had before the apply ({after}); a retry starts from the same state."
            : $"Rollback NOT verified: children of '{MasterPath}' before the apply: {before}; now: {after}. " +
              "Remove the nodes listed above in the XAE before a retry.");
        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>
/// Undoes the EtherCAT part of a failed <c>twincat_apply_schema</c> (#143): removes exactly the nodes this
/// run created (<see cref="EtherCatTopologyBuilder.CreatedNodePaths"/>), never a node that existed before,
/// then reads the tree back to prove the master holds the children it had before the run.
/// </summary>
internal static class ApplyRollback
{
    /// <summary>Names of the master's direct children, in tree order (the snapshot taken before the apply).</summary>
    public static IReadOnlyList<string> SnapshotChildren(ITreeNode master) =>
        master.Children().Select(c => c.Name).ToList();

    /// <param name="tree">A tree whose calls are not bound to the (possibly cancelled) token of the run.</param>
    /// <param name="masterPath">Exact path of the master the apply built under.</param>
    /// <param name="masterChildrenBefore">The master's children before the apply (<see cref="SnapshotChildren"/>).</param>
    /// <param name="createdPaths">The nodes this run created, parents before children.</param>
    public static ApplyRollbackResult Run(ISysManTree tree, string masterPath, IReadOnlyList<string> masterChildrenBefore,
        IReadOnlyList<string> createdPaths, Action<string>? info = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        info ??= _ => { };
        var created = createdPaths.Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var removed = new List<string>();
        var failed = new List<string>();

        // Delete only the top-most created nodes (the XAE removes a box with its subtree), newest first.
        var roots = created.Where(p => !created.Any(other => IsBelow(p, other))).ToList();
        for (int i = roots.Count - 1; i >= 0; i--)
        {
            string path = roots[i];
            // A path that does not start below the master is not ours to touch, whatever the list says.
            if (!IsBelow(path, masterPath))
            {
                failed.Add($"{path} (not below the master '{masterPath}'; left alone)");
                continue;
            }
            try
            {
                ITreeNode? node = tree.Lookup(path);
                if (node is null)
                {
                    info($"Rollback: '{path}' is already gone.");
                    continue;
                }
                tree.Delete(node);
                removed.Add(path);
                info($"Rollback: removed '{path}'.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add($"{path} ({ex.Message})");
                info($"Rollback: could not remove '{path}': {ex.Message}");
            }
        }

        // Read back: no created node may resolve, the master must list what it listed before.
        var stillPresent = new List<string>();
        IReadOnlyList<string> after = [];
        string? readBackError = null;
        try
        {
            stillPresent.AddRange(created.Where(p => tree.Lookup(p) is not null));
            ITreeNode master = tree.Lookup(masterPath)
                ?? throw new InvalidOperationException($"master '{masterPath}' not found");
            after = SnapshotChildren(master);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            readBackError = ex.Message;
        }

        return new ApplyRollbackResult(masterPath, created, removed, failed, stillPresent,
            masterChildrenBefore, after, readBackError);
    }

    private static bool IsBelow(string path, string ancestor) =>
        ancestor.Length > 0 && path.Length > ancestor.Length + 1 &&
        path.StartsWith(ancestor + "^", StringComparison.OrdinalIgnoreCase);
}

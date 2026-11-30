using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SourceGit.Models;
using SourceGit.Views;

internal static partial class Program
{
    private static void TestNulSeparatedStatusMerge()
    {
        var seed = NewRepository("status parsing submodule");
        Git(seed, "commit", "--allow-empty", "-m", "old pointer");
        var oldPointer = Git(seed, "rev-parse", "HEAD");
        var path = NewRepository("nul status merge");
        const string oldName = "old \u6587\u4ef6.txt";
        const string newName = "new \u6587\u4ef6.txt";
        File.WriteAllText(Path.Combine(path, oldName), "unchanged rename content\n");
        File.WriteAllText(Path.Combine(path, "tracked change.txt"), "before\n");
        Git(path, "-c", "protocol.file.allow=always", "submodule", "add", seed, "module with spaces");
        Git(path, "add", ".");
        Git(path, "commit", "-m", "base");
        var basis = Git(path, "rev-parse", "HEAD");
        Git(path, "commit", "--allow-empty", "-m", "amend target");
        Git(path, "mv", oldName, newName);
        File.WriteAllText(Path.Combine(path, "tracked change.txt"), "staged\n");
        File.WriteAllText(Path.Combine(path, "untracked \u6587\u4ef6.txt"), "new\n");
        Git(seed, "commit", "--allow-empty", "-m", "new pointer");
        var newPointer = Git(seed, "rev-parse", "HEAD");
        var module = Path.Combine(path, "module with spaces");
        Git(module, "fetch", "origin");
        Git(module, "checkout", newPointer);
        Git(path, "add", "--", "tracked change.txt", "module with spaces");
        File.AppendAllText(Path.Combine(path, "tracked change.txt"), "unstaged\n");

        foreach (var cache in new[] { true, false })
        {
            var query = new SourceGit.Commands.QueryLocalChanges(path, useUntrackedCache: cache);
            var changes = Wait(query.GetResultAsync());
            var renamed = changes.Single(c => c.Path == newName);
            Check(query.Args.Contains("--porcelain=v2 -z") && query.Args.Contains("core.untrackedCache=true") == cache,
                "Porcelain v2 preserves the fork's optional untracked-cache switch");
            Check(renamed.Index == ChangeState.Renamed && renamed.OriginalPath == oldName,
                "Status preserves exact Unicode and spaced rename paths without quotes or escape sequences");
            Check(changes.Single(c => c.Path == "tracked change.txt") is { Index: ChangeState.Modified, WorkTree: ChangeState.Modified } &&
                changes.Single(c => c.Path == "untracked \u6587\u4ef6.txt").WorkTree == ChangeState.Untracked,
                "NUL-separated status retains staged/unstaged combinations and untracked Unicode names");
        }
        Check(Wait(new SourceGit.Commands.QueryLocalChanges(path, includeUntracked: false).GetResultAsync()).All(c => c.WorkTree != ChangeState.Untracked),
            "Tracked-only scans retain their no-untracked behavior after the format change");
        for (var i = 0; i < 24; i++)
        {
            using var cancellation = new CancellationTokenSource();
            var query = new SourceGit.Commands.QueryLocalChanges(path) { CancellationToken = cancellation.Token };
            var pending = query.GetResultAsync();
            if (i % 3 == 0)
                Wait(pending);
            else if (i % 3 == 1)
                Thread.Sleep(2);
            cancellation.Cancel();
            Wait(pending);
            Check(pending.IsCompletedSuccessfully, "Canceling status queries during output, process exit or after disposal never escapes into repository close: " + i);
        }
        var compared = Wait(new SourceGit.Commands.CompareRevisions(path, "HEAD", "").ReadAsync());
        Check(compared.Single(c => c.Path == newName).OriginalPath == oldName,
            "Revision comparison uses NUL-separated rename paths");
        Check(compared.Single(c => c.Path == "module with spaces") is { IsSubmodulePointerChange: true } pointer &&
            pointer.IndexSubmodulePointerOldSHA == oldPointer && pointer.IndexSubmodulePointerNewSHA == newPointer,
            "Merged revision comparison preserves the fork's submodule pointer metadata");
        Check(Wait(new SourceGit.Commands.CompareRevisions(path, "HEAD", "", newName).ReadAsync()).Single().Path == newName,
            "Path-scoped revision comparison also accepts spaced Unicode paths");

        var sync = new SourceGit.Commands.QueryStagedChangesWithAmend(path).GetResult();
        var asyncChanges = Wait(new SourceGit.Commands.QueryStagedChangesWithAmend(path).GetResultAsync());
        Check(sync.Count == 3 && sync.OrderBy(c => c.Path).Select(c => (c.Path, c.OriginalPath, c.Index))
            .SequenceEqual(asyncChanges.OrderBy(c => c.Path).Select(c => (c.Path, c.OriginalPath, c.Index))),
            "Sync and customized async amend queries agree after both adopt -z");
        Check(asyncChanges.Single(c => c.Path == newName) is { Index: ChangeState.Renamed, OriginalPath: oldName } &&
            asyncChanges.All(c => c.DataForAmend?.ParentSHA == basis),
            "Async amend preserves rename origins and parent metadata used for unstaging");

        var parser = typeof(SourceGit.Commands.QueryLocalChanges).GetMethod("ParseLine", BindingFlags.NonPublic | BindingFlags.Static);
        foreach (var special in new[] { "arrow -> name.txt", "quoted\"name.txt", "tab\tname.txt", "line\nname.txt" })
        {
            object[] args = { "1 M. N... 100644 100644 100644 " + basis + " " + basis + " " + special, false };
            var change = (Change)parser.Invoke(null, args);
            Check(change.Path == special && change.Index == ChangeState.Modified,
                "Status parsing does not reinterpret arrows, quotes, tabs or newlines inside a path");
        }
        foreach (var (status, reason) in new[]
        {
            ("DD", ConflictReason.BothDeleted), ("AU", ConflictReason.AddedByUs), ("UD", ConflictReason.DeletedByThem),
            ("UA", ConflictReason.AddedByThem), ("DU", ConflictReason.DeletedByUs), ("AA", ConflictReason.BothAdded), ("UU", ConflictReason.BothModified),
        })
        {
            object[] args = { $"u {status} N... 100644 100644 100644 100644 {basis} {basis} {basis} conflict file.txt", false };
            var change = (Change)parser.Invoke(null, args);
            Check(change.Path == "conflict file.txt" && change.IsConflicted && change.ConflictReason == reason,
                "Porcelain v2 preserves conflict classification: " + status);
        }
    }

    private static void TestUnsetUpstreamMenuMerge()
    {
        var path = NewRepository("unset upstream menu");
        Git(path, "commit", "--allow-empty", "-m", "base");
        Git(path, "remote", "add", "upstream", path);
        Git(path, "update-ref", "refs/remotes/upstream/main", "HEAD");
        Git(path, "branch", "--set-upstream-to=upstream/main", "main");
        var repo = Open(path);
        var tree = new BranchTree { DataContext = repo };
        try
        {
            foreach (var gone in new[] { false, true })
            {
                if (gone)
                {
                    Git(path, "config", "branch.main.remote", "upstream");
                    Git(path, "config", "branch.main.merge", "refs/heads/missing");
                    Wait(InvokeTask(repo, "RefreshBranchesAsync"));
                }
                var branch = repo.Branches.Single(b => b.IsCurrent);
                var menu = (ContextMenu)Invoke(tree, "CreateContextMenuForLocalBranch", repo, branch);
                var label = SourceGit.App.Text("BranchCM.UnsetUpstream", "upstream/" + (gone ? "missing" : "main"));
                var unset = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, label));
                Check(unset.IsEnabled, "Unset Upstream is available for both existing and gone tracking refs");
                unset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var log = repo.Logs[0];
                WaitUntil(() => log.IsComplete, "Unset upstream did not finish");
                Check(log.IsSuccessful, "Unset Upstream records a successful Git command");
                Wait(InvokeTask(repo, "RefreshBranchesAsync"));
                Check(string.IsNullOrEmpty(repo.Branches.Single(b => b.IsCurrent).Upstream) &&
                    Git(path, "rev-parse", "refs/heads/main") == Git(path, "rev-parse", "refs/remotes/upstream/main"),
                    "Unset Upstream clears tracking without deleting or moving local or remote branches");
                var updated = (ContextMenu)Invoke(tree, "CreateContextMenuForLocalBranch", repo, repo.Branches.Single(b => b.IsCurrent));
                Check(!updated.Items.OfType<MenuItem>().Any(i => Equals(i.Header, label)), "Unset Upstream disappears once tracking is removed");
            }
        }
        finally { repo.Close(); }
    }
}

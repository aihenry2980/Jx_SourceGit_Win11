using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestFlowAndPresets()
    {
        var path = NewRepository("checked files");
        var child = NewRepository("draft source");
        File.WriteAllText(Path.Combine(child, "file.txt"), "before");
        Git(child, "add", ".");
        Git(child, "commit", "-m", "child");
        Git(path, "-c", "protocol.file.allow=always", "submodule", "add", child, "lib");
        foreach (var file in new[] { "part.txt", "file[1].txt", "file1.txt", "old.txt", "gone.txt" })
            File.WriteAllText(Path.Combine(path, file), file == "old.txt" ? "rename source" : "before");
        Git(path, "add", ".");
        Git(path, "commit", "-m", "root");
        Git(path, "branch", "release/test");
        File.WriteAllText(Path.Combine(path, "lib", "file.txt"), "child changes");
        File.WriteAllText(Path.Combine(path, "part.txt"), "staged version");
        Git(path, "add", "part.txt");
        File.WriteAllText(Path.Combine(path, "part.txt"), "unstaged version");
        File.WriteAllText(Path.Combine(path, "file[1].txt"), "checked");
        File.WriteAllText(Path.Combine(path, "file1.txt"), "unchecked");
        Git(path, "mv", "old.txt", "renamed file.txt");
        Git(path, "rm", "gone.txt");
        var remote = Path.Combine(_root, "retry.git");
        Git(path, "remote", "add", "origin", remote);
        var repo = Open(path);
        var flow = repo.SubmoduleCommitFlow;
        void Scan()
        {
            Wait(flow.RefreshAsync());
            for (var i = 0; i < 150 && flow.IsLoading; i++)
                PumpFor(40);
            Check(!flow.IsLoading, "Commit Flow completes its repository scan");
        }
        try
        {
            Scan();
            var root = flow.Nodes.Single(n => n.Depth == 0);
            var lib = flow.Nodes.Single(n => n.DisplayPath == "lib");
            flow.SelectedNode = root;
            PumpFor(80);
            flow.CommitMessage = "root draft";
            flow.SelectedNode = lib;
            PumpFor(80);
            flow.CommitMessage = "module draft";
            flow.SelectedNode = root;
            PumpFor(80);
            Check(flow.CommitMessage == "root draft", "Switching nodes preserves the root draft");
            Scan();
            flow.SelectedNode = flow.Nodes.Single(n => n.DisplayPath == "lib");
            PumpFor(80);
            Check(flow.CommitMessage == "module draft", "Refreshing and reselecting preserves the module draft");
            flow.SelectedNode = flow.Nodes.Single(n => n.Depth == 0);
            PumpFor(80);
            foreach (var change in flow.Changes)
                change.IsCommitFlowIncluded = change.Path is "file[1].txt" or "renamed file.txt" or "gone.txt";
            flow.NotifyCommitIncludeChanged();
            Check(flow.CommitMessage == "root draft" && flow.CommitButtonText == "Commit Checked (3)", "Checkbox changes preserve handwritten text and suppress Next for partial commits");
            Wait(flow.CommitSelectedNodeAsync());
            Check(Git(path, "log", "-1", "--format=%s") == "root draft", "Commit Flow commits the current draft");
            Check(Git(path, "show", "HEAD:file[1].txt") == "checked" && Git(path, "show", "HEAD:file1.txt") == "before",
                "Literal path selection cannot capture a wildcard neighbor");
            Check(Git(path, "ls-tree", "--name-only", "HEAD", "old.txt", "renamed file.txt", "gone.txt") == "renamed file.txt",
                "Checked rename and staged deletion are committed together");
            Check(Git(path, "show", ":part.txt") == "staged version" && Git(path, "show", "HEAD:part.txt") == "before" &&
                File.ReadAllText(Path.Combine(path, "part.txt")) == "unstaged version", "Excluded partial staging survives with both versions intact");
            Check(flow.SelectedNode.Depth == 0 && flow.SelectedNode.ChangeCount == 2 && flow.Changes.Count == 2 &&
                flow.SelectedNode.State == SubmoduleCommitFlowNodeState.HasChanges && flow.IncludedChangeCount == 0,
                "Partial commit stays on the current repository with accurate unchecked leftovers");
            Check(repo.UIStates.CommitFlowDrafts.Count == 1 && repo.UIStates.CommitFlowDrafts.Values.Single() == "module draft",
                "Only the committed draft is cleared");

            File.WriteAllText(Path.Combine(path, "new file.txt"), "new");
            flow.IncludeUntrackedChanges = true;
            Scan();
            flow.SelectedNode = flow.Nodes.Single(n => n.Depth == 0);
            PumpFor(100);
            flow.IncludeAllSelectedNodeChanges();
            flow.CommitMessage = "keep this draft";
            Git(path, "config", "user.name", "");
            Wait(flow.CommitSelectedNodeAsync());
            Check(Git(path, "status", "--porcelain", "--", "new file.txt").StartsWith("??") &&
                Git(path, "show", ":part.txt") == "staged version" && flow.CommitMessage == "keep this draft",
                "Rejected commit restores untracked files and preserves existing staging and draft");
            Git(path, "config", "user.name", "Regression");
            flow.SelectedNode.PushRemote = "origin";
            flow.SelectedNode.PushRemoteBranch = "main";
            flow.CommitMessage = "retry fixture";
            Wait(flow.CommitAndPushSelectedNodeAsync());
            var committed = Git(path, "rev-parse", "HEAD");
            Check(Git(path, "show", "HEAD:new file.txt") == "new", "Untracked checked files are committed");
            Check(!flow.IsToastVisible && flow.SelectedNode.Depth == 0 && flow.SelectedNode.State == SubmoduleCommitFlowNodeState.PushFailed &&
                flow.CanRetryPush && !flow.CanCommitSelectedNode, "Failed push stays on the committed repository without inviting a second commit");
            var window = new Window { Width = 980, Height = 760, Content = new SourceGit.Views.SubmoduleCommitFlow { DataContext = flow } };
            window.Show();
            PumpFor(100);
            CaptureUxFrame(window, "pending-push");
            window.Close();
            Git(path, "init", "--bare", remote);
            Git(path, "switch", "-c", "other");
            Wait(flow.RetryPushAsync());
            Check(flow.HasPendingPush && Git(remote, "branch", "--list").Length == 0, "Retry refuses a different branch even at the same SHA");
            Git(path, "switch", "main");
            Git(path, "commit", "--allow-empty", "-m", "another commit");
            Wait(flow.RetryPushAsync());
            Check(flow.HasPendingPush && Git(remote, "branch", "--list").Length == 0, "Retry refuses a newer SHA on the same branch");
            Git(path, "update-ref", "refs/heads/main", committed, Git(path, "rev-parse", "HEAD"));
            Wait(flow.RetryPushAsync());
            Check(!flow.HasPendingPush && Git(remote, "rev-parse", "refs/heads/main") == committed &&
                Git(path, "rev-parse", "HEAD") == committed, "Retry only pushes the original commit to the original target");

            var draft = repo.PresetBranchFilterDraft;
            draft.ExactInput = "main";
            draft.ContainsInput = "release/";
            draft.ExcludeInput = "other";
            draft.SavePreset(" Daily ");
            draft.ExactNames = "release/test";
            draft.ContainsPatterns = draft.ExcludeNames = "";
            draft.SavePreset("Release");
            repo.SetPresetBranchFilterMode(true);
            draft.LoadPreset(draft.FindPreset("daily"));
            Check(!repo.IsShowingAllBranches && draft.ExactNames == "main" && draft.ContainsPatterns == "release/" &&
                draft.ExcludeNames == "other" && draft.MatchingPresetName == "Daily" && !draft.HasChanges,
                "Preset restores the three confirmed rules and immediately leaves Show All mode");
            Check(repo.UIStates.HistoryFilters.Any(f => f.Pattern == "refs/heads/release/test"), "Preset switch updates the real graph filters");
            var view = new SourceGit.Views.Repository { DataContext = repo };
            window = new Window { Width = 1080, Height = 780, Content = view };
            window.Show();
            var button = view.FindControl<Button>("BranchPresetsButton");
            button.Flyout.ShowAt(button);
            PumpFor(120);
            var panel = (Control)((Flyout)button.Flyout).Content;
            var input = panel.GetVisualDescendants().OfType<TextBox>().Single();
            input.Text = "Compare";
            PumpFor(40);
            var save = panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, SourceGit.App.Text("Save")));
            Check(save.IsEnabled, "A non-blank preset name enables Save");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpFor(80);
            Check(draft.FindPreset("Compare") != null && !button.Flyout.IsOpen, "Save from the actual flyout creates a named preset");
            draft.DeletePreset(draft.FindPreset("Compare"));
            button.Flyout.ShowAt(button);
            PumpFor(80);
            var item = panel.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is SourceGit.Models.BranchFilterPreset { Name: "Release" });
            CaptureUxFrame(window, "preset-menu");
            item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(draft.ExactNames == "release/test" && draft.ContainsPatterns.Length == 0 && draft.ExcludeNames.Length == 0,
                "Clicking a preset in the sidebar replaces rather than merges rules");
            draft.SavePreset("RELEASE");
            Check(draft.Presets.Count == 2, "Overwriting a preset does not create case duplicates");
            draft.DeletePreset(draft.FindPreset("Release"));
            Check(draft.Presets.Count == 1 && draft.ExactNames == "release/test", "Removing a preset leaves the active rules untouched");
            window.Close();
        }
        finally { repo.Close(); }
        Check(File.ReadAllText(Path.Combine(path, ".git", "sourcegit.settings")).Contains("Daily"), "Presets are persisted in repository settings");
        var reopened = Open(path);
        try
        {
            Check(reopened.UIStates.CommitFlowDrafts.Values.Contains("module draft"), "An unrelated draft survives closing and reopening");
        }
        finally { reopened.Close(); }
    }
}

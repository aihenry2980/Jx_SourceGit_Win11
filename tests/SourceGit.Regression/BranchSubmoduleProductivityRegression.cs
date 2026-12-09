using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestBranchSubmoduleProductivity()
    {
        TestFilterDoubleBackspace();
        var leaf = NewRepository("recursive branch leaf");
        Git(leaf, "commit", "--allow-empty", "-m", "Initial");
        var middle = NewRepository("recursive branch middle");
        Git(middle, "-c", "protocol.file.allow=always", "submodule", "add", leaf, "deep/child");
        Git(middle, "commit", "-am", "Add nested module");
        var path = NewRepository("recursive branch root");
        Git(path, "-c", "protocol.file.allow=always", "submodule", "add", middle, "packages/module");
        Git(path, "-c", "protocol.file.allow=always", "submodule", "add", leaf, "packages/other module");
        Git(path, "commit", "-am", "Add modules");
        Git(path, "-c", "protocol.file.allow=always", "submodule", "update", "--init", "--recursive");
        Git(path, "branch", "feature/develop/root");
        Git(Path.Combine(path, "packages/module"), "branch", "feature/Develop/middle");
        Git(Path.Combine(path, "packages/module/deep/child"), "branch", "Feature/Dev_Lop/leaf");
        Git(Path.Combine(path, "packages/other module"), "branch", "feature/DEVELOP/sibling");
        Git(path, "update-ref", "refs/remotes/upstream/develop", "HEAD");
        foreach (var name in new[] { "missing", "broken" })
        {
            Git(path, "config", "-f", ".gitmodules", $"submodule.{name}.path", name);
            Git(path, "config", "-f", ".gitmodules", $"submodule.{name}.url", leaf);
            Directory.CreateDirectory(Path.Combine(path, name));
        }
        File.WriteAllText(Path.Combine(path, "broken/.git"), "gitdir: unavailable-git-directory");
        var repo = Open(path);
        try
        {
            TestRecursiveBranchSearch(repo);
            TestSubmoduleMultiOpen(repo);
        }
        finally { repo.Close(); }
    }

    private static void TestFilterDoubleBackspace()
    {
        var path = NewRepository("double backspace rules");
        Git(path, "commit", "--allow-empty", "-m", "Initial");
        var repo = Open(path);
        var view = new SourceGit.Views.Repository { DataContext = repo };
        var window = new Window { Content = view, Width = 1100, Height = 760 };
        void Down() => window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        void Up() => window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        void Press() { Down(); Up(); }
        try
        {
            window.Show();
            PumpFor(100);
            foreach (var (name, property) in new[]
            {
                ("PresetBranchExactNameInputBox", nameof(PresetBranchFilterDraft.ExactNames)),
                ("PresetBranchContainsPatternInputBox", nameof(PresetBranchFilterDraft.ContainsPatterns)),
                ("PresetBranchExcludeNameInputBox", nameof(PresetBranchFilterDraft.ExcludeNames)),
            })
            {
                var draft = repo.PresetBranchFilterDraft;
                var rules = typeof(PresetBranchFilterDraft).GetProperty(property);
                rules.SetValue(draft, "first\nsecond\nlast");
                var box = view.FindControl<TextBox>(name);
                box.Text = "";
                box.Focus();
                Press();
                Check((string)rules.GetValue(draft) == "first\nsecond\nlast", "A single Backspace never removes a filter chip: " + name);
                Press();
                Check((string)rules.GetValue(draft) == "first\nsecond", "Two real Backspace presses remove exactly the newest chip: " + name);
                Down();
                for (var i = 0; i < 8; i++) Down();
                Up();
                Check((string)rules.GetValue(draft) == "first\nsecond", "Holding Backspace cannot auto-repeat chip deletion: " + name);
                Invoke(view, "ResetPresetBranchBackspace");
                box.Text = "x";
                box.CaretIndex = 1;
                Press();
                Press();
                Check(string.IsNullOrEmpty(box.Text) && (string)rules.GetValue(draft) == "first\nsecond", "Deleting the last typed character does not count as the first empty Backspace: " + name);
                Invoke(view, "ResetPresetBranchBackspace");
                Press();
                PumpFor(550);
                Press();
                Check((string)rules.GetValue(draft) == "first\nsecond", "Two Backspaces outside the double-press interval do not remove a chip: " + name);
                Invoke(view, "ResetPresetBranchBackspace");
                window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.Control);
                window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.Control);
                Check((string)rules.GetValue(draft) == "first\nsecond", "Modified Backspace keeps normal editing semantics: " + name);
                Invoke(view, "ResetPresetBranchBackspace");
                Press();
                view.FindControl<Button>("ApplyPresetBranchFilterButton").Focus();
                box.Focus();
                Press();
                Check((string)rules.GetValue(draft) == "first\nsecond", "Moving focus breaks the Backspace double-press sequence: " + name);
            }
            Check(view.FindControl<Button>("FindBranchesRecursivelyButton").IsEffectivelyVisible,
                "Recursive branch search has a compact visible entry beside the sidebar filter");
            CaptureUxFrame(window, "branch-filter-double-backspace");
            view.FindControl<TextBox>("SidebarFilterInput").Text = "main";
            view.FindControl<Button>("FindBranchesRecursivelyButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var search = _lifetime.Windows.OfType<SourceGit.Views.FindBranchesRecursively>().Single();
            try
            {
                var vm = (FindBranchesRecursively)search.DataContext;
                WaitUntil(() => !vm.IsSearching, "Search entry did not finish its initial scan.");
                Check(vm.SearchText == "main" && vm.VisibleResults.Any(result => result.Name == "main"),
                    "The real sidebar action opens recursive search with the current query and starts scanning");
            }
            finally { search.Close(); }
        }
        finally { window.Close(); repo.Close(); }
    }

    private static void TestRecursiveBranchSearch(Repository repo)
    {
        var status = Git(repo.FullPath, "status", "--porcelain=v2");
        var head = Git(repo.FullPath, "rev-parse", "HEAD");
        using var vm = new FindBranchesRecursively(repo, "dvlp");
        var pending = vm.SearchAsync();
        Check(vm.IsSearching, "Recursive branch search reports activity immediately");
        Wait(pending);
        foreach (var path in new[] { ".", "packages/module", "packages/module/deep/child", "packages/other module" })
            Check(vm.VisibleResults.Any(result => result.RelativePath == path), "Abbreviated branch search reaches repository: " + path);
        Check(vm.VisibleResults.Any(result => !result.Branch.IsLocal && result.Name == "upstream/develop"),
            "Recursive branch search includes remote-tracking branches without fetching");
        Check(vm.VisibleResults.All(result => result.RelativePath is not "missing" and not "broken") && vm.Errors.Contains("broken"),
            "Missing modules never inherit parent branches and invalid Git directories report partial failure");
        vm.SearchText = "Feature/Dev_Lop/leaf";
        Check(vm.VisibleResults.Count == 1 && vm.VisibleResults[0].RelativePath == "packages/module/deep/child",
            "Live search retains the owning repository for identical and nested branch names");
        vm.SearchText = "no-such-branch";
        Check(vm.IsEmpty, "No-match search has an explicit empty state");
        vm.SearchText = "develop";
        Check(vm.VisibleResults.Count >= 4, "Changing search text filters the cached result without rescanning repositories");

        var oldTheme = Application.Current.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var width in new[] { 460, 900 })
            {
                Application.Current.RequestedThemeVariant = theme;
                var window = new SourceGit.Views.FindBranchesRecursively { Width = width };
                try
                {
                    window.Show();
                    window.DataContext = vm;
                    WaitUntil(() => !vm.IsSearching, "Search window did not finish scanning.");
                    PumpFor(100);
                    var list = window.FindControl<ListBox>("ResultsList");
                    Check(list.Bounds.Width > 0 && list.Bounds.Width <= window.Bounds.Width && vm.VisibleResults.Count >= 4,
                        $"Recursive search results fit and remain usable: {theme}/{width}");
                    CaptureUxFrame(window, $"recursive-branch-search-{theme}-{width}");
                }
                finally { window.DataContext = null; window.Close(); }
            }
        }
        finally { Application.Current.RequestedThemeVariant = oldTheme; }
        using var cancel = new FindBranchesRecursively(repo);
        pending = cancel.SearchAsync();
        cancel.Cancel();
        Wait(pending);
        Check(!cancel.IsSearching && cancel.Status.Contains("Canceled"), "Recursive search cancellation completes without blocking the UI");
        pending = cancel.SearchAsync();
        cancel.Dispose();
        Wait(pending);
        Check(pending.IsCompletedSuccessfully, "Closing recursive search while Git is running invalidates pending UI updates safely");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            Wait(new SourceGit.Commands.QuerySubmodules(repo.FullPath, int.MaxValue, false) { CancellationToken = canceled.Token }.GetResultAsync());
            throw new Exception("Canceled submodule discovery unexpectedly succeeded.");
        }
        catch (OperationCanceledException) { Check(true, "Recursive submodule discovery honors its cancellation token"); }
        Check(Git(repo.FullPath, "rev-parse", "HEAD") == head && Git(repo.FullPath, "status", "--porcelain=v2") == status,
            "Recursive branch search never checks out, stages, initializes or changes the working tree");
    }

    private static void TestSubmoduleMultiOpen(Repository repo)
    {
        var field = typeof(SourceGit.App).GetField("_launcher", BindingFlags.NonPublic | BindingFlags.Instance);
        var previous = field.GetValue(Application.Current);
        var workspace = Preferences.Instance.GetActiveWorkspace();
        var saved = workspace.Repositories.ToArray();
        var index = workspace.ActiveIdx;
        workspace.Repositories.Clear();
        var launcher = new Launcher(null);
        var root = new LauncherPage(new RepositoryNode { Id = repo.FullPath, Name = "Multi-open root", IsRepository = true }, repo);
        launcher.Pages.Add(root);
        launcher.ActivePage = root;
        field.SetValue(Application.Current, launcher);
        var sidebar = new SourceGit.Views.SubmodulesView { DataContext = repo };
        var window = new Window { Content = sidebar, Width = 380, Height = 340 };
        var modules = new List<Submodule>
        {
            new() { Path = "packages/module", Status = SubmoduleStatus.Normal, AccentColor = 0xFF0EA5A4, CheckedOutBranch = "main" },
            new() { Path = "packages/other module", Status = SubmoduleStatus.Normal, AccentColor = 0xFF4866CC, CheckedOutBranch = "main" },
            new() { Path = "missing", Status = SubmoduleStatus.NotInited, AccentColor = 0xFFF7630C },
            new() { Path = "empty directory", Status = SubmoduleStatus.Unknown, AccentColor = 0xFF777777 },
        };
        Directory.CreateDirectory(Path.Combine(repo.FullPath, "empty directory"));
        try
        {
            window.Show();
            foreach (var treeMode in new[] { true, false })
            {
                sidebar.Content = treeMode ? SubmoduleCollectionAsTree.Build(modules, null) : new SubmoduleCollectionAsList { Submodules = modules };
                if (sidebar.Content is SubmoduleCollectionAsTree tree)
                    while (tree.Rows.FirstOrDefault(node => node.HasChildren && !node.IsExpanded) is { } node)
                        sidebar.ToggleNodeIsExpanded(node);
                PumpFor(100);
                var list = sidebar.GetVisualDescendants().OfType<ListBox>().Single();
                Check(list.SelectionMode.HasFlag(SelectionMode.Multiple), "Submodule selection supports Ctrl+click: tree=" + treeMode);
                var rows = list.Items.Cast<object>().Where(item => item is Submodule || item is SubmoduleTreeNode { Module: not null }).ToArray();
                foreach (var row in rows)
                {
                    var container = list.ContainerFromItem(row);
                    var position = container.TranslatePoint(new Point(70, container.Bounds.Height / 2), window).Value;
                    window.MouseDown(position, MouseButton.Left, RawInputModifiers.Control);
                    window.MouseUp(position, MouseButton.Left, RawInputModifiers.Control);
                }
                Check(list.SelectedItems.Count == 4, "Real Ctrl+click preserves multiple submodule selections: tree=" + treeMode);
                if (treeMode)
                    list.SelectedItems.Add(list.Items.OfType<SubmoduleTreeNode>().Single(node => node.IsFolder));
                list.Focus();
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                WaitUntil(() => launcher.Pages.Count(page => page.Data is Repository && page != root) == 2, "Enter did not open both initialized submodules.");
                Check(launcher.Pages.Where(page => page != root && page.Data is Repository).All(page => !page.Node.Id.EndsWith("/missing")),
                    "Enter opens all selected initialized modules and ignores folders and uninitialized entries: tree=" + treeMode);
                Check(launcher.Pages.All(page => !page.Node.Id.EndsWith("/empty directory")),
                    "Unknown-status modules without Git metadata cannot open their parent repository under a false path: tree=" + treeMode);
                Check(sidebar.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("module", StringComparison.Ordinal) == true ||
                    text.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Any(run => run.Text?.Contains("module", StringComparison.Ordinal) == true) == true),
                    "Multi-selection keeps submodule names visible: tree=" + treeMode);
                CaptureUxFrame(window, "submodule-multi-selection-" + treeMode);
            }
        }
        finally
        {
            window.Close();
            PumpFor(100);
            foreach (var page in launcher.Pages.Where(page => page != root).ToArray())
                if (page.Data is Repository opened) opened.Close();
            field.SetValue(Application.Current, previous);
            workspace.Repositories.Clear();
            workspace.Repositories.AddRange(saved);
            workspace.ActiveIdx = index;
        }
    }
}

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
            Check(view.FindControl<Button>("FindBranchesRecursivelyButton") == null,
                "Recursive branch search is no longer embedded in the sidebar filter");
            CaptureUxFrame(window, "branch-filter-double-backspace");
            view.FindControl<TextBox>("SidebarFilterInput").Text = "main";
            var sidebar = repo.VisibleSubmodules;
            var toolbar = new SourceGit.Views.RepositoryToolbar { DataContext = repo };
            var toolbarWindow = new Window { Content = toolbar, Width = 1200, Height = 160 };
            try
            {
                toolbarWindow.Show();
                PumpFor(50);
                toolbar.FindControl<Button>("FindBranchesRecursivelyButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var search = _lifetime.Windows.OfType<SourceGit.Views.FindBranchesRecursively>().Single();
                try
                {
                    var vm = (FindBranchesRecursively)search.DataContext;
                    PumpFor(100);
                    Check(string.IsNullOrEmpty(vm.SearchText) && !vm.IsSearching && vm.VisibleResults.Count == 0 && string.IsNullOrEmpty(vm.Status),
                        "The standalone toolbar entry opens an idle search box without adopting the sidebar query or starting a scan");
                    Check(!search.FindControl<Button>("SearchButton").IsEnabled, "An empty standalone query cannot scan every branch");
                    Wait(vm.SearchAsync());
                    Check(string.IsNullOrEmpty(vm.Status) && vm.VisibleResults.Count == 0, "Programmatic empty search is also a no-op");
                    var query = search.FindControl<TextBox>("QueryBox");
                    query.Text = "main";
                    PumpFor(50);
                    Check(vm.CanSearch && !vm.IsSearching && vm.VisibleResults.Count == 0,
                        "Typing into the independent search box does not run background Git commands");
                    query.Focus();
                    search.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                    search.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                    WaitUntil(() => !vm.IsSearching && vm.VisibleResults.Count == 1, "Explicit Enter did not search the root repository.");
                    Check(vm.VisibleResults[0].HasMatch, "Enter runs the independent repository branch search");
                    query.Text = "no-such-branch";
                    var previousResults = vm.VisibleResults;
                    PumpFor(50);
                    Check(ReferenceEquals(previousResults, vm.VisibleResults) && vm.ResultCount.Contains("main"),
                        "Editing a completed query preserves the previous result snapshot until Search is pressed");
                    search.FindControl<Button>("SearchButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    WaitUntil(() => !vm.IsSearching, "Explicit Search did not finish.");
                    Check(vm.VisibleResults.Single().State == RepositoryBranchSearchState.NotFound,
                        "Search button reports that the repository does not contain the requested branch");
                    Check(repo.Filter == "main" && ReferenceEquals(sidebar, repo.VisibleSubmodules),
                        "Opening, typing and searching leave the existing sidebar filter and submodule collection unchanged");
                }
                finally { search.Close(); }
            }
            finally { toolbarWindow.Close(); }
        }
        finally { window.Close(); repo.Close(); }
    }

    private static void TestRecursiveBranchSearch(Repository repo)
    {
        var status = Git(repo.FullPath, "status", "--porcelain=v2");
        var head = Git(repo.FullPath, "rev-parse", "HEAD");
        using var watcherLock = repo.LockWatcher();
        var originalFilter = repo.Filter;
        repo.Filter = "sidebar-only-unrelated-filter";
        repo.RefreshSubmodules();
        PumpFor(50);
        WaitUntil(() => !repo.IsSubmodulesLoading, "Sidebar submodules did not finish loading.");
        var sidebar = repo.VisibleSubmodules;
        var sidebarModules = repo.Submodules;
        var filter = repo.Filter;
        using var vm = new FindBranchesRecursively(repo, "dvlp");
        Check(!vm.IsSearching && vm.VisibleResults.Count == 0, "Constructing a recursive search model does not index any branches");
        var pending = vm.SearchAsync();
        Check(vm.IsSearching, "Recursive branch search reports activity immediately");
        Wait(pending);
        foreach (var path in new[] { ".", "packages/module", "packages/module/deep/child", "packages/other module" })
            Check(vm.VisibleResults.Any(result => result.RelativePath == path && result.HasMatch), "Abbreviated branch search reaches repository: " + path);
        Check(vm.VisibleResults.Single(result => result.RelativePath == ".").Matches.Contains("upstream/develop"),
            "Recursive branch search includes remote-tracking branches without fetching");
        Check(vm.VisibleResults.Single(result => result.RelativePath == "missing").State == RepositoryBranchSearchState.Uninitialized &&
            vm.VisibleResults.Single(result => result.RelativePath == "broken").State == RepositoryBranchSearchState.Failed && vm.Errors.Contains("broken"),
            "Uninitialized and broken repositories have distinct results and are never mislabeled as no match");
        Check(vm.VisibleResults.Count == 6 && vm.VisibleResults[0].RelativePath == "." && vm.VisibleResults[1].RelativePath == "packages/module" &&
            vm.VisibleResults[2].RelativePath == "packages/module/deep/child", "Results have one row per repository in superproject-to-submodule order");
        var rootResult = vm.VisibleResults[0];
        var middleResult = vm.VisibleResults[1];
        var nestedResult = vm.VisibleResults[2];
        Check(rootResult.Depth == 0 && !rootResult.IsSubmodule && rootResult.ParentRelativePath == null &&
            middleResult.Depth == 1 && middleResult.ParentRelativePath == "." && middleResult.RepositoryLabel == "packages/module" &&
            nestedResult.Depth == 2 && nestedResult.ParentRelativePath == "packages/module" && nestedResult.RepositoryLabel == "deep/child",
            "Search hierarchy follows repository ownership, not directory segments, and labels paths relative to the parent repository");
        Check(vm.VisibleResults.Single(result => result.RelativePath == "packages/other module").Depth == 1 &&
            vm.VisibleResults.Single(result => result.RelativePath == "missing").Depth == 1 &&
            vm.VisibleResults.Single(result => result.RelativePath == "broken").Depth == 1,
            "Siblings, skipped submodules and failed repositories keep the correct hierarchy");
        Check(nestedResult.HierarchyIndent.Left > middleResult.HierarchyIndent.Left &&
            middleResult.HierarchyIndent.Left > rootResult.HierarchyIndent.Left,
            "Each nested repository receives a distinct visual indentation");
        var snapshot = vm.VisibleResults;
        vm.SearchText = "Feature/Dev_Lop/leaf";
        Check(ReferenceEquals(snapshot, vm.VisibleResults), "Editing a branch name does not refilter or index repositories automatically");
        Wait(vm.SearchAsync());
        Check(vm.VisibleResults.Count(result => result.HasMatch) == 1 &&
            vm.VisibleResults.Single(result => result.HasMatch).RelativePath == "packages/module/deep/child",
            "An explicit search identifies the nested repository containing the requested branch");
        Check(vm.VisibleResults.Count(result => result.State == RepositoryBranchSearchState.NotFound) == 3,
            "Repositories without that branch remain visible with a no-match result");
        vm.SearchText = "no-such-branch";
        Wait(vm.SearchAsync());
        Check(!vm.IsEmpty && vm.VisibleResults.Count(result => result.State == RepositoryBranchSearchState.NotFound) == 4,
            "A nonexistent branch reports no match for every searchable repository instead of hiding them");
        vm.SearchText = "develop";
        Wait(vm.SearchAsync());
        Check(vm.VisibleResults.Count == 6 && vm.VisibleResults.Count(result => result.HasMatch) == 3,
            "The independent search reports matches per repository rather than indexing every branch into the UI");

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
                    Check(list.Bounds.Width > 0 && list.Bounds.Width <= window.Bounds.Width && vm.VisibleResults.Count == 6,
                        $"Recursive search results fit and remain usable: {theme}/{width}");
                    var rows = list.GetVisualDescendants().OfType<Grid>().Where(grid =>
                        grid.DataContext is RecursiveBranchSearchResult && grid.ColumnDefinitions.Count == 6).ToArray();
                    var middleRow = rows.Single(grid => ReferenceEquals(grid.DataContext, vm.VisibleResults[1]));
                    var nestedRow = rows.Single(grid => ReferenceEquals(grid.DataContext, vm.VisibleResults[2]));
                    Check(nestedRow.TranslatePoint(default, window).Value.X > middleRow.TranslatePoint(default, window).Value.X &&
                        nestedRow.Margin == vm.VisibleResults[2].HierarchyIndent,
                        $"Rendered nested modules are indented beneath their actual parent: {theme}/{width}");
                    CaptureUxFrame(window, $"recursive-branch-search-{theme}-{width}");
                }
                finally { window.DataContext = null; window.Close(); }
            }
        }
        finally { Application.Current.RequestedThemeVariant = oldTheme; }
        using var cancel = new FindBranchesRecursively(repo, "main");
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
        Check(repo.Filter == filter && ReferenceEquals(sidebar, repo.VisibleSubmodules) && ReferenceEquals(sidebarModules, repo.Submodules),
            "Recursive repository discovery and branch queries never update the sidebar models");
        var lightweight = new SourceGit.Commands.QueryMatchingBranches(repo.FullPath, "main");
        Check(lightweight.Args.StartsWith("for-each-ref", StringComparison.Ordinal) && !lightweight.Args.Contains("committerdate") && !lightweight.Args.Contains("worktreepath"),
            "Independent search queries reference names only, without branch tracking or history metadata");
        repo.Filter = originalFilter;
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

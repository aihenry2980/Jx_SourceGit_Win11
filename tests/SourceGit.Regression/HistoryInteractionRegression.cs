using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.Views;

internal static partial class Program
{
    public class IssueBrowserProbe : DispatchProxy
    {
        public SourceGit.Native.OS.IBackend Inner;
        public List<string> Urls = [];

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == nameof(SourceGit.Native.OS.IBackend.OpenBrowser))
            {
                Urls.Add((string)args[0]);
                return null;
            }
            return method.Invoke(Inner, args);
        }
    }

    private static void TestDetachedHeadWarning()
    {
        var path = NewRepository("detached head warning");
        Git(path, "commit", "--allow-empty", "-m", "detached fixture");
        Git(path, "checkout", "--detach", "HEAD");
        var repo = Open(path);
        var view = new Histories { DataContext = repo.Histories };
        var window = new Window { Content = view, Width = 1100, Height = 560 };
        var previousTheme = Application.Current.RequestedThemeVariant;
        try
        {
            window.Show();
            PumpFor(80);
            var badge = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DetachedHeadWarning");
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current.RequestedThemeVariant = theme;
                PumpFor(50);
                Check(repo.Histories.IsDetachedHead && badge.IsEffectivelyVisible && badge.Background is ISolidColorBrush { Color: var red } && red == Color.Parse("#C62828"),
                    "Detached HEAD has an immediate red NO BRANCH tag beside GRAPH & SUBJECT: " + theme);
                Check(badge.Child is TextBlock { Text: "NO BRANCH", FontWeight: var weight } label && weight == FontWeight.Bold &&
                    label.Foreground is ISolidColorBrush { Color: var white } && white == Colors.White && label.TextLayout.Width <= label.Bounds.Width + 1,
                    "The detached warning is bold, white and fits without overlapping header text");
                CaptureUxFrame(window, "detached-head-warning-" + theme);
            }
            Git(path, "checkout", "main");
            Wait(InvokeTask(repo, "RefreshBranchesAsync"));
            PumpFor(80);
            Check(!repo.Histories.IsDetachedHead && !badge.IsEffectivelyVisible,
                "Returning to an attached branch removes the warning without reopening history");
        }
        finally { window.Close(); repo.Close(); Application.Current.RequestedThemeVariant = previousTheme; }
    }

    private static void TestFullMessageLinkActivation()
    {
        const string url = "https://example.invalid/browse/ABC-123";
        var field = typeof(SourceGit.Native.OS).GetField("_backend", BindingFlags.NonPublic | BindingFlags.Static);
        var original = (SourceGit.Native.OS.IBackend)field.GetValue(null);
        var proxy = DispatchProxy.Create<SourceGit.Native.OS.IBackend, IssueBrowserProbe>();
        var browser = (IssueBrowserProbe)proxy;
        browser.Inner = original;
        field.SetValue(null, proxy);
        var full = new CommitFullMessage { Message = "ABC-123 code" };
        full.Inlines.Add(new InlineElement(InlineElementType.Link, 0, 7, url));
        full.Inlines.Add(new InlineElement(InlineElementType.Code, 8, 4, ""));
        var message = new CommitMessagePresenter { Inlines = new InlineCollection(), FullMessage = full, Padding = new Thickness(12) };
        var window = new Window { Content = message, Width = 600, Height = 240 };
        var menuField = typeof(CommitMessagePresenter).GetField("_issueLinkMenu", BindingFlags.NonPublic | BindingFlags.Instance);
        try
        {
            window.Show();
            PumpFor(80);
            var position = message.TranslatePoint(message.TextLayout.HitTestTextPosition(3).Center + new Point(12, 12), window).Value;
            window.MouseMove(position);
            window.MouseDown(position, MouseButton.Left);
            window.MouseUp(position, MouseButton.Left);
            PumpFor(30);
            Check(browser.Urls.Count == 0 && !window.OwnedWindows.Any(), "Full commit-message Jira links also allow ordinary selection without browser prompts");
            window.MouseMove(position);
            window.MouseDown(position, MouseButton.Left, RawInputModifiers.Control);
            window.MouseUp(position, MouseButton.Left, RawInputModifiers.Control);
            PumpFor(30);
            Check(browser.Urls.SequenceEqual(new[] { url }), "Full commit-message Ctrl+click opens exactly the intended URL");
            window.MouseDown(position, MouseButton.Right);
            window.MouseUp(position, MouseButton.Right);
            PumpFor(30);
            var menu = (ContextMenu)menuField.GetValue(message);
            var go = menu?.Items.OfType<MenuItem>().SingleOrDefault(i => Equals(i.Header, "Go to URL"));
            Check(menu is { IsOpen: true } && go != null, "Full messages offer the same Go to URL command while retaining Copy Link");
            go.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PumpFor(30);
            Check(browser.Urls.SequenceEqual(new[] { url, url }), "Go to URL in full messages opens once without an extra confirmation");
            menu.Close();
            var code = message.TranslatePoint(message.TextLayout.HitTestTextPosition(10).Center + new Point(12, 12), window).Value;
            window.MouseMove(code);
            window.MouseDown(code, MouseButton.Left, RawInputModifiers.Control);
            window.MouseUp(code, MouseButton.Left, RawInputModifiers.Control);
            Check(browser.Urls.Count == 2, "Moving onto inline code never reuses the preceding Jira link target");
            window.MouseMove(position);
            window.MouseDown(position, MouseButton.Right);
            window.MouseUp(position, MouseButton.Right);
            PumpFor(30);
            menu = (ContextMenu)menuField.GetValue(message);
            message.FullMessage = new CommitFullMessage { Message = "another commit" };
            Check(menu is { IsOpen: false }, "Changing commits closes the old message's URL menu");
        }
        finally { window.Close(); field.SetValue(null, original); }
    }

    private static void TestCommitFlowExternalDiff()
    {
        var seed = NewRepository("external diff seed");
        File.WriteAllText(Path.Combine(seed, "change.txt"), "before diff\n");
        Git(seed, "add", ".");
        Git(seed, "commit", "-m", "initial");
        var path = NewRepository("external diff parent");
        Git(path, "-c", "protocol.file.allow=always", "submodule", "add", seed, "module");
        Git(path, "commit", "-am", "add module");
        var child = Path.Combine(path, "module");
        File.WriteAllText(Path.Combine(child, "change.txt"), "unstaged diff\n");
        var oldType = SourceGit.Native.OS.ExternalMergerType;
        var oldExe = SourceGit.Native.OS.ExternalMergerExecFile;
        var oldArgs = SourceGit.Native.OS.ExternalDiffArgs;
        var repo = Open(path);
        var flow = repo.SubmoduleCommitFlow;
        var view = new SubmoduleCommitFlow { DataContext = flow };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        try
        {
            SourceGit.Native.OS.ExternalMergerType = 0;
            SourceGit.Native.OS.ExternalMergerExecFile = "";
            SourceGit.Native.OS.ExternalDiffArgs = "";
            window.Show();
            foreach (var stage in new[] { "unstaged", "staged", "mixed" })
            {
                if (stage == "staged")
                    Git(child, "add", "change.txt");
                else if (stage == "mixed")
                    File.WriteAllText(Path.Combine(child, "change.txt"), "latest worktree diff\n");
                Wait(flow.RefreshAsync());
                WaitUntil(() => !flow.IsLoading && flow.Nodes.Any(n => n.DisplayPath == "module"), "The submodule status scan did not finish");
                flow.SelectedNode = flow.Nodes.Single(n => n.RepoPath.Replace('\\', '/').TrimEnd('/') == child.Replace('\\', '/'));
                WaitUntil(() => !flow.IsLoading && flow.Changes.Count == 1, "Submodule changes did not load for external diff");
                flow.SelectedChanges = [flow.Changes[0]];
                PumpFor(50);
                var button = view.FindControl<Button>("OpenExternalDiffButton");
                Check(button.IsEnabled && flow.CanOpenExternalDiff, "Commit Flow offers the default diff tool for a selected submodule file: " + stage);
                var capture = Path.Combine(_root, "external-diff-" + stage + ".txt");
                Git(child, "config", "diff.guitool", "sourcegit-regression");
                Git(child, "config", "difftool.sourcegit-regression.cmd",
                    "{ git rev-parse --show-toplevel; cat \"$LOCAL\"; cat \"$REMOTE\"; } > '" + capture.Replace('\\', '/') + "'");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() =>
                {
                    try { return File.Exists(capture) && File.ReadAllText(capture).Contains(stage == "mixed" ? "latest worktree diff" : "unstaged diff"); }
                    catch (IOException) { return false; }
                }, "The configured external diff tool did not receive both versions");
                var output = File.ReadAllText(capture);
                Check(output.Contains(child.Replace('\\', '/')) && output.Contains(stage == "mixed" ? "unstaged diff" : "before diff"),
                    "External diff uses the selected submodule directory and the correct index/HEAD baseline: " + stage);
            }
            flow.SelectedChanges = [];
            PumpFor(30);
            Check(!flow.CanOpenExternalDiff && !view.FindControl<Button>("OpenExternalDiffButton").IsEnabled,
                "No selection disables external diff rather than reusing a stale file");
            flow.SelectedChanges = [new Change { Path = "module", IsSubmodulePointerChange = true }];
            Check(!flow.CanOpenExternalDiff, "Submodule pointer rows are not sent to a file diff program");
            flow.SelectedChanges = [new Change { Path = "change.txt", WorkTree = ChangeState.Conflicted }];
            Check(!flow.CanOpenExternalDiff, "Conflicts do not accidentally invoke two-way diff instead of a merge tool");
            flow.SelectedChanges = [flow.Changes[0]];
            CaptureUxFrame(window, "commit-flow-external-diff");
        }
        finally
        {
            window.Close(); repo.Close();
            SourceGit.Native.OS.ExternalMergerType = oldType;
            SourceGit.Native.OS.ExternalMergerExecFile = oldExe;
            SourceGit.Native.OS.ExternalDiffArgs = oldArgs;
        }
    }
}

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.Views;
using Decorator = SourceGit.Models.Decorator;

internal static partial class Program
{
    private static void TestBranchMenus()
    {
        var path = NewRepository("branch menu actions");
        Git(path, "commit", "--allow-empty", "-m", "Initial");
        const string name = "benbrandt/keep-agent-versions-in-use";
        Git(path, "branch", name);
        Git(path, "branch", "origin/keep-this-local-prefix");
        foreach (var remote in new[] { "origin", "company", "upstream", "company-mirror-for-work" })
        {
            Git(path, "remote", "add", remote, path);
            Git(path, "update-ref", "refs/remotes/" + remote + "/" + name, "HEAD");
        }
        var repo = Open(path);
        var histories = new Histories { DataContext = repo.Histories };
        var tree = new BranchTree { DataContext = repo };
        var hosts = new Grid { RowDefinitions = new RowDefinitions("1,1,*") };
        Grid.SetRow(tree, 1);
        hosts.Children.Add(histories);
        hosts.Children.Add(tree);
        var window = new Window { Content = hosts, Width = 1000, Height = 640 };
        var field = typeof(SourceGit.App).GetField("_launcher", BindingFlags.NonPublic | BindingFlags.Instance);
        var previousLauncher = field.GetValue(Application.Current);
        var workspace = SourceGit.ViewModels.Preferences.Instance.GetActiveWorkspace();
        var previousRepositories = workspace.Repositories.ToArray();
        var previousIndex = workspace.ActiveIdx;
        workspace.Repositories.Clear();
        var launcher = new SourceGit.ViewModels.Launcher(null);
        var page = new SourceGit.ViewModels.LauncherPage(new SourceGit.ViewModels.RepositoryNode { Id = path }, repo);
        launcher.Pages.Add(page);
        launcher.ActivePage = page;
        field.SetValue(Application.Current, launcher);
        try
        {
            window.Show();
            var commit = Wait(new SourceGit.Commands.QuerySingleCommit(path, "HEAD").GetResultAsync());
            foreach (var branch in repo.Branches)
            {
                var decorator = new Decorator
                {
                    Name = branch.FriendlyName,
                    Type = branch.IsCurrent ? DecoratorType.CurrentBranchHead : branch.IsLocal ? DecoratorType.LocalBranchHead : DecoratorType.RemoteBranchHead,
                    Color = 0xFF744DA9,
                };
                commit.Decorators = [decorator];
                var menu = (ContextMenu)Invoke(histories, "CreateContextMenuForSingleCommit", repo, commit, false, decorator);
                var copy = menu.Items.OfType<MenuItem>().Single(item => item.Classes.Contains("copy_branch_name"));
                Check(!menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "Set as Rebase Base Branch")) &&
                    menu.Items.OfType<MenuItem>().SelectMany(item => item.Items.OfType<MenuItem>()).Count(item => Equals(item.Header, "Set as Rebase Base Branch")) == 1,
                    "Set as Rebase Base Branch remains available once in the secondary branch menu, not the top level");
                var secondary = menu.Items.OfType<MenuItem>().SelectMany(item => item.Items.OfType<MenuItem>()).ToArray();
                Check(!secondary.Any(item => item.Classes.Contains("filter_mode_switcher") || item.Classes.Contains("copy_branch_name")),
                    "Secondary menus do not repeat top-level visibility or copy actions");
                if (!branch.IsCurrent && string.IsNullOrEmpty(branch.WorktreePath))
                {
                    Check(menu.Items.OfType<MenuItem>().Select(item => item.Header).OfType<Control>()
                        .SelectMany(header => header.GetVisualDescendants().OfType<Button>()).Count(button => button.Classes.Contains("checkout_submodules_shortcut")) == 1,
                        "Each checkout row exposes exactly one combined checkout/submodule shortcut");
                    Check(!secondary.Any(item => item.Header is string header && header.StartsWith("Checkout ") && !header.Contains("worktree")),
                        "Ordinary checkout appears only at the top level, while worktree options stay available");
                }
                var preview = ((Control)copy.Header).GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("branch_name_preview"));
                Check(preview.Text == branch.Name && Equals(ToolTip.GetTip(copy), branch.Name),
                    "Copy preview and tooltip show the exact clipboard value for " + branch.FriendlyName);
                copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PumpFor(30);
                Check(Wait(window.Clipboard.TryGetTextAsync()) == branch.Name,
                    "Graph copy keeps nested paths and removes only the actual remote prefix for " + branch.FriendlyName);
                var prefix = branch.IsLocal ? "origin/" : branch.Remote + "/";
                var withRemote = ((Control)copy.Header).GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("copy_branch_with_remote"));
                Check(Equals(ToolTip.GetTip(withRemote), "Copy: " + prefix + branch.Name) &&
                    ((StackPanel)withRemote.Content).Children.OfType<TextBlock>().Single().Text == prefix,
                    "Remote-prefixed copy label and tooltip reflect the actual remote: " + branch.FriendlyName);
                menu.Open(histories);
                PumpFor(50);
                var checkoutButton = menu.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(button => button.Classes.Contains("checkout_submodules_shortcut"));
                if (checkoutButton != null)
                    Check(checkoutButton.FontSize == preview.FontSize && checkoutButton.Classes.Contains("primary"),
                        $"Checkout/update matches branch-tag text size and uses a distinct accent button: button={checkoutButton.FontSize}, branch={preview.FontSize}");
                var topLevel = TopLevel.GetTopLevel(withRemote);
                var center = withRemote.TranslatePoint(new Point(withRemote.Bounds.Width / 2, withRemote.Bounds.Height / 2), topLevel).Value;
                topLevel.MouseMove(center);
                PumpFor(30);
                Check(copy.IsSelected && withRemote.Background is Avalonia.Media.ISolidColorBrush { Color: var copyBackground } &&
                    copyBackground != Avalonia.Media.Color.Parse("#FFF7FAFC") &&
                    ((Avalonia.Media.ISolidColorBrush)((Border)preview.Parent).Background).Color == Avalonia.Media.Color.Parse("#744DA9"),
                    "Remote copy and preview retain related branch-colored tags on selected menu rows");
                CheckRemoteCopyContrast(withRemote, "selected menu row");
                topLevel.MouseDown(center, MouseButton.Left);
                topLevel.MouseUp(center, MouseButton.Left);
                PumpFor(100);
                Check(Wait(window.Clipboard.TryGetTextAsync()) == prefix + branch.Name,
                    "Clicking the small copy button adds the actual remote prefix without the parent menu overwriting it: " + branch.FriendlyName);
                Check(!menu.IsOpen, "Remote-prefixed copy closes the context menu like ordinary copy");

                if (branch.IsCurrent)
                {
                    Check(!FindDeleteItems(menu).Any(), "Graph never offers deletion of the checked-out branch");
                }
                else
                {
                    var delete = menu.Items.OfType<MenuItem>().Single(item => item.Classes.Contains("delete_branch"));
                    CheckBranchDeleteScope(delete, branch);
                    Check(delete.Classes.Contains("branch_action") && ReferenceEquals(delete.Background, copy.Background) && delete.Margin == copy.Margin,
                        "Delete shares the branch action group's live background, hover style, and indentation");
                    Check(delete.IsEnabled && menu.Items.IndexOf(delete) > menu.Items.IndexOf(copy) &&
                        !menu.Items.OfType<MenuItem>().SelectMany(FindDeleteItems).Any(),
                        "Delete is top-level after Copy, with no duplicate nested delete");
                    delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Check(page.Popup is SourceGit.ViewModels.DeleteBranch popup && popup.Target.FullName == branch.FullName &&
                        !popup.Force && !popup.DeleteUpstream,
                        "Promoted Delete opens the existing confirmation for the original full branch target");
                    Check(Git(path, "rev-parse", branch.FullName) == branch.Head,
                        "Opening Delete confirmation does not execute a deletion");
                    page.CancelPopup();
                }

                var sidebar = branch.IsLocal ? (ContextMenu)Invoke(tree, "CreateContextMenuForLocalBranch", repo, branch) : tree.CreateContextMenuForRemoteBranch(repo, branch);
                var sidebarCopy = sidebar.Items.OfType<MenuItem>().Single(item => item.Classes.Contains("copy_branch_name"));
                CheckBranchDeleteScope(FindDeleteItems(sidebar).Single(), branch);
                sidebarCopy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PumpFor(30);
                Check(Wait(window.Clipboard.TryGetTextAsync()) == branch.Name,
                    "Sidebar uses the same unprefixed copy value as the graph");
                var sidebarRemoteCopy = ((Control)sidebarCopy.Header).GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("copy_branch_with_remote"));
                Check(Equals(ToolTip.GetTip(sidebarRemoteCopy), "Copy: " + prefix + branch.Name) &&
                    ((StackPanel)sidebarRemoteCopy.Content).Children.OfType<TextBlock>().Single().Text == prefix,
                    "Sidebar branch copy exposes the same actual remote prefix");
                if (branch.IsCurrent)
                    Check(!FindDeleteItems(sidebar).Single().IsEnabled, "Sidebar retains current-branch deletion protection");

                if (branch.Name == name)
                {
                    var panel = new StackPanel { Margin = new Thickness(16) };
                    Grid.SetRow(panel, 2);
                    hosts.Children.Add(panel);
                    foreach (var item in menu.Items.OfType<MenuItem>().ToList())
                    {
                        menu.Items.Remove(item);
                        panel.Children.Add(item);
                        if (item.Classes.Contains("delete_branch"))
                            break;
                    }
                    foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                    {
                        Application.Current.RequestedThemeVariant = theme;
                        PumpFor(100);
                        var delete = panel.Children.OfType<MenuItem>().Single(item => item.Classes.Contains("delete_branch"));
                        var background = delete.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_LayoutRoot");
                        Check(ReferenceEquals(background.Background, copy.Background), "Top-level Delete renders the same background as the other branch actions in " + theme);
                        var scope = delete.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("branch_delete_scope_label"));
                        Check(scope.Foreground is Avalonia.Media.ISolidColorBrush { Color: var scopeColor } &&
                            scopeColor == (branch.IsLocal ? Avalonia.Media.Colors.White : Avalonia.Media.Color.Parse("#332500")) &&
                            scope.TextLayout.Width <= scope.Bounds.Width + 1,
                            "Deletion scope stays readable and fits in its badge in " + theme);
                        Check(preview.Bounds.Width <= 360 && preview.TextLayout.Width <= preview.Bounds.Width + 1,
                            "Long copy previews stay inside their chip in " + theme);
                        Check(preview.FindAncestorOfType<Border>().Bounds.Width <= preview.Bounds.Width + 15,
                            "Copy previews fit their text rather than stretching across the menu row");
                        CheckRemoteCopyContrast(withRemote, theme.ToString());
                        foreach (var action in panel.Children.OfType<MenuItem>().Where(item => item.IsEnabled && item.Header is Control header &&
                            header.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Classes.Contains("menu_action_text"))))
                        {
                            action.IsSelected = true;
                            PumpFor(20);
                            Check(((Control)action.Header).GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("menu_action_text"))
                                .All(t => t.Foreground is Avalonia.Media.ISolidColorBrush brush && brush.Color == Avalonia.Media.Color.Parse("#FFF7FAFC")),
                                "Checkout, merge, push and force-push action text reverses on hover in " + theme);
                            CaptureUxFrame(window, "branch-action-hover-" + (branch.IsLocal ? "local" : branch.Remote) + "-" + theme);
                            action.IsSelected = false;
                        }
                        CaptureUxFrame(window, "branch-menu-" + (branch.IsLocal ? "local" : branch.Remote) + "-" + theme);
                    }
                    hosts.Children.Remove(panel);
                    Application.Current.RequestedThemeVariant = ThemeVariant.Light;
                }
            }
        }
        finally
        {
            window.Close();
            field.SetValue(Application.Current, previousLauncher);
            workspace.Repositories.Clear();
            workspace.Repositories.AddRange(previousRepositories);
            workspace.ActiveIdx = previousIndex;
            repo.Close();
            Application.Current.RequestedThemeVariant = ThemeVariant.Light;
        }
    }

    private static void CheckBranchDeleteScope(MenuItem item, Branch branch)
    {
        var header = (StackPanel)item.Header;
        var scope = header.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("branch_delete_scope"));
        var label = (TextBlock)scope.Child;
        Check(label.Text == (branch.IsLocal ? "LOCAL" : "REMOTE: " + branch.Remote),
            "Delete badge uses the actual local/remote target, not the branch-name prefix: " + branch.FriendlyName);
        Check(header.Children.IndexOf(scope) == 1 && Equals(ToolTip.GetTip(scope), branch.FullName),
            "Delete scope precedes the branch name and exposes the full target in its tooltip");
    }

    private static void CheckRemoteCopyContrast(Button button, string state)
    {
        var text = button.GetVisualDescendants().OfType<TextBlock>().Single();
        var icon = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        var border = button.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_Border");
        Check(border.Background is Avalonia.Media.ISolidColorBrush background &&
            text.Foreground is Avalonia.Media.ISolidColorBrush foreground &&
            WorkspaceContrast(foreground.Color, background.Color) >= 4.5 && Equals(icon.Fill, text.Foreground),
            "Remote copy text and icon remain high contrast, including pointer hover: " + state);
        Check(text.TextLayout.Width <= text.Bounds.Width + 1 && border.BorderThickness.Left == 1,
            "Remote copy label fits inside its outlined button: " + state);
    }
}

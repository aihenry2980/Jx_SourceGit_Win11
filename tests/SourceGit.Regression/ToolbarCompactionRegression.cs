using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestToolbarCompaction()
    {
        var path = NewRepository("compact toolbar root");
        Git(path, "commit", "--allow-empty", "-m", "Initial");
        Git(path, "remote", "add", "origin", path);
        var otherPath = NewRepository("compact toolbar comparison");
        Git(otherPath, "commit", "--allow-empty", "-m", "Other");
        Git(otherPath, "checkout", "-b", "feature/compare");
        Git(otherPath, "remote", "add", "origin", path);
        var repo = Open(path);
        var other = Open(otherPath);
        var prefs = Preferences.Instance;
        var oldSlots = prefs.ToolbarCustomActionSlots;
        var oldTheme = Application.Current.RequestedThemeVariant;
        var oldMainWindow = _lifetime.MainWindow;
        var launcherField = typeof(SourceGit.App).GetField("_launcher", BindingFlags.NonPublic | BindingFlags.Instance);
        var oldLauncher = launcherField.GetValue(Application.Current);
        var workspace = prefs.GetActiveWorkspace();
        var saved = workspace.Repositories.ToArray();
        var oldIndex = workspace.ActiveIdx;
        workspace.Repositories.Clear();
        var launcher = new Launcher(null);
        var rootPage = new LauncherPage(new RepositoryNode { Id = path, Name = "Root" }, repo);
        var otherPage = new LauncherPage(new RepositoryNode { Id = otherPath, Name = "Other" }, other);
        launcher.Pages.Add(rootPage);
        launcher.Pages.Add(otherPage);
        launcherField.SetValue(Application.Current, launcher);
        var launcherView = new SourceGit.Views.Launcher { DataContext = launcher };
        var toolbar = new SourceGit.Views.RepositoryToolbar { DataContext = repo };
        var window = new Window { Content = toolbar, Width = 1500, Height = 220 };
        try
        {
            prefs.ToolbarCustomActionSlots = 1;
            window.Show();
            _lifetime.MainWindow = window;
            PumpFor(80);
            Check(toolbar.FindControl<Button>("PullTopRepositoryButton") == null && toolbar.FindControl<Button>("LogsButton") == null,
                "Unused Pull Top and standalone Logs buttons are removed from the toolbar");
            var labels = toolbar.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Check(!labels.Contains("Stats") && !labels.Contains("Compare"), "Stats and Compare no longer consume toolbar space");
            Check(Math.Abs(toolbar.FindControl<Button>("UpdateSubmodulesRecursivelyButton").Width - 86 * 1.1) < 0.01,
                "Update Subs uses the narrower target while retaining the standard scale");

            var logs = launcherView.FindControl<MenuItem>("RepositoryLogsMenu");
            var stats = launcherView.FindControl<MenuItem>("RepositoryStatsMenu");
            var compare = launcherView.FindControl<MenuItem>("RepositoryCompareMenu");
            Invoke(launcherView, "OnMainMenuOpened", null, EventArgs.Empty);
            Check(!logs.IsEnabled && !stats.IsEnabled && !compare.IsEnabled,
                "Repository commands are disabled on the welcome page");
            launcher.ActivePage = rootPage;
            Invoke(launcherView, "OnMainMenuOpened", null, EventArgs.Empty);
            Check(logs.IsEnabled && stats.IsEnabled && compare.IsEnabled && logs.Items.Count == 4,
                "Main menu exposes logs, statistics, comparison and all previous log diagnostics for the active repository");
            Check(compare.Items.Count == 1 && compare.Items.OfType<MenuItem>().Single().IsEnabled &&
                compare.Items.OfType<MenuItem>().Single().Header.ToString().Contains("feature/compare"),
                "Compare retains same-remote, different-branch candidates after moving into the main menu");

            foreach (var page in new[] { rootPage, otherPage })
            {
                launcher.ActivePage = page;
                Invoke(launcherView, "OnMainMenuOpened", null, EventArgs.Empty);
                logs.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                WaitUntil(() => _lifetime.Windows.OfType<SourceGit.Views.ViewLogs>().Any(), "Main menu did not open logs.");
                var logWindow = _lifetime.Windows.OfType<SourceGit.Views.ViewLogs>().Single();
                Check(ReferenceEquals(typeof(ViewLogs).GetField("_repo", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(logWindow.DataContext), page.Data), "Main-menu logs target the newly selected repository, not a stale tab");
                logWindow.Close();
            }
            stats.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitUntil(() => _lifetime.Windows.OfType<SourceGit.Views.Statistics>().Any(), "Main menu did not open statistics.");
            _lifetime.Windows.OfType<SourceGit.Views.Statistics>().Single().Close();
            Check(true, "Statistics opens from the main menu");
            compare.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitUntil(() => _lifetime.Windows.OfType<SourceGit.Views.CrossRepositoryCompare>().Any(), "Main menu did not open comparison.");
            _lifetime.Windows.OfType<SourceGit.Views.CrossRepositoryCompare>().Single().Close();
            Check(true, "Cross-repository comparison opens directly from its submenu candidate");

            var slot = toolbar.FindControl<Button>("CustomActionSlot0Button");
            var plus = toolbar.FindControl<Button>("AddCustomActionShortcutButton");
            var position = slot.TranslatePoint(new Point(slot.Bounds.Width / 2, slot.Bounds.Height / 2), window).Value;
            window.MouseDown(position, MouseButton.Right);
            window.MouseUp(position, MouseButton.Right);
            PumpFor(80);
            var menu = slot.ContextMenu;
            Check(menu?.IsOpen == true && menu.Items.OfType<MenuItem>().Single().Header.ToString() == SourceGit.App.Text("RepositoryToolbar.RemoveActionButton"),
                "A real right-click on Add Action opens the Delete button menu");
            menu.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Check(prefs.ToolbarCustomActionSlots == 0 && !slot.IsVisible && plus.IsVisible && repo.Settings.CustomActions.Count == 0,
                "Deleting the last placeholder leaves the plus shortcut available and never creates or deletes scripts");
            var jsonContext = (System.Text.Json.Serialization.JsonSerializerContext)typeof(SourceGit.App).Assembly
                .GetType("SourceGit.JsonCodeGen").GetProperty("Default").GetValue(null);
            var jsonType = jsonContext.GetTypeInfo(typeof(Preferences));
            var persisted = System.Text.Json.JsonSerializer.Serialize(prefs, jsonType);
            var reloaded = (Preferences)System.Text.Json.JsonSerializer.Deserialize(persisted, jsonType);
            Check(reloaded.ToolbarCustomActionSlots == 0, "The production preference serializer preserves zero placeholders across a reload");
            plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dialog = window.OwnedWindows.OfType<SourceGit.Views.RepositoryConfigure>().Single();
            var provider = DispatchProxy.Create<IStorageProvider, ActionPickerProbe>();
            var probe = (ActionPickerProbe)provider;
            probe.Owner = dialog;
            SetPicker(dialog, provider);
            PumpFor(100);
            Check(probe.Calls == 1, "Plus opens the executable picker even after removing every placeholder");
            probe.Result.SetResult([]);
            PumpFor(100);
            dialog.DataContext = null;
            dialog.Close();
            PumpFor(100);
            Check(prefs.ToolbarCustomActionSlots == 0 && repo.Settings.CustomActions.Count == 0 && plus.IsVisible,
                "Canceling the picker restores the zero-placeholder layout without an unnamed action");
            var source = Path.Combine(path, "keep-script.cmd");
            File.WriteAllText(source, "@echo off\r\n");
            var action = new CustomAction { Name = "Keep script", Executable = source };
            repo.Settings.CustomActions.Add(action);
            plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpFor(50);
            Check(prefs.ToolbarCustomActionSlots == 1 && slot.IsVisible && ReferenceEquals(slot.Tag, action) && slot.ContextMenu == null,
                "Plus can restore a hidden shortcut without changing an existing custom action");
            prefs.ToolbarCustomActionSlots = 2;
            var emptySlot = toolbar.FindControl<Button>("CustomActionSlot1Button");
            var staleDelete = emptySlot.ContextMenu.Items.OfType<MenuItem>().Single();
            staleDelete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            staleDelete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(prefs.ToolbarCustomActionSlots == 1 && repo.Settings.CustomActions.Single() == action && File.Exists(source),
                "Deleting an empty slot preserves configured actions and files, including repeated stale menu clicks");

            launcher.ActivePage = rootPage;
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var width in new[] { 920, 1500 })
            {
                Application.Current.RequestedThemeVariant = theme;
                window.Width = width;
                PumpFor(100);
                var update = toolbar.FindControl<Button>("UpdateSubmodulesRecursivelyButton");
                var label = update.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Update Subs");
                Check(label.Bounds.Width + 16 <= update.Bounds.Width && update.TranslatePoint(default, window).Value.X + update.Bounds.Width <= window.Bounds.Width + 1,
                    $"Narrower Update Subs label and arrow fit without clipping: {theme}/{width}");
                CaptureUxFrame(window, $"compact-toolbar-{theme}-{width}");
                var flyout = launcherView.FindControl<Button>("MainMenuButton").Flyout;
                flyout.ShowAt(toolbar.FindControl<Button>("OpenWithExternalToolsButton"));
                PumpFor(80);
                Check(flyout.IsOpen && logs.IsEnabled && compare.Items.Count == 1, "Main menu is usable at " + theme + "/" + width);
                CaptureUxFrame(window, $"compact-toolbar-menu-{theme}-{width}");
                flyout.Hide();
            }
        }
        finally
        {
            launcherView.DataContext = null;
            window.Close();
            _lifetime.MainWindow = oldMainWindow;
            launcherField.SetValue(Application.Current, oldLauncher);
            workspace.Repositories.Clear();
            workspace.Repositories.AddRange(saved);
            workspace.ActiveIdx = oldIndex;
            prefs.ToolbarCustomActionSlots = oldSlots;
            Application.Current.RequestedThemeVariant = oldTheme;
            repo.Close();
            other.Close();
        }
    }
}

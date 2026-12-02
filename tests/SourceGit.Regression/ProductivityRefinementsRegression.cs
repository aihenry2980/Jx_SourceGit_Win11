using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Models;
using Prefs = SourceGit.ViewModels.Preferences;

internal static partial class Program
{
    private static void TestProductivityRefinements()
    {
        foreach (var name in new[] { "develop", "Develop", "DEVELOP", "Dev_Lop", "feature/Develop" })
            Check(BranchNameMatcher.Rank(name, "dvlp") == 2, "Abbreviations match case-insensitively: " + name);
        Check(BranchNameMatcher.Rank("develop", "dev") == 0 && BranchNameMatcher.Rank("feature/develop", "dev") == 1 &&
            BranchNameMatcher.Rank("deploy", "dvlp") == -1, "Fuzzy matching preserves literal ranking and character order");

        var path = NewRepository("productivity refinements");
        Git(path, "commit", "--allow-empty", "-m", "Initial");
        var repo = Open(path);
        var prefs = Prefs.Instance;
        var oldSlots = prefs.ToolbarCustomActionSlots;
        var oldMain = _lifetime.MainWindow;
        var oldTheme = Application.Current.RequestedThemeVariant;
        var view = new SourceGit.Views.Repository { DataContext = repo };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        _lifetime.MainWindow = window;
        try
        {
            window.Show();
            PumpFor(150);
            foreach (var name in new[] { "develop", "Develop", "DEVELOP", "Dev_Lop" }.Concat(Enumerable.Range(0, 45).Select(i => $"feature/develop-{i:D2}")))
                repo.Branches.Add(new Branch { Name = name, FullName = "refs/heads/" + name, Head = repo.CurrentBranch.Head });
            var exact = view.FindControl<TextBox>("PresetBranchExactNameInputBox");
            exact.Text = "dvlp";
            var suggestions = (List<string>)Invoke(view, "BuildPresetBranchInputSuggestions", repo, exact);
            Check(suggestions.Count == 49 && new[] { "develop", "Develop", "DEVELOP", "Dev_Lop" }.All(suggestions.Contains),
                "Suggestions retain case variants and expose more than twelve matching branches");
            repo.SetPresetBranchFilterMode(true);
            repo.Filter = "dvlp";
            Check(((List<Branch>)Invoke(repo, "GetVisibleBranchesByCurrentFilter")).Count == 49,
                "The compact sidebar search uses the same abbreviated matching");
            repo.Filter = "";
            var dashboard = view.FindControl<ScrollViewer>("DashboardScrollViewer");
            Invoke(view, "OpenPresetBranchSuggestionMenu", exact, suggestions);
            PumpFor(150);
            var menus = (Dictionary<TextBox, ContextMenu>)typeof(SourceGit.Views.Repository)
                .GetField("_presetBranchSuggestionMenus", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view);
            var menu = menus[exact];
            var scroll = menu.GetVisualDescendants().OfType<ScrollViewer>().First();
            Check(menu.Bounds.Height <= 300 && scroll.Extent.Height > scroll.Viewport.Height,
                "Suggestions use a bounded scrollable popup rather than extending past the screen");
            var popup = TopLevel.GetTopLevel(scroll);
            var point = scroll.TranslatePoint(new Point(60, 50), popup).Value;
            var oldDashboardOffset = dashboard.Offset;
            popup.MouseMove(point);
            popup.MouseWheel(point, new Vector(0, -4));
            PumpFor(100);
            Check(scroll.Offset.Y > 0 && dashboard.Offset == oldDashboardOffset && exact.Text == "dvlp",
                "Real mouse-wheel input scrolls candidates without scrolling the dashboard or changing input");
            using (var frame = popup.CaptureRenderedFrame())
                frame?.Save(Path.Combine(_root, "fuzzy-branch-suggestions.png"));
            menu.Close();
            exact.Text = "";

            var machine = view.FindControl<Border>("MachineIdentityTag");
            var search = view.FindControl<TextBox>("SidebarFilterInput");
            foreach (var width in new[] { 900, 1200 })
            {
                window.Width = width;
                PumpFor(100);
                var m = machine.TranslatePoint(default, window).Value;
                var s = search.TranslatePoint(default, window).Value;
                Check(Math.Abs(m.Y - s.Y) <= 2 && s.X >= m.X + machine.Bounds.Width && search.Bounds.Width >= 50,
                    "Machine label and filter share a non-overlapping header at " + width);
                CaptureUxFrame(window, "sidebar-compact-header-" + width);
            }
            var apply = view.FindControl<Button>("ApplyPresetBranchFilterButton");
            Check(apply.Content is TextBlock { Text: "Apply", FontSize: 14 } && apply.IsEnabled,
                "The larger Apply label stays available without redundant filter text");
            var machineCenter = machine.TranslatePoint(new Point(machine.Bounds.Width / 2, machine.Bounds.Height / 2), window).Value;
            window.MouseMove(machineCenter);
            window.MouseDown(machineCenter, MouseButton.Left);
            window.MouseUp(machineCenter, MouseButton.Left);
            window.MouseDown(machineCenter, MouseButton.Left);
            window.MouseUp(machineCenter, MouseButton.Left);
            PumpFor(250);
            var settings = window.OwnedWindows.OfType<SourceGit.Views.Preferences>().Single();
            Check(settings.FindControl<TabControl>("SettingsTabs").SelectedIndex == 2 &&
                settings.FindControl<TextBox>("MachineTagTextInput").IsFocused,
                "Double-clicking the machine label opens Appearance and focuses its text field");
            CaptureUxFrame(settings, "machine-label-settings");
            settings.Close();
            PumpFor(100);

            var toolbar = new SourceGit.Views.RepositoryToolbar { DataContext = repo };
            window.Content = toolbar;
            for (var i = 0; i < 5; i++)
                repo.Settings.CustomActions.Add(new CustomAction { Name = "Action " + i, Executable = "cmd.exe" });
            prefs.ToolbarCustomActionSlots = 1;
            Invoke(toolbar, "RefreshCustomActionSlots");
            var plus = toolbar.FindControl<Button>("AddCustomActionShortcutButton");
            for (var count = 2; count <= 5; count++)
            {
                plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                Check(prefs.ToolbarCustomActionSlots == count && !window.OwnedWindows.Any(),
                    "Plus exposes an existing configured shortcut without opening settings: " + count);
            }
            Check(!plus.IsVisible && Enumerable.Range(0, 5).All(i => toolbar.FindControl<Button>($"CustomActionSlot{i}Button").IsVisible),
                "All five shortcuts are available and Plus disappears at the limit");
            repo.Settings.CustomActions.Clear();
            repo.Settings.CustomActions.Add(new CustomAction { Name = "Build", Executable = "cmd.exe" });
            foreach (var cancel in new[] { true, false })
            {
                prefs.ToolbarCustomActionSlots = 1;
                Invoke(toolbar, "RefreshCustomActionSlots");
                plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var dialog = window.OwnedWindows.OfType<SourceGit.Views.RepositoryConfigure>().Single();
                var provider = DispatchProxy.Create<IStorageProvider, ActionPickerProbe>();
                var probe = (ActionPickerProbe)provider;
                probe.Owner = dialog;
                SetPicker(dialog, provider);
                PumpFor(100);
                Check(probe.Calls == 1, "Plus opens the executable picker directly for a new shortcut");
                var picked = DispatchProxy.Create<IStorageFile, ActionPickedFile>();
                ((ActionPickedFile)picked).FileUri = new Uri(Path.Combine(path, "build.bat"));
                probe.Result.SetResult(cancel ? [] : [picked]);
                PumpFor(100);
                dialog.DataContext = null;
                dialog.Close();
                PumpFor(100);
                Check(prefs.ToolbarCustomActionSlots == (cancel ? 1 : 2) && repo.Settings.CustomActions.Count == (cancel ? 1 : 2),
                    "Cancel restores shortcut count; selecting an executable retains the added shortcut");
            }
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current.RequestedThemeVariant = theme;
                PumpFor(50);
                var color = ((ISolidColorBrush)SourceGit.Converters.CommitConverters.SubjectLinkToBrush.Convert(new Commit(), typeof(IBrush), null, null)).Color;
                var expected = theme == ThemeVariant.Light ? Color.Parse("#3F5F87") : Color.Parse("#A1C0E0");
                Check(color == expected, "Jira links use the reduced-saturation blue in " + theme);
            }
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) { dialog.DataContext = null; dialog.Close(); }
            window.Close();
            repo.Close();
            prefs.ToolbarCustomActionSlots = oldSlots;
            _lifetime.MainWindow = oldMain;
            Application.Current.RequestedThemeVariant = oldTheme;
        }
    }
}

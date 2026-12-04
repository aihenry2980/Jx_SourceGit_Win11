using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Views;
using Prefs = SourceGit.ViewModels.Preferences;

internal static partial class Program
{
    private static void TestFetchFeedbackAndCompactMenus()
    {
        var a = NewRepository("feedback repo A");
        var b = NewRepository("feedback repo B");
        foreach (var path in new[] { a, b })
        {
            Git(path, "commit", "--allow-empty", "-m", "Feedback test");
            Git(path, "remote", "add", "origin", path);
        }
        var repoA = Open(a);
        var repoB = Open(b);
        var toolbar = new RepositoryToolbar { DataContext = repoA };
        var historyA = new Histories { DataContext = repoA.Histories };
        var historyB = new Histories { DataContext = repoB.Histories };
        var histories = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        histories.Children.Add(historyA);
        Grid.SetColumn(historyB, 1);
        histories.Children.Add(historyB);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(toolbar);
        Grid.SetRow(histories, 1);
        layout.Children.Add(histories);
        var window = new Window { Content = layout, Width = 1440, Height = 860 };
        var theme = Application.Current.RequestedThemeVariant;
        var accent = Prefs.Instance.MainAccentColor;
        var fontSize = Prefs.Instance.DefaultFontSize;
        var gateA = new TaskCompletionSource();
        var gateB = new TaskCompletionSource();
        Task operationA = null;
        Task operationB = null;
        try
        {
            window.Show();
            PumpFor(120);
            var fetch = toolbar.FindControl<Button>("FetchButton");
            var icon = toolbar.FindControl<Avalonia.Controls.Shapes.Path>("FetchOperationIcon");
            var group = toolbar.FindControl<Border>("FetchFeedbackGroup");
            operationA = (Task)Invoke(toolbar, "RunToolbarButtonOperationAsync", fetch, fetch, new Func<Task>(() => gateA.Task));
            Check(icon.Classes.Contains("rotating") && group.Classes.Contains("busy"), "Repository A immediately owns its toolbar feedback");
            toolbar.DataContext = repoB;
            PumpFor(40);
            Check(!icon.Classes.Contains("rotating") && !group.Classes.Contains("busy") && !gateA.Task.IsCompleted,
                "Switching to idle B removes A animation without canceling A");
            toolbar.DataContext = repoA;
            PumpFor(40);
            Check(icon.Classes.Contains("rotating") && group.Classes.Contains("busy"), "Returning to busy A restores its animation");
            toolbar.DataContext = repoB;
            operationB = (Task)Invoke(toolbar, "RunToolbarButtonOperationAsync", fetch, fetch, new Func<Task>(() => gateB.Task));
            gateA.SetResult();
            Wait(operationA);
            Check(icon.Classes.Contains("rotating") && group.Classes.Contains("busy"), "Old A completion cannot clear concurrent B animation");
            gateB.SetResult();
            Wait(operationB);
            Check(!icon.Classes.Contains("rotating") && !group.Classes.Contains("busy"), "B completion clears only B feedback");

            var pulseA = historyA.FindControl<Border>("FetchGraphPulse");
            var pulseB = historyB.FindControl<Border>("FetchGraphPulse");
            toolbar.DataContext = repoA;
            var activity = (IDisposable)Invoke(repoA, "TrackFetchActivity");
            try
            {
                Check(repoA.IsFetching && !repoB.IsFetching && pulseA.IsVisible && !pulseB.IsVisible,
                    "Fetch activity and graph breathing are repository-local");
                var overlapping = (IDisposable)Invoke(repoA, "TrackFetchActivity");
                overlapping.Dispose();
                overlapping.Dispose();
                Check(repoA.IsFetching, "Overlapping fetch scopes are reference-counted and disposal is idempotent");
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    Application.Current.RequestedThemeVariant = variant;
                    PumpFor(120);
                    CaptureUxFrame(window, "fetch-graph-start-" + variant);
                    var before = pulseA.Opacity;
                    var pixelA = SampleFeedbackPixel(window, historyA);
                    var pixelB = SampleFeedbackPixel(window, historyB);
                    PumpFor(300);
                    CaptureUxFrame(window, "fetch-graph-breathing-" + variant);
                    Check(pulseA.Opacity != before && pulseA.Opacity is >= 0.02 and <= 0.15 && !pulseA.IsHitTestVisible,
                        $"Graph breathes via a noninteractive low-opacity overlay in {variant}: {before} -> {pulseA.Opacity}");
                    Check(((ISolidColorBrush)pulseA.Background).Color == ((ISolidColorBrush)historyA.FindResource("Brush.Accent")).Color,
                        "Breathing follows the current main accent");
                    Check(pixelA != SampleFeedbackPixel(window, historyA) && pixelB == SampleFeedbackPixel(window, historyB),
                        "Rendered pixels change only on the fetching graph in " + variant);
                }
                historyA.DataContext = repoB.Histories;
                PumpFor(30);
                Check(!pulseA.IsVisible, "Reusing the history view for idle B immediately removes A breathing");
                historyA.DataContext = repoA.Histories;
                PumpFor(30);
                Check(pulseA.IsVisible, "Rebinding history to busy A restores its breathing");
                toolbar.DataContext = repoB;
                Check(!icon.Classes.Contains("rotating") && !group.Classes.Contains("busy"), "Actual fetch state on A does not leak onto B toolbar");
                toolbar.DataContext = repoA;
                Check(icon.Classes.Contains("rotating") && group.Classes.Contains("busy"), "Actual fetch restores the correct icon and panel when returning to A");
            }
            finally { activity.Dispose(); }
            PumpFor(40);
            Check(!repoA.IsFetching && !pulseA.IsVisible && !icon.Classes.Contains("rotating") && !group.Classes.Contains("busy"),
                "Fetch completion stops graph and toolbar animation together");

            var actualFetch = new SourceGit.ViewModels.Fetch(repoA);
            var actualOperation = actualFetch.Sure();
            Check(repoA.IsFetching && icon.Classes.Contains("rotating"), "Normal Fetch execution publishes real activity, not just a click animation");
            Wait(actualOperation);
            actualFetch.Cleanup();
            Check(!repoA.IsFetching && !pulseA.IsVisible, "A successful normal Git fetch clears graph activity");
            Git(a, "remote", "set-url", "origin", System.IO.Path.Combine(_root, "unavailable-fetch-remote"));
            actualFetch = new SourceGit.ViewModels.Fetch(repoA);
            Wait(actualFetch.Sure());
            actualFetch.Cleanup();
            Check(!repoA.IsFetching && !icon.Classes.Contains("rotating") && repoA.Logs[0].IsFailed,
                "Failed normal fetch releases activity and leaves the failure log");

            window.Content = new SourceGit.Views.Repository { DataContext = repoA };
            var repositoryView = (SourceGit.Views.Repository)window.Content;
            foreach (var width in new[] { 1440, 920 })
            {
                window.Width = width;
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    Application.Current.RequestedThemeVariant = variant;
                    PumpFor(100);
                    var apply = repositoryView.FindControl<Button>("ApplyPresetBranchFilterButton");
                    var label = (TextBlock)apply.Content;
                    Check(apply.Bounds.Width == 48 && apply.Bounds.Height == 48 && apply.CornerRadius == new CornerRadius(24) && apply.IsEffectivelyEnabled,
                        "Apply is a fixed circular target that remains enabled at width " + width);
                    Check(label.TextLayout.Width <= label.Bounds.Width + 1, "Apply text fits inside its circle");
                    var face = apply.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "ApplyFace");
                    var gloss = apply.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "ApplyGloss");
                    var visual = apply.GetVisualDescendants().OfType<Grid>().Single(grid => grid.Name == "ApplyVisual");
                    var size = apply.Bounds.Size;
                    var idleShadow = face.BoxShadow;
                    Check(idleShadow.Count > 0 && face.BorderThickness == new Thickness(1) &&
                        gloss.Background is LinearGradientBrush { GradientStops.Count: 4 } && gloss.BorderThickness == new Thickness(1) && !gloss.IsHitTestVisible,
                        "Apply has a raised shadow, defining edge and noninteractive glossy inner rim");
                    Check(WorkspaceContrast(((ISolidColorBrush)apply.Foreground).Color, ((ISolidColorBrush)apply.Background).Color) >= 4.5,
                        "Apply label has readable contrast against its current accent");
                    CaptureUxFrame(window, $"circular-apply-idle-{width}-{variant}");
                    var position = apply.TranslatePoint(new Point(24, 24), window).Value;
                    window.MouseMove(position);
                    PumpFor(30);
                    Check(apply.Cursor?.ToString() == "Hand" && !face.BoxShadow.Equals(idleShadow) && visual.RenderTransform is TranslateTransform { Y: -1 } && apply.Bounds.Size == size,
                        "Apply hover strengthens the shadow and lifts only its face without changing layout");
                    CaptureUxFrame(window, $"circular-apply-hover-{width}-{variant}");
                    window.MouseDown(position, MouseButton.Left);
                    PumpFor(30);
                    Check(visual.RenderTransform is TranslateTransform { Y: 1 } && gloss.Opacity == 0.5 && apply.Bounds.Size == size,
                        "Pressed Apply sinks into its frame with reduced gloss and a stable hit target");
                    CaptureUxFrame(window, $"circular-apply-pressed-{width}-{variant}");
                    window.MouseUp(position, MouseButton.Left);
                    window.MouseMove(new Point(window.Width - 4, 4));
                    PumpFor(30);
                    Check(apply.IsEffectivelyEnabled && face.BoxShadow.Equals(idleShadow) && gloss.Opacity == 1,
                        "Apply returns to its raised state and remains available after applying unchanged filters");
                }
            }

            Prefs.Instance.DefaultFontSize = 20;
            var checkout = new MenuItem { Header = "Checkout main" };
            checkout.AddCheckoutSubmoduleShortcut(repoA, repoA.Branches.Single(branch => branch.IsCurrent));
            var filterView = new FilterModeInGraph
            {
                DataContext = new SourceGit.ViewModels.FilterModeInGraph(repoA, repoA.Branches.Single(branch => branch.IsCurrent), 0xFF16743A),
            };
            var filterRow = new MenuItem { Header = filterView, Classes = { "filter_mode_switcher" } };
            var menu = new ContextMenu();
            menu.Items.Add(checkout);
            menu.Items.Add(filterRow);
            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current.RequestedThemeVariant = variant;
                menu.Open(repositoryView);
                PumpFor(80);
                var shortcut = ((Control)checkout.Header).GetVisualDescendants().OfType<Button>().Single();
                Check(shortcut.FontSize == Prefs.Instance.DefaultFontSize && shortcut.Classes.Contains("primary"),
                    "Checkout/update uses branch-sized typography and an accent button in " + variant);
                var shortcutTop = TopLevel.GetTopLevel(shortcut);
                var buttonBorder = shortcut.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_Border");
                var center = shortcut.TranslatePoint(new Point(shortcut.Bounds.Width / 2, shortcut.Bounds.Height / 2), shortcutTop).Value;
                shortcutTop.MouseMove(center);
                PumpFor(30);
                Check(shortcut.IsPointerOver && buttonBorder.BoxShadow.Count > 0 && shortcut.Cursor?.ToString() == "Hand",
                    "Hover identifies checkout/update as a distinct clickable button");
                var filter = filterView.FindControl<Avalonia.Controls.Primitives.ToggleButton>("IncludeBranchToggle");
                var hide = filterView.FindControl<Avalonia.Controls.Primitives.ToggleButton>("HideBranchToggle");
                Check(filter.Bounds.Y == hide.Bounds.Y && filterView.Bounds.Height < 40 &&
                    filterView.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Filter") &&
                    filterView.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Hide"),
                    "Filter/Hide icons have labels on one row without a redundant visibility heading");
                foreach (var toggle in new[] { filter, hide })
                {
                    filter.IsChecked = false;
                    hide.IsChecked = false;
                    shortcutTop.MouseMove(center);
                    PumpFor(30);
                    var border = toggle.GetVisualDescendants().OfType<Border>().Single(candidate => candidate.Name == "ActionBorder");
                    var idle = ((ISolidColorBrush)toggle.Background).Color;
                    var size = toggle.Bounds.Size;
                    Check(toggle.BorderThickness == new Thickness(1) && border.BorderBrush != null && toggle.Opacity == 1,
                        "Visibility action has a solid background and visible idle boundary: " + toggle.Name);
                    var position = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), shortcutTop).Value;
                    shortcutTop.MouseMove(position);
                    PumpFor(30);
                    Check(((ISolidColorBrush)toggle.Background).Color != idle && border.BoxShadow.Count > 0 && toggle.Cursor?.ToString() == "Hand",
                        "Visibility action hover changes fill and shadow and shows a hand cursor: " + toggle.Name);
                    var text = toggle.GetVisualDescendants().OfType<TextBlock>().Single();
                    var glyph = toggle.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                    Check(Equals(text.Foreground, toggle.Foreground) && Equals(glyph.Fill, toggle.Foreground) &&
                        WorkspaceContrast(((ISolidColorBrush)toggle.Foreground).Color, ((ISolidColorBrush)toggle.Background).Color) >= 4.5 &&
                        text.TextLayout.Width <= text.Bounds.Width + 1 && toggle.Bounds.Size == size,
                        $"Hover text and icon stay readable without shifting the target: {toggle.Name}, contrast={WorkspaceContrast(((ISolidColorBrush)toggle.Foreground).Color, ((ISolidColorBrush)toggle.Background).Color):0.00}, text={text.Foreground}, icon={glyph.Fill}, foreground={toggle.Foreground}, size={size}/{toggle.Bounds.Size}");
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using (var frame = shortcutTop.CaptureRenderedFrame())
                        frame?.Save(System.IO.Path.Combine(_root, $"visibility-hover-{toggle.Name}-{variant}.png"));
                    shortcutTop.MouseDown(position, MouseButton.Left);
                    shortcutTop.MouseUp(position, MouseButton.Left);
                    shortcutTop.MouseMove(center);
                    PumpFor(30);
                    Check(toggle.IsChecked == true && (ReferenceEquals(toggle, filter) ? hide : filter).IsChecked != true &&
                        ((ISolidColorBrush)toggle.Background).Color != idle && menu.IsOpen,
                        "Click toggles the real filter mode and keeps a filled selected state after hover: " + toggle.Name);
                    toggle.IsChecked = false;
                }
                using (var frame = shortcutTop.CaptureRenderedFrame())
                    frame?.Save(System.IO.Path.Combine(_root, "compact-branch-actions-" + variant + ".png"));
                menu.Close();
            }
        }
        finally
        {
            gateA.TrySetResult();
            gateB.TrySetResult();
            if (operationA != null) Wait(operationA);
            if (operationB != null) Wait(operationB);
            window.Close();
            repoA.Close();
            repoB.Close();
            Application.Current.RequestedThemeVariant = theme;
            Prefs.Instance.MainAccentColor = accent;
            Prefs.Instance.DefaultFontSize = fontSize;
        }
    }

    private static Color SampleFeedbackPixel(Window window, Control history)
    {
        var point = history.TranslatePoint(new Point(history.Bounds.Width / 2, 170), window).Value;
        using var frame = window.CaptureRenderedFrame();
        var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
        try
        {
            frame.CopyPixels(new PixelRect((int)point.X, (int)point.Y, 1, 1), buffer, 4, 4);
            var red = frame.Format == Avalonia.Platform.PixelFormat.Rgba8888 ? 0 : 2;
            return Color.FromRgb(System.Runtime.InteropServices.Marshal.ReadByte(buffer, red),
                System.Runtime.InteropServices.Marshal.ReadByte(buffer, 1), System.Runtime.InteropServices.Marshal.ReadByte(buffer, 2 - red));
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
    }
}

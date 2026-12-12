using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestDesignConsistency()
    {
        var path = NewRepository("consistent operation progress");
        Git(path, "commit", "--allow-empty", "-m", "Initial");
        Git(path, "remote", "add", "origin", path);
        var repo = Open(path);
        var theme = Application.Current.RequestedThemeVariant;
        try
        {
            var normal = new Button { Classes = { "flat" }, Content = "Normal", Width = 110, Height = 32 };
            var primary = new Button { Classes = { "flat", "primary" }, Content = "Primary", Width = 110, Height = 32 };
            var colored = new Button { Classes = { "flat" }, Content = "Custom", Width = 110, Height = 32, Background = Brushes.DarkGreen, Foreground = Brushes.White };
            var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Margin = new Thickness(16) };
            buttons.Children.Add(normal); buttons.Children.Add(primary); buttons.Children.Add(colored);
            var log = repo.CreateLog("Fetch + Subs");
            var canceled = 0;
            log.SetCancelAction(() => canceled++);
            var progress = new SourceGit.Views.OperationProgress
            {
                Log = log, Title = log.Name, RepositoryName = "modules/network/protocol", RepositoryPath = path + "/modules/network/protocol",
                Detail = "origin", OutputLine = "Receiving objects: 42%", Summary = "12/30", CompletedCount = 12, TotalCount = 30, IsIndeterminate = false,
            };
            var host = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            host.Children.Add(buttons); Grid.SetRow(progress, 1); host.Children.Add(progress);
            var window = new Window { Content = host, Width = 760, Height = 420 };
            window.Show();
            try
            {
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    Application.Current.RequestedThemeVariant = variant;
                    PumpFor(60);
                    var border = normal.GetVisualDescendants().OfType<Border>().Single(item => item.Name == "PART_Border");
                    Check(ReferenceEquals(normal.Background, window.FindResource(variant, "Button.Surface.Face")) &&
                        border.BoxShadow.Equals(window.FindResource(variant, "Button.Shadow.Rest")), "Normal buttons reuse the toolbar surface and resting shadow: " + variant);
                    var bounds = normal.Bounds.Size;
                    var center = normal.TranslatePoint(new Point(normal.Bounds.Width / 2, normal.Bounds.Height / 2), window).Value;
                    window.MouseMove(center);
                    PumpFor(30);
                    Check(border.BoxShadow.Equals(window.FindResource(variant, "Button.Shadow.Hover")) && normal.Bounds.Size == bounds,
                        $"Hover uses the shared shadow without moving the click target: {variant}, over={normal.IsPointerOver}, actual={border.BoxShadow}, expected={window.FindResource(variant, "Button.Shadow.Hover")}, size={normal.Bounds.Size}, before={bounds}");
                    window.MouseDown(center, MouseButton.Left);
                    PumpFor(20);
                    Check(border.BoxShadow[0].IsInset && normal.GetVisualDescendants().OfType<ContentPresenter>()
                        .Single(item => item.Name == "PART_ContentPresenter").RenderTransform != null,
                        "Pressed buttons use the shared inset feedback: " + variant);
                    window.MouseUp(center, MouseButton.Left);
                    normal.IsEnabled = false;
                    PumpFor(20);
                    Check(normal.Opacity == 0.4 && normal.Bounds.Size == bounds, "Disabled buttons retain their dimensions and share the disabled treatment: " + variant);
                    normal.IsEnabled = true;
                    var customCenter = colored.TranslatePoint(new Point(40, 12), window).Value;
                    window.MouseMove(customCenter);
                    PumpFor(20);
                    Check(colored.Background == Brushes.DarkGreen && colored.Foreground == Brushes.White,
                        "Shared feedback preserves custom action colors and text contrast: " + variant);
                    foreach (var width in new[] { 460, 760 })
                    {
                        window.Width = width;
                        window.MouseMove(new Point(4, 400));
                        PumpFor(60);
                        var bar = progress.FindControl<ProgressBar>("OperationProgressBar");
                        Check(!bar.IsIndeterminate && bar.Value == 12 && bar.Maximum == 30, "Shared progress uses real counts: " + variant + "/" + width);
                        var close = progress.FindControl<Button>("OperationCloseButton");
                        var cancel = progress.FindControl<Button>("OperationCancelButton");
                        Check(close.TranslatePoint(default, progress).Value.X > cancel.TranslatePoint(default, progress).Value.X &&
                            close.TranslatePoint(default, progress).Value.X + close.Bounds.Width <= progress.Bounds.Width,
                            "Log, cancel and hide actions stay ordered and inside the shared panel: " + variant + "/" + width);
                        CaptureUxFrame(window, $"design-consistency-{variant}-{width}");
                    }
                }
                var hidden = false;
                progress.CloseRequested += (_, _) => hidden = true;
                progress.FindControl<Button>("OperationCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(hidden && canceled == 0 && !log.IsComplete, "Hide requests never cancel a running operation");
                progress.FindControl<Button>("OperationCancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                progress.FindControl<Button>("OperationCancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(canceled == 1 && log.IsCancellationRequested && !log.CanCancel, "Cancel is separate, immediate and idempotent");
                log.Complete(false);
                PumpFor(20);
                Check(!progress.FindControl<ProgressBar>("OperationProgressBar").IsIndeterminate && !progress.FindControl<Button>("OperationCancelButton").IsEffectivelyVisible,
                    "Completed or canceled tasks stop animation and remove the stale cancel action");
            }
            finally { window.Close(); }

            var ordinaryLog = repo.CreateLog("Fetch");
            var ordinary = new Fetch(repo) { InProgress = true };
            typeof(Popup).GetMethod("Use", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(ordinary, [ordinaryLog]);
            var ordinaryCanceled = false;
            ordinaryLog.SetCancelAction(() => ordinaryCanceled = true);
            var page = new LauncherPage(new RepositoryNode { Id = path, Name = "Progress fixture" }, repo) { Popup = ordinary };
            var pageView = new SourceGit.Views.LauncherPage { DataContext = page };
            var pageWindow = new Window { Content = pageView, Width = 1050, Height = 800 };
            pageWindow.Show();
            try
            {
                PumpFor(100);
                var shared = pageView.GetVisualDescendants().OfType<SourceGit.Views.OperationProgress>().Single(item => item.IsEffectivelyVisible);
                Check(ReferenceEquals(shared.Log, ordinaryLog) && !shared.ShowCloseButton,
                    "Ordinary Fetch/Pull popups use the same progress layout without offering an unsafe modal hide action");
                shared.FindControl<Button>("OperationLogButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => pageWindow.OwnedWindows.OfType<SourceGit.Views.ViewLogs>().Any(), "Progress log action did not open its log window.");
                var details = pageWindow.OwnedWindows.OfType<SourceGit.Views.ViewLogs>().Single();
                Check(((ViewLogs)details.DataContext).SelectedLog == ordinaryLog, "The shared log action opens the exact running task");
                details.Close();
                Check(!ordinaryCanceled && !ordinaryLog.IsComplete, "Closing log details does not cancel the ordinary operation");
                ordinaryLog.Complete(false);
                ordinary.InProgress = false;
                PumpFor(60);
                Check(shared.IsEffectivelyVisible && shared.ShowCloseButton && shared.CloseSeconds == 0,
                    "Failed ordinary operations keep their summary visible until explicitly closed");
                Check(!shared.FindControl<ProgressBar>("OperationProgressBar").IsEffectivelyVisible,
                    "Completed failures cannot leave an animated activity bar behind");
                CaptureUxFrame(pageWindow, "design-consistency-ordinary-failure");
                shared.FindControl<Button>("OperationCloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(page.Popup == null && !ordinaryCanceled, "Closing a failed summary dismisses the popup without requesting cancellation");
            }
            finally { pageWindow.Close(); ordinary.Cleanup(); }

            var operation = new ToolbarRecursiveOperation(repo, ToolbarRecursiveOperationKind.FetchRecursively) { KeepWindowOpen = true };
            var operationView = new SourceGit.Views.ToolbarRecursiveOperation { DataContext = operation };
            var operationWindow = new Window { Content = operationView, Width = 1100, Height = 960 };
            operationWindow.Show();
            try
            {
                Check(!Wait(operation.Sure()) && operation.Log.IsSuccessful, "A real recursive fetch records a successful result and can remain open");
                PumpFor(60);
                var shared = operationView.FindControl<SourceGit.Views.OperationProgress>("ProgressView");
                Check(ReferenceEquals(shared.Log, operation.Log) && shared.RepositoryPath == operation.ProgressRepositoryPath,
                    "Recursive operations bind the same progress component to the current repository and log");
                Check(!shared.FindControl<ProgressBar>("OperationProgressBar").IsEffectivelyVisible,
                    "Successful recursive operations stop rendering the activity bar");
                CaptureUxFrame(operationWindow, "design-consistency-recursive");
            }
            finally { operationWindow.Close(); operation.Cleanup(); }

            foreach (var item in repo.Logs.Where(item => !item.IsComplete).ToArray()) item.Complete(true);
            var actionLog = repo.CreateLog("Custom action") ;
            actionLog.AutoCloseOnSuccess = true;
            var logWindow = new SourceGit.Views.ViewLogs { DataContext = new ViewLogs(repo) { SelectedLog = actionLog } };
            logWindow.Show();
            try
            {
                actionLog.Complete(true);
                PumpFor(60);
                var shared = logWindow.FindControl<SourceGit.Views.OperationProgress>("ProgressView");
                Check(shared.CloseSeconds > 0 && ReferenceEquals(shared.Log, actionLog), "Successful custom actions use the shared completion countdown and pulse");
                Invoke(logWindow, "OnStopProgressCountdown", null, new RoutedEventArgs());
                PumpFor(40);
                Check(shared.CloseSeconds == 0 && logWindow.IsVisible, "Keeping progress open stops auto-close without altering the completed task");
                var failure = repo.CreateLog("Failed custom action");
                failure.AutoCloseOnSuccess = true;
                ((ViewLogs)logWindow.DataContext).SelectedLog = failure;
                failure.Complete(false);
                PumpFor(80);
                Check(shared.CloseSeconds == 0 && logWindow.IsVisible && shared.Log.IsFailed, "Failed actions stay open and never start the success countdown");
                CaptureUxFrame(logWindow, "design-consistency-failed-action");
            }
            finally { logWindow.Close(); }
        }
        finally { repo.Close(); Application.Current.RequestedThemeVariant = theme; }
    }
}

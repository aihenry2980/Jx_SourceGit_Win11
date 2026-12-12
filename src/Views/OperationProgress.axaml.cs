using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace SourceGit.Views
{
    public partial class OperationProgress : UserControl
    {
        public static readonly StyledProperty<ViewModels.CommandLog> LogProperty = AvaloniaProperty.Register<OperationProgress, ViewModels.CommandLog>(nameof(Log));
        public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(Title), string.Empty);
        public static readonly StyledProperty<string> RepositoryNameProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(RepositoryName), string.Empty);
        public static readonly StyledProperty<string> RepositoryPathProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(RepositoryPath), string.Empty);
        public static readonly StyledProperty<string> DetailProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(Detail), string.Empty);
        public static readonly StyledProperty<string> OutputLineProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(OutputLine), string.Empty);
        public static readonly StyledProperty<string> RemoteNameProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(RemoteName), string.Empty);
        public static readonly StyledProperty<string> SummaryProperty = AvaloniaProperty.Register<OperationProgress, string>(nameof(Summary), string.Empty);
        public static readonly StyledProperty<int> CompletedCountProperty = AvaloniaProperty.Register<OperationProgress, int>(nameof(CompletedCount));
        public static readonly StyledProperty<int> TotalCountProperty = AvaloniaProperty.Register<OperationProgress, int>(nameof(TotalCount), 1);
        public static readonly StyledProperty<bool> IsIndeterminateProperty = AvaloniaProperty.Register<OperationProgress, bool>(nameof(IsIndeterminate), true);
        public static readonly StyledProperty<int> CloseSecondsProperty = AvaloniaProperty.Register<OperationProgress, int>(nameof(CloseSeconds));
        public static readonly StyledProperty<bool> ShowLogButtonProperty = AvaloniaProperty.Register<OperationProgress, bool>(nameof(ShowLogButton), true);
        public static readonly StyledProperty<bool> ShowCloseButtonProperty = AvaloniaProperty.Register<OperationProgress, bool>(nameof(ShowCloseButton), true);
        public static readonly StyledProperty<bool> ShowStopCountdownButtonProperty = AvaloniaProperty.Register<OperationProgress, bool>(nameof(ShowStopCountdownButton));
        public static readonly StyledProperty<bool> ReserveOutputSpaceProperty = AvaloniaProperty.Register<OperationProgress, bool>(nameof(ReserveOutputSpace));
        public static readonly StyledProperty<GridLength> CompletionSlotHeightProperty = AvaloniaProperty.Register<OperationProgress, GridLength>(nameof(CompletionSlotHeight), GridLength.Auto);
        public ViewModels.CommandLog Log { get => GetValue(LogProperty); set => SetValue(LogProperty, value); }
        public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
        public string RepositoryName { get => GetValue(RepositoryNameProperty); set => SetValue(RepositoryNameProperty, value); }
        public string RepositoryPath { get => GetValue(RepositoryPathProperty); set => SetValue(RepositoryPathProperty, value); }
        public string Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }
        public string OutputLine { get => GetValue(OutputLineProperty); set => SetValue(OutputLineProperty, value); }
        public string RemoteName { get => GetValue(RemoteNameProperty); set => SetValue(RemoteNameProperty, value); }
        public string Summary { get => GetValue(SummaryProperty); set => SetValue(SummaryProperty, value); }
        public int CompletedCount { get => GetValue(CompletedCountProperty); set => SetValue(CompletedCountProperty, value); }
        public int TotalCount { get => GetValue(TotalCountProperty); set => SetValue(TotalCountProperty, value); }
        public bool IsIndeterminate { get => GetValue(IsIndeterminateProperty); set => SetValue(IsIndeterminateProperty, value); }
        public int CloseSeconds { get => GetValue(CloseSecondsProperty); set => SetValue(CloseSecondsProperty, value); }
        public bool ShowLogButton { get => GetValue(ShowLogButtonProperty); set => SetValue(ShowLogButtonProperty, value); }
        public bool ShowCloseButton { get => GetValue(ShowCloseButtonProperty); set => SetValue(ShowCloseButtonProperty, value); }
        public bool ShowStopCountdownButton { get => GetValue(ShowStopCountdownButtonProperty); set => SetValue(ShowStopCountdownButtonProperty, value); }
        public bool ReserveOutputSpace { get => GetValue(ReserveOutputSpaceProperty); set => SetValue(ReserveOutputSpaceProperty, value); }
        public GridLength CompletionSlotHeight { get => GetValue(CompletionSlotHeightProperty); set => SetValue(CompletionSlotHeightProperty, value); }
        public event EventHandler<RoutedEventArgs> LogRequested;
        public event EventHandler<RoutedEventArgs> CloseRequested;
        public event EventHandler<RoutedEventArgs> StopCountdownRequested;
        public OperationProgress() => InitializeComponent();
        private void OnOpenLog(object sender, RoutedEventArgs e) { LogRequested?.Invoke(this, e); e.Handled = true; }
        private void OnClose(object sender, RoutedEventArgs e) { CloseRequested?.Invoke(this, e); e.Handled = true; }
        private void OnStopCountdown(object sender, RoutedEventArgs e) { StopCountdownRequested?.Invoke(this, e); e.Handled = true; }
        private void OnCancel(object sender, RoutedEventArgs e) { Log?.Cancel(); e.Handled = true; }
    }
}

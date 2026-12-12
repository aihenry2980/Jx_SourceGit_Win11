using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SourceGit.Views
{
    public partial class RepositoryToolbar : UserControl
    {
        private enum ToolbarGitButtonKind
        {
            Pull,
            SyncAll,
            FetchRecursively,
            Refresh,
            UndoRecentCommands,
            UpdateSubmodulesRecursively,
            CleanRecursively,
            StashAll,
        }

        private sealed record ToolbarGitCommandSpec(string MenuLabel, string WindowTitle, string Description, string CommandText, Action<ViewModels.Repository> OnSuccess = null);
        private static readonly TimeSpan TOOLBAR_FEEDBACK_MINIMUM_DURATION = TimeSpan.FromMilliseconds(450);

        private ContextMenu _activeToolbarGitCommandMenu = null;
        private readonly Dictionary<(ViewModels.Repository Repository, Control Visual), int> _toolbarButtonFeedbackRefCounts = [];
        private readonly Dictionary<(ViewModels.Repository Repository, Control Visual), int> _toolbarGroupFeedbackRefCounts = [];
        private readonly IDisposable[] _customActionColorBindings = new IDisposable[5];
        private ViewModels.Repository _feedbackRepository;
        private bool _feedbackVisible;

        public RepositoryToolbar()
        {
            InitializeComponent();
            foreach (var button in this.GetLogicalDescendants().OfType<Button>())
                if (button.Classes.Contains("toolbar_button") && button.Width > 0 && double.IsFinite(button.Width))
                    button.Width *= 1.1;
            AddHandler(PointerPressedEvent, OnToolbarButtonFeedbackPointerPressed, RoutingStrategies.Tunnel);
            DataContextChanged += OnToolbarDataContextChanged;
            SizeChanged += (_, _) =>
            {
                UpdateToolbarArrangement();
                UpdateRecursiveFetchProgressPlacement();
            };
        }

        private void OnRecursiveFetchProgressOpened(object sender, EventArgs e) => UpdateRecursiveFetchProgressPlacement();

        private void UpdateRecursiveFetchProgressPlacement()
        {
            if (FetchWithSubmodulesButton.TranslatePoint(default, this) is { } position)
                RecursiveFetchProgressPopup.VerticalOffset = Math.Max(2, Bounds.Height - position.Y - FetchWithSubmodulesButton.Bounds.Height + 2);
        }

        private void UpdateToolbarArrangement()
        {
            var separateRow = Bounds.Width < 1400;
            if (separateRow == _usesSeparateToolbarRow)
                return;
            _usesSeparateToolbarRow = separateRow;
            Grid.SetRow(CenterToolbarGroup, separateRow ? 1 : 0);
            Grid.SetColumn(CenterToolbarGroup, separateRow ? 0 : 1);
            Grid.SetColumnSpan(CenterToolbarGroup, separateRow ? 3 : 1);
        }

        private bool _usesSeparateToolbarRow;

        private void OnFindBranchesRecursively(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                this.ShowWindow(new ViewModels.FindBranchesRecursively(repo));
            e.Handled = true;
        }

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            ViewModels.Preferences.Instance.PropertyChanged += OnToolbarPreferencesChanged;
            _feedbackVisible = true;
            BindFeedbackRepository();
            RefreshCustomActionSlots();
        }

        protected override void OnUnloaded(RoutedEventArgs e)
        {
            ViewModels.Preferences.Instance.PropertyChanged -= OnToolbarPreferencesChanged;
            _feedbackVisible = false;
            BindFeedbackRepository();
            for (var i = 0; i < _customActionColorBindings.Length; i++)
            {
                _customActionColorBindings[i]?.Dispose();
                _customActionColorBindings[i] = null;
            }
            base.OnUnloaded(e);
        }

        private void OnToolbarPreferencesChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ViewModels.Preferences.ToolbarCustomActionSlots))
                RefreshCustomActionSlots();
        }

        private void OnToolbarDataContextChanged(object sender, EventArgs e)
        {
            _activeToolbarGitCommandMenu?.Close();
            BindFeedbackRepository();
            RefreshCustomActionSlots();
        }

        private void BindFeedbackRepository()
        {
            if (_feedbackRepository != null)
                _feedbackRepository.PropertyChanged -= OnRepositoryFetchActivityChanged;
            _feedbackRepository = _feedbackVisible ? DataContext as ViewModels.Repository : null;
            if (_feedbackRepository != null)
                _feedbackRepository.PropertyChanged += OnRepositoryFetchActivityChanged;
            RefreshToolbarFeedback();
        }

        private void OnRepositoryFetchActivityChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ViewModels.Repository.IsFetching))
                return;
            if (Dispatcher.UIThread.CheckAccess())
                RefreshToolbarFeedback();
            else
                Dispatcher.UIThread.Post(RefreshToolbarFeedback);
        }

        private void RefreshToolbarFeedback()
        {
            var owner = DataContext as ViewModels.Repository;
            foreach (var icon in this.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>())
            {
                if (icon.Classes.Contains("persistent_busy_indicator"))
                    continue;
                var running = _toolbarButtonFeedbackRefCounts.ContainsKey((owner, icon)) ||
                    (ReferenceEquals(icon, FetchOperationIcon) && owner?.IsRepositoryFetchRunning == true);
                icon.Classes.Set("rotating", _feedbackVisible && running);
            }
            foreach (var group in this.GetVisualDescendants().OfType<Control>().Where(control => control.Classes.Contains("toolbar_feedback_group")))
            {
                var running = _toolbarGroupFeedbackRefCounts.ContainsKey((owner, group)) ||
                    (ReferenceEquals(group, FetchFeedbackGroup) && owner?.IsFetching == true);
                group.Classes.Set("busy", _feedbackVisible && running);
            }
        }

        private async void OnToolbarButtonFeedbackPointerPressed(object sender, PointerPressedEventArgs e)
        {
            var source = e.Source as Visual;
            var button = source as Button ?? source?.GetVisualAncestors().OfType<Button>().FirstOrDefault();
            if (button == null || !button.Classes.Contains("toolbar_button"))
                return;

            var point = e.GetCurrentPoint(button);
            if (!point.Properties.IsLeftButtonPressed)
                return;

            var icon = FindToolbarOperationIcon(button);
            if (icon == null)
                return;

            var group = FindToolbarFeedbackGroup(button);
            var owner = DataContext as ViewModels.Repository;
            BeginToolbarButtonFeedback(owner, icon, group);
            await Task.Delay(TOOLBAR_FEEDBACK_MINIMUM_DURATION);
            EndToolbarButtonFeedback(owner, icon, group);
        }

        private async Task RunToolbarButtonOperationAsync(object sender, Button fallback, Func<Task> operation)
        {
            var button = sender as Button;
            if (button == null || !button.Classes.Contains("toolbar_button"))
                button = fallback;

            var icon = FindToolbarOperationIcon(button);
            if (icon == null)
            {
                await operation();
                return;
            }

            var startedAt = Stopwatch.GetTimestamp();
            var group = FindToolbarFeedbackGroup(button);
            var owner = DataContext as ViewModels.Repository;
            BeginToolbarButtonFeedback(owner, icon, group);
            try
            {
                await operation();
            }
            finally
            {
                var elapsed = Stopwatch.GetElapsedTime(startedAt);
                var remaining = TOOLBAR_FEEDBACK_MINIMUM_DURATION - elapsed;
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining);

                EndToolbarButtonFeedback(owner, icon, group);
            }
        }

        private static Control FindToolbarOperationIcon(Button button)
        {
            return button?.GetVisualDescendants()
                .OfType<Avalonia.Controls.Shapes.Path>()
                .FirstOrDefault(x => x.IsVisible && !x.Classes.Contains("persistent_busy_indicator"));
        }

        private static Control FindToolbarFeedbackGroup(Button button)
        {
            return button?.GetVisualAncestors()
                .OfType<Control>()
                .FirstOrDefault(x => x.Classes.Contains("toolbar_feedback_group"));
        }

        private void BeginToolbarButtonFeedback(ViewModels.Repository owner, Control icon, Control group)
        {
            var key = (owner, icon);
            _toolbarButtonFeedbackRefCounts[key] = _toolbarButtonFeedbackRefCounts.GetValueOrDefault(key) + 1;
            ChangeToolbarGroupFeedback(owner, group, 1);
            RefreshToolbarFeedback();
        }

        private void EndToolbarButtonFeedback(ViewModels.Repository owner, Control icon, Control group)
        {
            var key = (owner, icon);
            if (!_toolbarButtonFeedbackRefCounts.TryGetValue(key, out var count))
                return;

            if (count > 1)
                _toolbarButtonFeedbackRefCounts[key] = count - 1;
            else
                _toolbarButtonFeedbackRefCounts.Remove(key);
            ChangeToolbarGroupFeedback(owner, group, -1);
            RefreshToolbarFeedback();
        }

        private void BeginToolbarGroupFeedback(Control group) => ChangeToolbarGroupFeedback(DataContext as ViewModels.Repository, group, 1);
        private void EndToolbarGroupFeedback(Control group) => ChangeToolbarGroupFeedback(DataContext as ViewModels.Repository, group, -1);

        private void ChangeToolbarGroupFeedback(ViewModels.Repository owner, Control group, int delta)
        {
            if (group == null)
                return;
            var key = (owner, group);
            var count = _toolbarGroupFeedbackRefCounts.GetValueOrDefault(key) + delta;
            if (count > 0)
                _toolbarGroupFeedbackRefCounts[key] = count;
            else
                _toolbarGroupFeedbackRefCounts.Remove(key);
            RefreshToolbarFeedback();
        }

        private void OpenWithExternalTools(object sender, RoutedEventArgs ev)
        {
            if (sender is Button button && DataContext is ViewModels.Repository repo)
            {
                var fullpath = repo.FullPath;
                if (!Directory.Exists(fullpath))
                    return;

                var isMacOS = OperatingSystem.IsMacOS();
                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;

                RenderOptions.SetBitmapInterpolationMode(menu, BitmapInterpolationMode.HighQuality);
                RenderOptions.SetEdgeMode(menu, EdgeMode.Antialias);
                RenderOptions.SetTextRenderingMode(menu, TextRenderingMode.SubpixelAntialias);

                var explore = new MenuItem();
                explore.Header = App.Text("Repository.Explore");
                explore.Icon = this.CreateMenuIcon("Icons.Explore");
                explore.Tag = isMacOS ? "⌘+E" : "Ctrl+E";
                explore.Click += (_, e) =>
                {
                    Native.OS.OpenInFileManager(fullpath);
                    e.Handled = true;
                };

                var terminal = new MenuItem();
                terminal.Header = App.Text("Repository.Terminal");
                terminal.Icon = this.CreateMenuIcon("Icons.Terminal");
                terminal.Tag = isMacOS ? "Λ+`" : "Ctrl+`";
                terminal.Click += (_, e) =>
                {
                    Native.OS.OpenTerminal(fullpath);
                    e.Handled = true;
                };

                menu.Items.Add(explore);
                menu.Items.Add(terminal);
                // macOS has no launcher menu button, so keep these commands in its Open menu.
                if (isMacOS)
                {
                    var logs = new MenuItem { Header = App.Text("Repository.ViewLogs"), Icon = App.CreateMenuIcon("Icons.Logs") };
                    foreach (var item in CreateLogsMenuItems(repo))
                        logs.Items.Add(item);
                    var statistics = new MenuItem { Header = App.Text("Repository.Statistics"), Icon = App.CreateMenuIcon("Icons.Statistics") };
                    statistics.Click += OpenStatistics;
                    var compare = new MenuItem { Header = App.Text("Compare"), Icon = App.CreateMenuIcon("Icons.Compare") };
                    foreach (var item in CreateCompareMenuItems(repo))
                        compare.Items.Add(item);
                    menu.Items.Add(new MenuItem { Header = "-" });
                    menu.Items.Add(logs);
                    menu.Items.Add(statistics);
                    menu.Items.Add(compare);
                }
                if (OperatingSystem.IsWindows())
                {
                    var windowsTerminal = new MenuItem { Header = "Windows Terminal", Tag = "F12", Icon = this.CreateMenuIcon("Icons.Terminal") };
                    windowsTerminal.Click += (_, e) => { Native.OS.OpenWindowsTerminal(fullpath); e.Handled = true; };
                    menu.Items.Add(windowsTerminal);
                }

                var tools = Native.OS.ExternalTools;
                if (tools.Count > 0)
                {
                    menu.Items.Add(new MenuItem() { Header = "-" });

                    foreach (var tool in tools)
                    {
                        var dupTool = tool;

                        var item = new MenuItem();
                        item.Header = App.Text("Repository.OpenIn", dupTool.Name);
                        item.Icon = new Image { Width = 16, Height = 16, Source = dupTool.IconImage };

                        var options = dupTool.MakeLaunchOptions(fullpath);
                        var count = (dupTool.SupportOpenFolder ? 1 : 0) + (options?.Count ?? 0);
                        if (count == 0)
                            continue;

                        if (count == 1)
                        {
                            var args = fullpath.Quoted();
                            if (options is { Count: 1 })
                                args = options[0].Args;

                            item.Click += (_, e) =>
                            {
                                dupTool.Launch(args);
                                e.Handled = true;
                            };
                        }
                        else
                        {
                            foreach (var opt in options)
                            {
                                var subItem = new MenuItem();
                                subItem.Header = opt.Title;
                                subItem.Click += (_, e) =>
                                {
                                    dupTool.Launch(opt.Args);
                                    e.Handled = true;
                                };

                                item.Items.Add(subItem);
                            }

                            if (dupTool.SupportOpenFolder)
                            {
                                var open = new MenuItem();
                                open.Header = App.Text("Repository.OpenAsFolder");
                                open.Click += (_, e) =>
                                {
                                    dupTool.Launch(fullpath.Quoted());
                                    e.Handled = true;
                                };
                                item.Items.Add(new MenuItem() { Header = "-" });
                                item.Items.Add(open);
                            }
                        }

                        menu.Items.Add(item);
                    }
                }

                var urls = new Dictionary<string, string>();
                foreach (var r in repo.Remotes)
                {
                    if (r.TryGetVisitURL(out var visit))
                        urls.Add(r.Name, visit);
                }

                if (urls.Count > 0)
                {
                    menu.Items.Add(new MenuItem() { Header = "-" });

                    foreach (var (name, addr) in urls)
                    {
                        var dupUrl = addr;

                        var item = new MenuItem();
                        item.Header = App.Text("Repository.Visit", name);
                        item.Icon = this.CreateMenuIcon("Icons.Remotes");
                        item.Click += (_, e) =>
                        {
                            Native.OS.OpenBrowser(dupUrl);
                            e.Handled = true;
                        };

                        menu.Items.Add(item);
                    }
                }

                menu.Open(button);
                ev.Handled = true;
            }
        }

        private void OpenWithExternalToolsByHotKey(object sender, RoutedEventArgs e)
        {
            OpenWithExternalTools(OpenWithExternalToolsButton, e);
        }

        private void OnToolbarGitButtonContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (sender is Control control)
                OpenToolbarGitButtonContextMenu(control);

            e.Handled = true;
        }

        private void OnToolbarGitButtonPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is not Control control)
                return;

            var point = e.GetCurrentPoint(control);
            if (!point.Properties.IsRightButtonPressed)
                return;

            OpenToolbarGitButtonContextMenu(control);
            e.Handled = true;
        }

        private async void OpenStatistics(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await this.ShowDialogAsync(new ViewModels.Statistics(repo.FullPath));
                e.Handled = true;
            }
        }

        internal static IReadOnlyList<MenuItem> CreateCompareMenuItems(ViewModels.Repository repo)
        {
            if (repo.CurrentBranch == null)
                return [new MenuItem { Header = "Current branch is not available for this repository.", IsEnabled = false }];

            var candidates = BuildCrossRepoCompareCandidates(repo);
            if (candidates.Count == 0)
                return [new MenuItem { Header = "No open repo on the same remote with a different branch.", IsEnabled = false }];

            var items = new List<MenuItem>();

            foreach (var candidate in candidates)
            {
                var otherRepo = candidate.Repository;
                var item = new MenuItem();
                item.Header = candidate.MenuText;
                item.Icon = App.CreateMenuIcon("Icons.Compare");
                item.Click += (_, ev) =>
                {
                    App.ShowWindow(new ViewModels.CrossRepositoryCompare(
                        repo,
                        ResolveRepoDisplayName(repo.FullPath),
                        otherRepo,
                        candidate.DisplayName));
                    ev.Handled = true;
                };
                items.Add(item);
            }

            return items;
        }

        private async void OpenConfigure(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await this.ShowDialogAsync(new ViewModels.RepositoryConfigure(repo));
                e.Handled = true;
            }
        }

        private void OpenSubmoduleCommitFlow(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                repo.OpenSubmoduleCommitFlow();
                e.Handled = true;
            }
        }

        private async Task OpenCustomActionsConfigureAsync(ViewModels.Repository repo, bool addNewAction)
        {
            var vm = new ViewModels.RepositoryConfigure(repo);
            if (addNewAction)
                vm.AddNewCustomAction();

            var dialog = new RepositoryConfigure()
            {
                DataContext = vm,
            };
            dialog.OpenCustomActionTab();
            if (addNewAction)
            {
                var action = vm.SelectedCustomAction;
                dialog.Closing += (_, e) =>
                {
                    if (!e.Cancel && string.IsNullOrWhiteSpace(action.Executable))
                    {
                        repo.Settings.RemoveCustomAction(action);
                        if (vm.SelectedCustomAction == action)
                            vm.SelectedCustomAction = null;
                    }
                };
                dialog.Opened += (_, _) => Dispatcher.UIThread.Post(async () =>
                {
                    if (dialog.IsVisible)
                        await dialog.SelectExecutableForCustomActionAsync(action);
                }, DispatcherPriority.Loaded);
            }
            await App.ShowDialog(dialog);
            RefreshCustomActionSlots();
        }

        private void RefreshCustomActionSlots()
        {
            var actions = (DataContext as ViewModels.Repository)?.GetCustomActions(Models.CustomActionScope.Repository);
            var slots = new[] { CustomActionSlot0Button, CustomActionSlot1Button, CustomActionSlot2Button, CustomActionSlot3Button, CustomActionSlot4Button };
            AddCustomActionShortcutButton.IsVisible = ViewModels.Preferences.Instance.ToolbarCustomActionSlots < slots.Length;
            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                slot.IsVisible = i < ViewModels.Preferences.Instance.ToolbarCustomActionSlots;
                var action = actions != null && i < actions.Count ? actions[i].Item1 : null;
                slot.Tag = action;
                _customActionColorBindings[i]?.Dispose();
                _customActionColorBindings[i] = null;
                if (action != null)
                    _customActionColorBindings[i] = slot.Bind(BackgroundProperty, new Avalonia.Data.Binding(nameof(Models.CustomAction.Color))
                        { Source = action, Converter = Converters.CommitConverters.UInt32ToBrush });
                else
                    slot.ClearValue(BackgroundProperty);
                slot.Content = CreateToolbarCustomActionContent(action);
                ToolTip.SetTip(slot, action == null ? "Add a repository custom action" : action.Name);
                slot.ContextMenu = null;
                if (action == null && DataContext is ViewModels.Repository repo)
                {
                    var delete = new MenuItem
                    {
                        Header = App.Text("RepositoryToolbar.RemoveActionButton"),
                        Icon = App.CreateMenuIcon("Icons.Delete"),
                    };
                    delete.Click += (_, e) =>
                    {
                        var preferences = ViewModels.Preferences.Instance;
                        if (ReferenceEquals(DataContext, repo) && slot.Tag == null &&
                            preferences.ToolbarCustomActionSlots > repo.GetCustomActions(Models.CustomActionScope.Repository).Count)
                        {
                            preferences.ToolbarCustomActionSlots--;
                            preferences.Save();
                        }
                        e.Handled = true;
                    };
                    slot.ContextMenu = new ContextMenu { Items = { delete } };
                }
            }
        }

        private async void OnAddCustomActionShortcut(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (DataContext is not ViewModels.Repository repo || _isAddingCustomActionShortcut)
                return;

            _isAddingCustomActionShortcut = true;
            var preferences = ViewModels.Preferences.Instance;
            var previousSlots = preferences.ToolbarCustomActionSlots;
            var actionCount = repo.GetCustomActions(Models.CustomActionScope.Repository).Count;
            try
            {
                if (actionCount >= previousSlots && previousSlots < 5)
                    preferences.ToolbarCustomActionSlots = previousSlots + 1;
                if (actionCount <= previousSlots)
                {
                    await OpenCustomActionsConfigureAsync(repo, true);
                    if (repo.GetCustomActions(Models.CustomActionScope.Repository).Count <= actionCount)
                        preferences.ToolbarCustomActionSlots = previousSlots;
                }
                preferences.Save();
            }
            finally
            {
                _isAddingCustomActionShortcut = false;
                RefreshCustomActionSlots();
            }
        }

        private bool _isAddingCustomActionShortcut;

        private void OnOpenWindowsTerminal(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                Native.OS.OpenWindowsTerminal(repo.FullPath);
            e.Handled = true;
        }

        private static Control CreateToolbarCustomActionContent(Models.CustomAction action)
        {
            var isConfigured = action != null;
            var icon = new Avalonia.Controls.Shapes.Path
            {
                Width = 14,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                Data = App.Current?.FindResource(isConfigured ? "Icons.Action" : "Icons.Plus") as StreamGeometry,
            };
            var label = new TextBlock
            {
                Classes = { "toolbar_label" },
                FontWeight = isConfigured ? FontWeight.SemiBold : FontWeight.Normal,
                Text = isConfigured ? action.Name : "Add action",
            };
            if (isConfigured)
            {
                icon.Bind(Avalonia.Controls.Shapes.Path.FillProperty, new Avalonia.Data.Binding(nameof(Models.CustomAction.Color))
                    { Source = action, Converter = Converters.CommitConverters.UInt32ToContrastBrush });
                label.Bind(TextBlock.ForegroundProperty, new Avalonia.Data.Binding(nameof(Models.CustomAction.Color))
                    { Source = action, Converter = Converters.CommitConverters.UInt32ToContrastBrush });
            }
            else
            {
                icon.Bind(Avalonia.Controls.Shapes.Path.FillProperty, new Avalonia.Data.Binding(nameof(ViewModels.Preferences.MainAccentBrush))
                    { Source = ViewModels.Preferences.Instance });
            }

            return new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new Border
                    {
                        Width = 24,
                        Height = 24,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Background = Brushes.Transparent,
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(4),
                        Child = icon,
                    },
                    label,
                },
            };
        }

        private async void ExecuteToolbarCustomAction(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || DataContext is not ViewModels.Repository repo)
                return;

            if (button.Tag is Models.CustomAction action)
                await repo.ExecCustomActionAsync(action, null);
            else
                await OpenCustomActionsConfigureAsync(repo, true);

            e.Handled = true;
        }

        private Control CreateCustomActionMenuHeader(ViewModels.CustomActionContextMenuLabel label, EventHandler<RoutedEventArgs> onDelete)
        {
            var grid = new Grid()
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                MinWidth = 240,
            };

            var name = new TextBlock()
            {
                Text = label.Name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var content = new StackPanel()
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
            };
            content.Children.Add(name);

            if (label.IsGlobal)
            {
                content.Children.Add(new Border()
                {
                    Margin = new Thickness(4, 0, 0, 0),
                    Height = 16,
                    Background = Brushes.Green,
                    CornerRadius = new CornerRadius(8),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock()
                    {
                        Text = "GLOBAL",
                        Margin = new Thickness(8, 0),
                        FontSize = 10,
                        Foreground = Brushes.White,
                    },
                });
            }

            var deleteIcon = this.CreateMenuIcon("Icons.Close");
            if (deleteIcon != null)
            {
                deleteIcon.Width = 8;
                deleteIcon.Height = 8;
                deleteIcon.Fill = Brushes.Gray;
            }

            var delete = new Button()
            {
                Width = 20,
                Height = 20,
                Margin = new Thickness(12, 0, 0, 0),
                Padding = new Thickness(0),
                Content = deleteIcon,
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            delete.Classes.Add("icon_button");
            ToolTip.SetTip(delete, label.IsGlobal ? "Delete global action" : "Delete repository action");
            delete.Click += onDelete;

            Grid.SetColumn(content, 0);
            Grid.SetColumn(delete, 1);
            grid.Children.Add(content);
            grid.Children.Add(delete);

            return grid;
        }

        private async Task DeleteCustomActionAsync(ViewModels.Repository repo, Models.CustomAction action, bool isGlobal)
        {
            if (isGlobal)
            {
                ViewModels.Preferences.Instance.CustomActions.Remove(action);
                ViewModels.Preferences.Instance.Save();
            }
            else
            {
                repo.Settings.RemoveCustomAction(action);
                await repo.Settings.SaveAsync();
            }

            RefreshCustomActionSlots();
        }

        private async void Fetch(object sender, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(
                    sender,
                    FetchButton,
                    () => repo.FetchAsync(e.KeyModifiers is KeyModifiers.Control));
            }
        }

        private async void FetchDirectlyByHotKey(object sender, RoutedEventArgs e)
        {
            if (App.GetLauncher() is { CommandPalette: { } })
                return;

            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(sender, FetchButton, () => repo.FetchAsync(true));
            }
        }

        private async void FetchRecursivelyWithOptionalPrune(object sender, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(
                    sender,
                    FetchWithSubmodulesButton,
                    repo.FetchAndPruneAllRepositoriesInBackgroundAsync);
            }
        }

        private async void FetchAndPruneRecursively(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(
                    sender,
                    FetchWithSubmodulesButton,
                    repo.FetchAndPruneAllRepositoriesInBackgroundAsync);
            }
        }

        private async void RefreshHistoryGraph(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(sender, RefreshButton, () =>
                {
                    repo.RefreshSuperProjectSubmodulePointer();
                    repo.RefreshBranches();
                    repo.RefreshCommits();
                    return Task.CompletedTask;
                });
            }
        }

        private async void UndoRecentCommands(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            await RunToolbarButtonOperationAsync(sender, UndoRecentCommandsButton, async () =>
            {
                if (sender is Control control)
                    await OpenUndoRecentCommandsMenuAsync(control);
            });
        }

        private async void UndoLastRebase(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            await RunToolbarButtonOperationAsync(
                sender,
                UndoRecentCommandsButton,
                () => OpenUndoRecentCommandsMenuAsync(UndoRecentCommandsButton));
        }

        private async void UpdateSubmodulesRecursively(object sender, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo && repo.CanCreatePopup())
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(sender, UpdateSubmodulesRecursivelyButton, () =>
                {
                    if (OperatingSystem.IsWindows() &&
                        e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
                        TryLaunchTortoiseGit(repo.FullPath, "subupdate"))
                        return Task.CompletedTask;

                    OpenToolbarRecursiveOperationWindow(new ViewModels.ToolbarRecursiveOperation(
                        repo,
                        ViewModels.ToolbarRecursiveOperationKind.UpdateSubmodulesRecursively));
                    return Task.CompletedTask;
                });
            }
        }

        private void UpdateSubmodulesRecursively(object sender, RoutedEventArgs e)
        {
            UpdateSubmodulesRecursivelyByHotKey(sender, e);
        }

        private async void UpdateSubmodulesRecursivelyByHotKey(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo && repo.CanCreatePopup())
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(sender, UpdateSubmodulesRecursivelyButton, () =>
                {
                    OpenToolbarRecursiveOperationWindow(new ViewModels.ToolbarRecursiveOperation(
                        repo,
                        ViewModels.ToolbarRecursiveOperationKind.UpdateSubmodulesRecursively));
                    return Task.CompletedTask;
                });
            }
        }

        private async void RestoreCleanStateRecursively(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo && repo.CanCreatePopup())
            {
                var confirmed = await App.AskConfirmAsync(
                    "Restore the parent repository and all initialized submodules to a clean tracked state?\n\nThis will permanently discard tracked changes, but it will keep untracked files.",
                    Models.ConfirmButtonType.YesNo);
                if (!confirmed)
                {
                    e.Handled = true;
                    return;
                }

                OpenToolbarRecursiveOperationWindow(new ViewModels.ToolbarRecursiveOperation(
                    repo,
                    ViewModels.ToolbarRecursiveOperationKind.RestoreCleanStateRecursively));
                e.Handled = true;
            }
        }

        private async void SyncAll(object sender, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo && repo.CanCreatePopup())
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(sender, PullWithSubmodulesButton, () =>
                {
                    var needsSelection = repo.Submodules.Count > 0 && repo.Settings?.NeedsRecursiveSubmoduleUpdateTargetsConfiguration() == true;
                    var kind = e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)
                        ? ViewModels.ToolbarRecursiveOperationKind.PullUpdateAndFetchPruneRecursively
                        : ViewModels.ToolbarRecursiveOperationKind.PullAndUpdateSubmodulesRecursively;
                    var popup = new ViewModels.ToolbarRecursiveOperation(
                        repo,
                        kind,
                        needsSelection);
                    OpenToolbarRecursiveOperationWindow(popup);
                    return Task.CompletedTask;
                });
            }
        }

        private void OnPullSubmoduleOptionsClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Control control)
                OpenSyncAllContextMenu(control);
            e.Handled = true;
        }

        private void OnSyncAllContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (sender is Control control)
                OpenSyncAllContextMenu(control);

            e.Handled = true;
        }

        private void OnSyncAllPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is not Control control)
                return;

            var point = e.GetCurrentPoint(control);
            if (!point.Properties.IsRightButtonPressed)
                return;

            OpenSyncAllContextMenu(control);
            e.Handled = true;
        }

        private void OpenSyncAllContextMenu(Control control)
        {
            if (DataContext is not ViewModels.Repository repo || !repo.CanCreatePopup())
                return;

            _activeToolbarGitCommandMenu?.Close();
            var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
            _activeToolbarGitCommandMenu = menu;
            menu.Closed += (_, _) =>
            {
                if (ReferenceEquals(_activeToolbarGitCommandMenu, menu))
                    _activeToolbarGitCommandMenu = null;
            };

            var choose = new MenuItem();
            choose.Header = App.Text("Toolbar.ChooseSubmodules");
            choose.Icon = App.CreateMenuIcon("Icons.Submodule");
            choose.IsEnabled = repo.Submodules.Count > 0;
            choose.Click += (_, ev) =>
            {
                menu.Close();
                Dispatcher.UIThread.Post(() =>
                {
                    OpenToolbarRecursiveOperationWindow(new ViewModels.ToolbarRecursiveOperation(
                        repo,
                        ViewModels.ToolbarRecursiveOperationKind.PullAndUpdateSubmodulesRecursively,
                        true,
                        true));
                }, DispatcherPriority.Background);
                ev.Handled = true;
            };

            menu.Items.Add(choose);
            menu.Items.Add(new MenuItem() { Header = "-" });
            AddToolbarGitCommandEditorMenuItems(menu, repo, ToolbarGitButtonKind.SyncAll);
            menu.Open(control);
        }

        private void OpenToolbarGitButtonContextMenu(Control control)
        {
            if (DataContext is not ViewModels.Repository repo || !repo.CanCreatePopup())
                return;

            if (!TryGetToolbarGitButtonKind(control.Tag as string, out var kind))
                return;

            _activeToolbarGitCommandMenu?.Close();
            var menu = new ContextMenu();
            menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
            menu.Closed += (_, _) =>
            {
                if (ReferenceEquals(control.ContextMenu, menu))
                    control.ContextMenu = null;

                if (ReferenceEquals(_activeToolbarGitCommandMenu, menu))
                    _activeToolbarGitCommandMenu = null;
            };

            AddToolbarGitCommandEditorMenuItems(menu, repo, kind);
            if (menu.Items.Count > 0)
            {
                control.ContextMenu = menu;
                _activeToolbarGitCommandMenu = menu;
                menu.Open(control);
            }
        }

        private void AddToolbarGitCommandEditorMenuItems(ContextMenu menu, ViewModels.Repository repo, ToolbarGitButtonKind kind)
        {
            AddToolbarGitCommandEditorMenuItem(menu, repo, kind, false);

            if (kind is ToolbarGitButtonKind.SyncAll)
                AddToolbarGitCommandEditorMenuItem(menu, repo, kind, true);
        }

        private void AddToolbarGitCommandEditorMenuItem(ContextMenu menu, ViewModels.Repository repo, ToolbarGitButtonKind kind, bool alternateMode)
        {
            var item = new MenuItem();
            item.Header = alternateMode ? "Edit Ctrl command..." : "Edit command...";
            item.Icon = App.CreateMenuIcon("Icons.Edit");
            item.Click += async (_, e) =>
            {
                menu.Close();
                var spec = await BuildToolbarGitCommandSpecAsync(repo, kind, alternateMode);
                if (spec == null)
                {
                    App.SendNotification("Toolbar Git Command", "No editable git command is available for this button right now.");
                    e.Handled = true;
                    return;
                }

                OpenToolbarGitCommandEditor(spec, repo);
                e.Handled = true;
            };
            menu.Items.Add(item);
        }

        private void OpenToolbarGitCommandEditor(ToolbarGitCommandSpec spec, ViewModels.Repository repo)
        {
            App.ShowWindow(new ToolbarGitCommandEditorWindow()
            {
                DataContext = new ViewModels.ToolbarGitCommandEditor(
                    repo,
                    spec.WindowTitle,
                    spec.Description,
                    spec.CommandText,
                    spec.OnSuccess == null ? null : () => spec.OnSuccess(repo)),
            });
        }

        private async Task<ToolbarGitCommandSpec> BuildToolbarGitCommandSpecAsync(ViewModels.Repository repo, ToolbarGitButtonKind kind, bool alternateMode)
        {
            return kind switch
            {
                ToolbarGitButtonKind.Pull => BuildPullCommandSpec(repo),
                ToolbarGitButtonKind.SyncAll => BuildSyncAllCommandSpec(repo, alternateMode),
                ToolbarGitButtonKind.FetchRecursively => await BuildFetchRecursivelyCommandSpecAsync(repo, alternateMode),
                ToolbarGitButtonKind.Refresh => BuildRefreshCommandSpec(repo),
                ToolbarGitButtonKind.UndoRecentCommands => BuildUndoRecentCommandsCommandSpec(repo),
                ToolbarGitButtonKind.UpdateSubmodulesRecursively => BuildUpdateSubmodulesCommandSpec(repo),
                ToolbarGitButtonKind.CleanRecursively => BuildCleanRecursivelyCommandSpec(repo),
                ToolbarGitButtonKind.StashAll => BuildStashAllCommandSpec(repo),
                _ => null,
            };
        }

        private ToolbarGitCommandSpec BuildPullCommandSpec(ViewModels.Repository repo)
        {
            var pull = new ViewModels.Pull(repo, null, false);
            if (pull.SelectedRemote == null || pull.SelectedBranch == null)
                return null;

            var builder = new StringBuilder();
            builder.AppendLine("# Pull only the top repository; submodule recursion is explicitly disabled.");
            builder.Append("git pull --verbose --progress --no-recurse-submodules --no-rebase ")
                .Append(Quote(pull.SelectedRemote.Name))
                .Append(' ')
                .Append(Quote(pull.SelectedBranch.Name));

            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Pull Top Repository Command",
                "Edit the direct pull command for the checked-out branch in the top repository. Submodules are not touched.",
                builder.ToString(),
                RefreshRepositoryAfterToolbarGitCommand);
        }

        private ToolbarGitCommandSpec BuildSyncAllCommandSpec(ViewModels.Repository repo, bool alternateMode)
        {
            var pull = new ViewModels.Pull(repo, null, false);
            if (pull.SelectedRemote == null || pull.SelectedBranch == null)
                return null;

            var targets = GetSelectedSubmoduleTargets(repo);
            var builder = new StringBuilder();
            builder.Append("git pull --verbose --progress --no-rebase ")
                .Append(Quote(pull.SelectedRemote.Name))
                .Append(' ')
                .Append(Quote(pull.SelectedBranch.Name))
                .AppendLine();
            builder.Append("git submodule update --recursive --init");
            foreach (var target in targets)
                builder.Append(' ').Append(Quote(target));

            if (targets.Count == 0)
                builder.Append(" -- <selected-submodules...>");
            else
                builder.Insert("git submodule update --recursive --init".Length, " --");

            if (alternateMode)
            {
                builder.AppendLine();
                builder.AppendLine("# Ctrl mode also performs recursive fetch+prune for the root repo and configured submodules.");
                builder.Append("git fetch --progress --verbose --no-tags --prune ")
                    .Append(Quote(repo.GetPreferredRemoteNameForToolbarCommandEditor() ?? "origin"));
            }

            return new ToolbarGitCommandSpec(
                alternateMode ? "Edit Ctrl command..." : "Edit command...",
                alternateMode ? "Edit Pull + Submodules Ctrl Command" : "Edit Pull + Submodules Command",
                "Edit the Pull + Submodules command sequence. Commands run top to bottom in the repository logs window.",
                builder.ToString(),
                RefreshRepositoryAfterToolbarGitCommand);
        }

        private async Task<ToolbarGitCommandSpec> BuildFetchRecursivelyCommandSpecAsync(ViewModels.Repository repo, bool alternateMode)
        {
            var builder = new StringBuilder();
            foreach (var remote in repo.GetFetchRemoteNamesForCurrentRepositoryForToolbarCommandEditor())
            {
                builder.Append("git fetch --progress --verbose --no-tags --prune --no-recurse-submodules ")
                    .Append(Quote(remote))
                    .AppendLine();
            }

            var submodules = await new Commands.QuerySubmodules(repo.FullPath, int.MaxValue, false).GetResultAsync();
            foreach (var submodule in submodules)
            {
                var submoduleRoot = Native.OS.GetAbsPath(repo.FullPath, submodule.Path).Replace('\\', '/');
                var gitDir = Path.Combine(submoduleRoot, ".git");
                if (!Directory.Exists(submoduleRoot) || (!Directory.Exists(gitDir) && !File.Exists(gitDir)))
                    continue;

                var remotes = await repo.GetFetchRemoteNamesForRepositoryForToolbarCommandEditorAsync(submoduleRoot);
                foreach (var remote in remotes)
                {
                    builder.Append("git -C ")
                        .Append(Quote(submoduleRoot))
                        .Append(" fetch --progress --verbose --no-tags --prune --no-recurse-submodules ")
                        .Append(Quote(remote))
                        .AppendLine();
                }
            }

            if (builder.Length == 0)
                return null;

            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Fetch + Prune All Repositories Command",
                "Edit the sequential fetch and prune commands for the top repository and every initialized nested submodule.",
                builder.ToString().TrimEnd(),
                r => r.MarkFetched());
        }

        private ToolbarGitCommandSpec BuildRefreshCommandSpec(ViewModels.Repository repo)
        {
            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Refresh Command",
                "Edit the git query sequence used to refresh the history graph. Empty lines and comment lines are ignored.",
                "# Refresh branches\n" +
                "git branch --all --verbose\n" +
                "# Refresh recent history\n" +
                "git log --decorate --oneline -n 3000\n" +
                "# Refresh submodule states\n" +
                "git submodule status",
                RefreshRepositoryAfterToolbarGitCommand);
        }

        private ToolbarGitCommandSpec BuildUndoRecentCommandsCommandSpec(ViewModels.Repository repo)
        {
            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Undo Recent Commands",
                "Edit the undo helper sequence. Replace the placeholder reset target before running.",
                "git reflog -n 4 HEAD\n# Replace <target-sha> with the commit you want to reset to.\ngit reset --hard <target-sha>",
                RefreshRepositoryAfterToolbarGitCommand);
        }

        private ToolbarGitCommandSpec BuildUpdateSubmodulesCommandSpec(ViewModels.Repository repo)
        {
            var targets = GetSelectedSubmoduleTargets(repo);
            var builder = new StringBuilder("git submodule update --recursive --init");
            if (targets.Count == 0)
            {
                builder.Append(" -- <selected-submodules...>");
            }
            else
            {
                builder.Append(" --");
                foreach (var target in targets)
                    builder.Append(' ').Append(Quote(target));
            }

            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Update Submodules Command",
                "Edit the recursive submodule update command. This runs in the repository logs window.",
                builder.ToString(),
                RefreshRepositoryAfterToolbarGitCommand);
        }

        private ToolbarGitCommandSpec BuildCleanRecursivelyCommandSpec(ViewModels.Repository repo)
        {
            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Clean R Command",
                "Edit the destructive recursive tracked-reset sequence. Commands run top to bottom in the repository logs window.",
                "# Danger: this discards tracked changes but keeps untracked files.\n" +
                "git reset --hard\n" +
                "git submodule foreach --recursive \"git reset --hard\"\n" +
                "git submodule update --recursive --init",
                RefreshRepositoryAfterToolbarGitCommand);
        }

        private ToolbarGitCommandSpec BuildStashAllCommandSpec(ViewModels.Repository repo)
        {
            return new ToolbarGitCommandSpec(
                "Edit command...",
                "Edit Stash Command",
                "Edit the default stash command template. This runs in the repository logs window.",
                "git stash push --include-untracked -m \"WIP\"",
                r =>
                {
                    r.RefreshWorkingCopyChanges();
                    r.RefreshStashes();
                });
        }

        private static bool TryGetToolbarGitButtonKind(string tag, out ToolbarGitButtonKind kind)
        {
            return Enum.TryParse(tag, out kind);
        }

        private static List<(ViewModels.Repository Repository, string DisplayName, string MenuText)> BuildCrossRepoCompareCandidates(ViewModels.Repository current)
        {
            var currentRemoteKey = GetRepoCompareRemoteKey(current);
            if (string.IsNullOrWhiteSpace(currentRemoteKey))
                return [];

            var currentBranch = current.CurrentBranch?.FriendlyName;
            if (string.IsNullOrWhiteSpace(currentBranch))
                return [];

            var launcher = App.GetLauncher();
            if (launcher == null)
                return [];

            var results = new List<(ViewModels.Repository Repository, string DisplayName, string MenuText)>();
            foreach (var page in launcher.Pages)
            {
                if (page.Data is not ViewModels.Repository other)
                    continue;

                if (other == current || other.FullPath.Equals(current.FullPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (other.CurrentBranch == null)
                    continue;

                if (other.CurrentBranch.FriendlyName.Equals(currentBranch, StringComparison.Ordinal))
                    continue;

                var otherRemoteKey = GetRepoCompareRemoteKey(other);
                if (!otherRemoteKey.Equals(currentRemoteKey, StringComparison.Ordinal))
                    continue;

                var displayName = ResolveRepoDisplayName(other.FullPath);
                results.Add((other, displayName, $"{displayName} [{other.CurrentBranch.FriendlyName}]"));
            }

            results.Sort((a, b) => string.Compare(a.MenuText, b.MenuText, StringComparison.OrdinalIgnoreCase));
            return results;
        }

        private static string ResolveRepoDisplayName(string repoPath)
        {
            if (string.IsNullOrWhiteSpace(repoPath))
                return "(unknown)";

            return Path.GetFileName(repoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        private static string GetRepoCompareRemoteKey(ViewModels.Repository repo)
        {
            if (repo?.Remotes == null || repo.Remotes.Count == 0)
                return string.Empty;

            var preferred = repo.Settings?.DefaultRemote;
            var remote = !string.IsNullOrWhiteSpace(preferred)
                ? repo.Remotes.FirstOrDefault(x => x.Name.Equals(preferred, StringComparison.Ordinal))
                : null;
            remote ??= repo.Remotes[0];

            var raw = remote.TryGetVisitURL(out var visit) ? visit : remote.URL;
            return NormalizeRepoCompareRemoteKey(raw);
        }

        private static string NormalizeRepoCompareRemoteKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            var normalized = raw.Trim().Replace('\\', '/').TrimEnd('/');
            if (normalized.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(0, normalized.Length - 4);

            return normalized.ToLowerInvariant();
        }

        private static List<string> GetSelectedSubmoduleTargets(ViewModels.Repository repo)
        {
            var saved = repo.Settings?.GetRecursiveSubmoduleUpdateTargets() ?? [];
            if (saved.Count == 0)
                return repo.Submodules.Select(x => x.Path).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();

            var available = new HashSet<string>(repo.Submodules.Select(x => x.Path), StringComparer.Ordinal);
            return saved.Where(x => !string.IsNullOrWhiteSpace(x) && available.Contains(x)).ToList();
        }

        private static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "\"\"";

            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static void RefreshRepositoryAfterToolbarGitCommand(ViewModels.Repository repo)
        {
            repo.RefreshBranches();
            repo.RefreshCommits();
            repo.RefreshSubmodules();
            repo.RefreshWorkingCopyChanges();
            repo.RefreshStashes();
        }

        [SupportedOSPlatform("windows")]
        private static bool TryLaunchTortoiseGit(string repoPath, string command)
        {
            if (!OperatingSystem.IsWindows())
            {
                App.SendNotification("TortoiseGit", "TortoiseGit handoff is only available on Windows.");
                return false;
            }

            var proc = ResolveTortoiseGitProcPath();
            if (string.IsNullOrWhiteSpace(proc))
            {
                App.SendNotification("TortoiseGit", "TortoiseGitProc.exe was not found. Please confirm that TortoiseGit is installed.");
                return false;
            }

            try
            {
                Process.Start(new ProcessStartInfo()
                {
                    FileName = proc,
                    Arguments = $"/command:{command} /path:{repoPath.Quoted()}",
                    WorkingDirectory = repoPath,
                    UseShellExecute = true,
                });
                return true;
            }
            catch (Exception ex)
            {
                App.SendNotification("TortoiseGit", $"Failed to launch TortoiseGit {command}: {ex.Message}");
                return false;
            }
        }

        [SupportedOSPlatform("windows")]
        private static string ResolveTortoiseGitProcPath()
        {
            static string TryRegistry(Microsoft.Win32.RegistryHive hive, Microsoft.Win32.RegistryView view)
            {
                try
                {
                    var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view);
                    using var appPaths = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\TortoiseGitProc.exe");
                    if (appPaths?.GetValue(null) is string value && File.Exists(value))
                        return value;
                }
                catch
                {
                    // Ignore registry lookup failures.
                }

                return string.Empty;
            }

            var proc = TryRegistry(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
            if (!string.IsNullOrWhiteSpace(proc))
                return proc;

            proc = TryRegistry(Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Registry64);
            if (!string.IsNullOrWhiteSpace(proc))
                return proc;

            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TortoiseGit", "bin", "TortoiseGitProc.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "TortoiseGit", "bin", "TortoiseGitProc.exe"),
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }

            return "TortoiseGitProc.exe";
        }

        private async Task OpenUndoRecentCommandsMenuAsync(Control anchor)
        {
            if (DataContext is not ViewModels.Repository repo || !repo.CanCreatePopup())
                return;

            var current = repo.CurrentBranch;
            if (current == null || !current.IsLocal)
            {
                App.SendNotification("Undo Recent Commands", "Current local branch is not available.");
                return;
            }

            var reflog = await new Commands.QueryHeadReflog(repo.FullPath, 4).GetResultAsync();
            if (reflog.Count < 2)
            {
                App.SendNotification("Undo Recent Commands", "Not enough recent HEAD movements were found to undo.");
                return;
            }

            var menu = new ContextMenu();
            menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
            menu.MinWidth = 720;

            var maxCount = Math.Min(3, reflog.Count - 1);
            for (var count = 1; count <= maxCount; count++)
            {
                var targetEntry = reflog[count];
                var recentSummaries = new List<string>();
                for (var i = 0; i < count && i < reflog.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(reflog[i].Summary))
                        recentSummaries.Add(ShortenUndoSummary(reflog[i].Summary));
                }

                var item = new MenuItem();
                item.Icon = App.CreateMenuIcon("Icons.Undo");
                item.MinHeight = 52;
                item.Header = CreateUndoRecentMenuHeader(
                    $"Undo recent {count} cmd{(count == 1 ? string.Empty : "s")}",
                    recentSummaries.Count > 0
                        ? string.Join(" | ", recentSummaries)
                        : $"Reset to {targetEntry.SHA.Substring(0, Math.Min(10, targetEntry.SHA.Length))}");
                item.Click += async (_, ev) =>
                {
                    var target = await new Commands.QuerySingleCommit(repo.FullPath, targetEntry.SHA).GetResultAsync();
                    if (target == null)
                    {
                        App.SendNotification("Undo Recent Commands", $"Target commit '{targetEntry.SHA}' was not found.");
                        ev.Handled = true;
                        return;
                    }

                    repo.ShowPopup(new ViewModels.Reset(repo, current, target));
                    ev.Handled = true;
                };
                menu.Items.Add(item);
            }

            menu.Open(anchor);
        }

        private async void Pull(object sender, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(sender, PullButton, async () =>
                {
                    if (OperatingSystem.IsWindows() &&
                        e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
                        TryLaunchTortoiseGit(repo.FullPath, "pull"))
                        return;

                    await repo.PullAsync(e.KeyModifiers is KeyModifiers.Control);
                });
            }
        }

        private async void PullDirectlyByHotKey(object sender, RoutedEventArgs e)
        {
            if (App.GetLauncher() is { CommandPalette: { } } launcher)
                return;

            if (DataContext is ViewModels.Repository repo)
            {
                e.Handled = true;
                await RunToolbarButtonOperationAsync(
                    sender,
                    PullButton,
                    repo.PullTopRepositoryAsync);
            }
        }

        private async void Push(object sender, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await repo.PushAsync(e.KeyModifiers is KeyModifiers.Control);
                e.Handled = true;
            }
        }

        private async void PushDirectlyByHotKey(object sender, RoutedEventArgs e)
        {
            if (App.GetLauncher() is { CommandPalette: { } } launcher)
                return;

            if (DataContext is ViewModels.Repository repo)
            {
                await repo.PushAsync(true);
                e.Handled = true;
            }
        }

        private async void StashAll(object _, TappedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await repo.StashAllAsync(e.KeyModifiers is KeyModifiers.Control);
                e.Handled = true;
            }
        }

        private async void StashAllByHotKey(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await repo.StashAllAsync(false);
                e.Handled = true;
            }
        }

        private void OpenGitFlowMenu(object sender, RoutedEventArgs ev)
        {
            if (DataContext is ViewModels.Repository repo && sender is Control control)
            {
                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;

                if (repo.IsGitFlowEnabled())
                {
                    var startFeature = new MenuItem();
                    startFeature.Header = App.Text("GitFlow.StartFeature");
                    startFeature.Click += (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.GitFlowStart(repo, Models.GitFlowBranchType.Feature));
                        e.Handled = true;
                    };

                    var startRelease = new MenuItem();
                    startRelease.Header = App.Text("GitFlow.StartRelease");
                    startRelease.Click += (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.GitFlowStart(repo, Models.GitFlowBranchType.Release));
                        e.Handled = true;
                    };

                    var startHotfix = new MenuItem();
                    startHotfix.Header = App.Text("GitFlow.StartHotfix");
                    startHotfix.Click += (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.GitFlowStart(repo, Models.GitFlowBranchType.Hotfix));
                        e.Handled = true;
                    };

                    menu.Items.Add(startFeature);
                    menu.Items.Add(startRelease);
                    menu.Items.Add(startHotfix);

                    var type = repo.CurrentBranch != null ? repo.GetGitFlowType(repo.CurrentBranch) : Models.GitFlowBranchType.None;
                    if (type != Models.GitFlowBranchType.None)
                    {
                        var finish = new MenuItem();
                        finish.Header = App.Text("GitFlow.Finish", repo.CurrentBranch.Name);
                        finish.Icon = this.CreateMenuIcon("Icons.GitFlow.Finish");
                        finish.Click += (_, e) =>
                        {
                            if (repo.CanCreatePopup())
                                repo.ShowPopup(new ViewModels.GitFlowFinish(repo, repo.CurrentBranch, type));
                            e.Handled = true;
                        };
                        menu.Items.Add(new MenuItem() { Header = "-" });
                        menu.Items.Add(finish);
                    }
                }
                else
                {
                    var init = new MenuItem();
                    init.Header = App.Text("GitFlow.Init");
                    init.Icon = this.CreateMenuIcon("Icons.Init");
                    init.Click += (_, e) =>
                    {
                        if (repo.CurrentBranch == null)
                            repo.SendNotification("Git flow init failed: No branch found!!!", true);
                        else if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.InitGitFlow(repo));

                        e.Handled = true;
                    };
                    menu.Items.Add(init);
                }

                menu.Open(control);
            }

            ev.Handled = true;
        }

        private void OpenGitLFSMenu(object sender, RoutedEventArgs ev)
        {
            if (DataContext is ViewModels.Repository repo && sender is Control control)
            {
                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;

                if (repo.IsLFSEnabled())
                {
                    var addPattern = new MenuItem();
                    addPattern.Header = App.Text("GitLFS.AddTrackPattern");
                    addPattern.Icon = this.CreateMenuIcon("Icons.File.Add");
                    addPattern.Click += (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.LFSTrackCustomPattern(repo));

                        e.Handled = true;
                    };
                    menu.Items.Add(addPattern);
                    menu.Items.Add(new MenuItem() { Header = "-" });

                    var fetch = new MenuItem();
                    fetch.Header = App.Text("GitLFS.Fetch");
                    fetch.Icon = this.CreateMenuIcon("Icons.Fetch");
                    fetch.IsEnabled = repo.Remotes.Count > 0;
                    fetch.Click += async (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                        {
                            if (repo.Remotes.Count == 1)
                                await repo.ShowAndStartPopupAsync(new ViewModels.LFSFetch(repo));
                            else
                                repo.ShowPopup(new ViewModels.LFSFetch(repo));
                        }

                        e.Handled = true;
                    };
                    menu.Items.Add(fetch);

                    var pull = new MenuItem();
                    pull.Header = App.Text("GitLFS.Pull");
                    pull.Icon = this.CreateMenuIcon("Icons.Pull");
                    pull.IsEnabled = repo.Remotes.Count > 0;
                    pull.Click += async (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                        {
                            if (repo.Remotes.Count == 1)
                                await repo.ShowAndStartPopupAsync(new ViewModels.LFSPull(repo));
                            else
                                repo.ShowPopup(new ViewModels.LFSPull(repo));
                        }

                        e.Handled = true;
                    };
                    menu.Items.Add(pull);

                    var push = new MenuItem();
                    push.Header = App.Text("GitLFS.Push");
                    push.Icon = this.CreateMenuIcon("Icons.Push");
                    push.IsEnabled = repo.Remotes.Count > 0;
                    push.Click += async (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                        {
                            if (repo.Remotes.Count == 1)
                                await repo.ShowAndStartPopupAsync(new ViewModels.LFSPush(repo));
                            else
                                repo.ShowPopup(new ViewModels.LFSPush(repo));
                        }

                        e.Handled = true;
                    };
                    menu.Items.Add(push);

                    var prune = new MenuItem();
                    prune.Header = App.Text("GitLFS.Prune");
                    prune.Icon = this.CreateMenuIcon("Icons.Clean");
                    prune.Click += async (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            await repo.ShowAndStartPopupAsync(new ViewModels.LFSPrune(repo));

                        e.Handled = true;
                    };
                    menu.Items.Add(new MenuItem() { Header = "-" });
                    menu.Items.Add(prune);

                    var locks = new MenuItem();
                    locks.Header = App.Text("GitLFS.Locks");
                    locks.Icon = this.CreateMenuIcon("Icons.Lock");
                    locks.IsEnabled = repo.Remotes.Count > 0;
                    if (repo.Remotes.Count == 1)
                    {
                        locks.Click += async (_, e) =>
                        {
                            await this.ShowDialogAsync(new ViewModels.LFSLocks(repo, repo.Remotes[0].Name));
                            e.Handled = true;
                        };
                    }
                    else
                    {
                        foreach (var remote in repo.Remotes)
                        {
                            var remoteName = remote.Name;
                            var lockRemote = new MenuItem();
                            lockRemote.Header = remoteName;
                            lockRemote.Click += async (_, e) =>
                            {
                                await this.ShowDialogAsync(new ViewModels.LFSLocks(repo, remoteName));
                                e.Handled = true;
                            };
                            locks.Items.Add(lockRemote);
                        }
                    }

                    menu.Items.Add(new MenuItem() { Header = "-" });
                    menu.Items.Add(locks);
                }
                else
                {
                    var install = new MenuItem();
                    install.Header = App.Text("GitLFS.Install");
                    install.Icon = this.CreateMenuIcon("Icons.Init");
                    install.Click += async (_, e) =>
                    {
                        await repo.InstallLFSAsync();
                        e.Handled = true;
                    };
                    menu.Items.Add(install);
                }

                menu.Open(control);
            }

            ev.Handled = true;
        }

        private async void StartBisect(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository { IsBisectCommandRunning: false, InProgressContext: null } repo &&
                repo.CanCreatePopup())
            {
                if (repo.LocalChangesCount > 0)
                    repo.SendNotification("You have un-committed local changes. Please discard or stash them first.", true);
                else if (repo.IsBisectCommandRunning || repo.BisectState != Models.BisectState.None)
                    repo.SendNotification("Bisect is running! Please abort it before starting a new one.", true);
                else
                    await repo.ExecBisectCommandAsync("start");
            }

            e.Handled = true;
        }

        private async void Cleanup(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await repo.CleanupAsync();
                e.Handled = true;
            }
        }

        private void OpenCustomActionMenu(object sender, RoutedEventArgs ev)
        {
            if (DataContext is ViewModels.Repository repo && sender is Control control)
            {
                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;

                var actions = repo.GetCustomActions(Models.CustomActionScope.Repository);
                if (actions.Count > 0)
                {
                    foreach (var action in actions)
                    {
                        var (dup, label) = action;
                        var item = new MenuItem();
                        item.Icon = this.CreateMenuIcon("Icons.Action");
                        item.Header = CreateCustomActionMenuHeader(label, async (_, e) =>
                        {
                            await DeleteCustomActionAsync(repo, dup, label.IsGlobal);
                            menu.Close();
                            e.Handled = true;
                        });
                        item.Click += async (_, e) =>
                        {
                            if (e.Source is Button)
                            {
                                e.Handled = true;
                                return;
                            }

                            await repo.ExecCustomActionAsync(dup, null);
                            e.Handled = true;
                        };

                        menu.Items.Add(item);
                    }

                    menu.Items.Add(new Separator());
                }

                var add = new MenuItem();
                add.Icon = this.CreateMenuIcon("Icons.Plus");
                add.Header = "Add actions";
                add.Click += async (_, e) =>
                {
                    await OpenCustomActionsConfigureAsync(repo, true);
                    e.Handled = true;
                };

                menu.Items.Add(add);

                menu.Open(control);
            }

            ev.Handled = true;
        }

        private void OpenCustomActionMenuByHotKey(object sender, RoutedEventArgs e)
        {
            OpenCustomActionMenu(OpenCustomActionMenuButton, e);
        }

        internal static IReadOnlyList<MenuItem> CreateLogsMenuItems(ViewModels.Repository repo)
        {
            var logs = new MenuItem();
            logs.Header = App.Text("Repository.ViewLogs");
            logs.Icon = App.CreateMenuIcon("Icons.Logs");
            logs.InputGesture = new KeyGesture(Key.L, OperatingSystem.IsMacOS() ? KeyModifiers.Meta | KeyModifiers.Alt : KeyModifiers.Control | KeyModifiers.Alt);
            logs.Click += async (_, ev) =>
            {
                await App.ShowDialog(new ViewModels.ViewLogs(repo));
                ev.Handled = true;
            };

            var profiler = new MenuItem();
            profiler.Header = "Memory Profile";
            profiler.Icon = App.CreateMenuIcon("Icons.Statistics");
            profiler.Click += (_, ev) =>
            {
                App.ShowWindow(new ViewModels.MemoryProfiler());
                ev.Handled = true;
            };

            var cpuProfiler = new MenuItem();
            cpuProfiler.Header = "CPU Profile";
            cpuProfiler.Icon = App.CreateMenuIcon("Icons.Statistics");
            cpuProfiler.Click += (_, ev) =>
            {
                App.ShowWindow(new ViewModels.CpuProfiler());
                ev.Handled = true;
            };

            var performanceDiagnostics = new MenuItem();
            performanceDiagnostics.Header = "Repository Performance Diagnostics";
            performanceDiagnostics.Icon = App.CreateMenuIcon("Icons.Statistics");
            performanceDiagnostics.Click += (_, ev) =>
            {
                App.ShowWindow(new ViewModels.RepositoryPerformanceDiagnostics(repo));
                ev.Handled = true;
            };

            return [logs, profiler, cpuProfiler, performanceDiagnostics];
        }

        private static object CreateUndoRecentMenuHeader(string title, string detail)
        {
            var stack = new StackPanel() { Orientation = Orientation.Vertical, Spacing = 1 };
            stack.Children.Add(new TextBlock()
            {
                Text = title,
                FontWeight = FontWeight.SemiBold,
            });
            stack.Children.Add(new TextBlock()
            {
                Text = detail,
                FontSize = 11,
                Foreground = new SolidColorBrush(Colors.Gray),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 620,
            });
            return stack;
        }

        private static string ShortenUndoSummary(string summary)
        {
            if (string.IsNullOrWhiteSpace(summary))
                return string.Empty;

            var trimmed = summary.Trim();
            return trimmed.Length <= 72 ? trimmed : $"{trimmed.Substring(0, 69)}...";
        }

        private async void OpenGitLogs(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await this.ShowDialogAsync(new ViewModels.ViewLogs(repo));
                e.Handled = true;
            }
        }

        private void OpenMemoryProfilerByHotKey(object sender, RoutedEventArgs e)
        {
            App.ShowWindow(new ViewModels.MemoryProfiler());
            e.Handled = true;
        }

        private void OpenCpuProfilerByHotKey(object sender, RoutedEventArgs e)
        {
            App.ShowWindow(new ViewModels.CpuProfiler());
            e.Handled = true;
        }

        private void CreateNewBranchByHotKey(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                repo.CreateNewBranch();
                e.Handled = true;
            }
        }

        private void NavigateToHead(object sender, RoutedEventArgs e)
        {
            TryNavigateToCurrentHead();
            e.Handled = true;
        }

        private void NavigateToSuperProjectPointer(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                repo.NavigateToSuperProjectPointerCommit();

            e.Handled = true;
        }

        private void OnCurrentBranchNamePointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                TryNavigateToCurrentHead();
                e.Handled = true;
            }
        }

        private void TryNavigateToCurrentHead()
        {
            if (DataContext is not ViewModels.Repository { CurrentBranch: not null } repo)
                return;

            var repoView = TopLevel.GetTopLevel(this)?.FindDescendantOfType<Repository>();
            repoView?.LocalBranchTree?.Select(repo.CurrentBranch);
            repo.NavigateToCommit(repo.CurrentBranch.Head);
        }

        private static void OpenToolbarRecursiveOperationWindow(ViewModels.ToolbarRecursiveOperation operation)
        {
            operation.ShowEmbeddedHeader = false;
            App.ShowWindow(new ToolbarRecursiveOperationWindow
            {
                DataContext = operation,
            });
        }

    }
}

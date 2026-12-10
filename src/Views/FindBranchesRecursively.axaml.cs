using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace SourceGit.Views
{
    public partial class FindBranchesRecursively : ChromelessWindow
    {
        public FindBranchesRecursively()
        {
            CloseOnESC = true;
            InitializeComponent();
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            QueryBox.Focus();
        }

        protected override void OnClosed(EventArgs e)
        {
            _menu?.Close();
            if (DataContext is ViewModels.FindBranchesRecursively vm)
                vm.Dispose();
            base.OnClosed(e);
        }

        private void OpenResult(object sender)
        {
            if (sender is Control { DataContext: ViewModels.RecursiveBranchSearchResult result } &&
                DataContext is ViewModels.FindBranchesRecursively vm)
                vm.OpenResult(result);
        }

        private void OnOpenResult(object sender, RoutedEventArgs e) { OpenResult(sender); e.Handled = true; }
        private void OnResultDoubleTapped(object sender, TappedEventArgs e) { OpenResult(sender); e.Handled = true; }

        private void OnResultsKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None &&
                ResultsList.SelectedItem is ViewModels.RecursiveBranchSearchResult result && DataContext is ViewModels.FindBranchesRecursively vm)
            {
                vm.OpenResult(result);
                e.Handled = true;
            }
        }

        private void OnResultContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (sender is not Control { DataContext: ViewModels.RecursiveBranchSearchResult result } control)
                return;
            _menu?.Close();
            _menu = new ContextMenu();
            var open = new MenuItem { Header = App.Text("Submodule.Open"), Icon = App.CreateMenuIcon("Icons.Folder.Open"), IsEnabled = result.CanOpen };
            open.Click += (_, _) => OpenResult(control);
            _menu.Items.Add(open);
            var copy = new MenuItem { Header = App.Text("FindBranchesRecursively.CopyMatches"), Icon = App.CreateMenuIcon("Icons.Copy"), IsEnabled = result.HasMatch };
            copy.Click += async (_, _) => await this.CopyTextAsync(result.MatchingBranches);
            _menu.Items.Add(copy);
            var path = new MenuItem { Header = App.Text("FindBranchesRecursively.CopyPath"), Icon = App.CreateMenuIcon("Icons.Copy") };
            path.Click += async (_, _) => await this.CopyTextAsync(result.RepositoryPath);
            _menu.Items.Add(path);
            _menu.Open(control);
            e.Handled = true;
        }

        private async void OnSearch(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.FindBranchesRecursively vm)
                await vm.SearchAsync();
        }
        private async void OnQueryKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && DataContext is ViewModels.FindBranchesRecursively vm)
            {
                e.Handled = true;
                await vm.SearchAsync();
            }
        }
        private void OnCancel(object sender, RoutedEventArgs e) { if (DataContext is ViewModels.FindBranchesRecursively vm) vm.Cancel(); }
        private void OnClose(object sender, RoutedEventArgs e) => Close();
        private ContextMenu _menu;
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestShallowFetchAndWorktreeIgnore()
    {
        var source = NewRepository("Full history");
        Git(source, "commit", "--allow-empty", "-m", "First");
        Git(source, "commit", "--allow-empty", "-m", "Second");
        var path = Path.Combine(_root, "Shallow clone");
        Git(_root, "clone", "--no-local", "--depth=1", source, path);
        var repo = Open(path);
        try
        {
            WaitUntil(() => repo.IsShallow, "Shallow clone was not detected");
            var fetch = new Fetch(repo) { Unshallow = true };
            Check(fetch.IsShallow && Wait(fetch.Sure()) && Git(path, "rev-list", "--count", "HEAD") == "2",
                "Fetch from a shallow clone retrieves full history");
            WaitUntil(() => !repo.IsShallow, "Fetch did not clear the shallow flag");
            var prune = new SourceGit.Commands.Fetch(path, repo.Remotes.Single(), true, false, true);
            Check(prune.Args.Contains("--prune") && !prune.Args.Contains("--unshallow"),
                "Pruning remains independent of unshallow");

            using var watcherLock = repo.LockWatcher();
            var first = (Task)Invoke(repo, "RefreshWorkingCopyChangesAsync", false);
            File.WriteAllText(Path.Combine(path, "new.txt"), "new");
            var next = (Task)Invoke(repo, "RefreshWorkingCopyChangesAsync", true);
            Wait(first);
            Check(ReferenceEquals(first, next) && repo.LocalChangesCount == 1,
                "Overlapping refreshes wait for the final working copy state");
        }
        finally { repo.Close(); }

        var linked = Path.Combine(_root, "Linked worktree");
        Git(source, "worktree", "add", "-b", "linked", linked);
        var worktree = new Repository(false, linked, Git(linked, "rev-parse", "--absolute-git-dir"));
        worktree.Open();
        try
        {
            var ignore = new AddToIgnore(worktree, "private.txt");
            ignore.StorageFile = ignore.StorageFiles.Single(f => f.Kind == SourceGit.Models.GitIgnoreFileKind.Private);
            Check(Wait(ignore.Sure()) && Git(linked, "check-ignore", "private.txt") == "private.txt" &&
                Git(source, "check-ignore", "private.txt") == "private.txt",
                "Private ignore rules from linked worktrees use the common Git directory");
        }
        finally { worktree.Close(); }
    }

    private static void TestDecemberUpstreamUiFixes()
    {
        var prefs = Preferences.Instance;
        var oldLocale = prefs.Locale;
        var path = NewRepository("December locale switching");
        Git(path, "commit", "--allow-empty", "-m", "Initial");
        var repo = Open(path);
        var search = new SourceGit.Views.CommitSearchView { DataContext = new SearchCommitContext(repo) };
        var window = new Window { Content = search, Width = 800, Height = 400 };
        try
        {
            prefs.Locale = "en_US";
            SourceGit.App.SetLocale("en_US");
            window.Show();
            PumpFor(80);
            var methods = search.GetVisualDescendants().OfType<ComboBox>().Single();
            methods.SelectedIndex = 2;
            var english = prefs.CommitSearchMethodLabels[2].Text;
            var englishScope = prefs.CustomActionScopeLabels[2].Text;
            var notifications = 0;
            foreach (var label in prefs.CommitSearchMethodLabels.Concat(prefs.CustomActionScopeLabels))
                label.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LocalizedText.Text)) notifications++; };
            prefs.Locale = "zh_CN";
            PumpFor(80);
            Check(notifications == 11 && prefs.CommitSearchMethodLabels[2].Text != english && prefs.CustomActionScopeLabels[2].Text != englishScope,
                "Switching locale refreshes all five commit-search methods and all six custom-action scopes");
            Check(methods.SelectedIndex == 2 && methods.SelectedItem == prefs.CommitSearchMethodLabels[2] &&
                methods.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == prefs.CommitSearchMethodLabels[2].Text),
                "The rendered search-method combo updates its selected label without changing the search mode");
            prefs.Locale = "en_US";
            PumpFor(80);
            Check(prefs.CommitSearchMethodLabels[2].Text == english && prefs.CustomActionScopeLabels[2].Text == englishScope && methods.SelectedIndex == 2,
                "Switching back restores English labels without resetting the selected mode");
            var action = new SourceGit.Models.CustomAction { Name = "Scope probe", Executable = "cmd.exe", Scope = SourceGit.Models.CustomActionScope.Branch };
            repo.Settings.CustomActions.Add(action);
            var settings = new SourceGit.Views.RepositoryConfigure { DataContext = new RepositoryConfigure(repo) { SelectedCustomAction = action } };
            try
            {
                settings.Show();
                settings.OpenCustomActionTab();
                PumpFor(80);
                var scopes = settings.GetVisualDescendants().OfType<ComboBox>()
                    .Single(combo => ReferenceEquals(combo.ItemsSource, prefs.CustomActionScopeLabels));
                prefs.Locale = "zh_CN";
                PumpFor(80);
                Check(scopes.SelectedIndex == 2 && scopes.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == prefs.CustomActionScopeLabels[2].Text),
                    "Repository custom-action scope updates live in the selected combo while retaining Branch scope");
            }
            finally { settings.Close(); }

            var askpass = new SourceGit.Views.Askpass();
            try
            {
                askpass.Show();
                PumpFor(50);
                var password = askpass.FindControl<TextBox>("TxtPassphrase");
                var reveal = askpass.FindControl<ToggleButton>("ToggleShowPassword");
                password.Text = "test secret";
                password.Focus();
                reveal.IsChecked = true;
                PumpFor(20);
                Check(password.RevealPassword, "Askpass reveal toggle unmasks the focused input");
                askpass.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && button.Focusable).Focus();
                PumpFor(20);
                Check(reveal.IsChecked == false && !password.RevealPassword && password.Text == "test secret",
                    "Askpass losing focus resets the toggle and hides the password without changing its value");
            }
            finally { askpass.Close(); }

            var apiKey = new SourceGit.Views.EditApiKey(new SourceGit.AI.ApiKey
                { Service = "Test", Storage = SourceGit.AI.ApiKeyStorage.PlainText, KeyToAccess = "test key" });
            try
            {
                apiKey.Show();
                PumpFor(50);
                var password = apiKey.GetVisualDescendants().OfType<TextBox>().Single(text => text.PasswordChar == '*');
                var reveal = apiKey.FindControl<ToggleButton>("ToggleShowPassword");
                password.Focus();
                reveal.IsChecked = true;
                PumpFor(20);
                Check(password.RevealPassword, "API-key reveal toggle unmasks the focused input");
                apiKey.GetVisualDescendants().OfType<TextBox>().First(text => text.PasswordChar != '*' && text.IsEffectivelyVisible).Focus();
                PumpFor(20);
                Check(reveal.IsChecked == false && !password.RevealPassword && password.Text == "test key",
                    "API-key losing focus resets the toggle and hides the key without changing its value");
            }
            finally { apiKey.Close(); }
        }
        finally
        {
            window.Close();
            repo.Close();
            prefs.Locale = oldLocale;
            SourceGit.App.SetLocale(oldLocale);
        }
    }
}

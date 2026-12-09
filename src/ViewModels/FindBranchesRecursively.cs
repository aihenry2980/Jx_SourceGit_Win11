using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class RecursiveBranchSearchResult
    {
        public string RepositoryPath { get; init; }
        public string RelativePath { get; init; }
        public Models.Branch Branch { get; init; }
        public string Name => Branch.FriendlyName;
        public string RepositoryLabel => RelativePath == "." ? Path.GetFileName(RepositoryPath) : RelativePath;
        public string Kind => App.Text(Branch.IsLocal ? "FindContainingBranches.Local" : "FindContainingBranches.Remote");
    }

    public class FindBranchesRecursively : ObservableObject, IDisposable
    {
        public string RepositoryPath => _repo.FullPath;
        public IReadOnlyList<RecursiveBranchSearchResult> VisibleResults
        {
            get => _visibleResults;
            private set
            {
                SetProperty(ref _visibleResults, value);
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(ResultCount));
            }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value ?? string.Empty))
                    FilterResults();
            }
        }

        public string Status { get => _status; private set => SetProperty(ref _status, value); }
        public string CurrentRepository { get => _currentRepository; private set => SetProperty(ref _currentRepository, value); }
        public string Errors { get => _errors; private set => SetProperty(ref _errors, value); }
        public bool IsSearching
        {
            get => _isSearching;
            private set
            {
                SetProperty(ref _isSearching, value);
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
        public bool IsEmpty => !IsSearching && VisibleResults.Count == 0;
        public string ResultCount => App.Text("FindContainingBranches.Branches", VisibleResults.Count);

        public FindBranchesRecursively(Repository repo, string query = "")
        {
            _repo = repo;
            _searchText = query ?? string.Empty;
        }

        public async Task SearchAsync()
        {
            if (_disposed || IsSearching)
                return;

            IsSearching = true;
            _results.Clear();
            FilterResults();
            Errors = string.Empty;
            Status = App.Text("FindBranchesRecursively.Searching");
            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            var token = cancellation.Token;
            var scanned = 0;
            var failed = 0;
            var skipped = 0;
            try
            {
                await Task.Run(async () =>
                {
                    async Task ScanRepositoryAsync(string path, string relativePath)
                    {
                        token.ThrowIfCancellationRequested();
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            if (!_disposed)
                                CurrentRepository = path;
                        });
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
                        try
                        {
                            var branches = await new Commands.QueryBranches(path) { CancellationToken = linked.Token }
                                .GetResultAsync(queryTrackingStatus: false, throwOnError: true).ConfigureAwait(false);
                            token.ThrowIfCancellationRequested();
                            scanned++;
                            await Dispatcher.UIThread.InvokeAsync(() =>
                            {
                                if (_disposed || token.IsCancellationRequested)
                                    return;
                                foreach (var branch in branches.Where(branch => !branch.IsDetachedHead))
                                    _results.Add(new() { Branch = branch, RepositoryPath = path, RelativePath = relativePath });
                                FilterResults();
                                Status = App.Text("FindBranchesRecursively.Progress", scanned);
                            });
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            failed++;
                            var reason = timeout.IsCancellationRequested ? App.Text("FindContainingBranches.TimedOut") : ex.Message;
                            await Dispatcher.UIThread.InvokeAsync(() =>
                            {
                                if (!_disposed)
                                    Errors += $"{relativePath}: {reason}\n";
                            });
                        }
                    }

                    await ScanRepositoryAsync(RepositoryPath, ".").ConfigureAwait(false);
                    var modules = await new Commands.QuerySubmodules(RepositoryPath, int.MaxValue, false)
                    {
                        CancellationToken = token,
                    }.GetResultAsync().ConfigureAwait(false);
                    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    var root = Path.GetFullPath(RepositoryPath).Replace('\\', '/').TrimEnd('/');
                    var visited = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal) { root };
                    foreach (var module in modules)
                    {
                        token.ThrowIfCancellationRequested();
                        var path = Path.GetFullPath(Path.Combine(root, module.Path)).Replace('\\', '/').TrimEnd('/');
                        var marker = Path.Combine(path, ".git");
                        // Never let an uninitialized module resolve Git commands in its parent repository.
                        if (!path.StartsWith(root + "/", comparison) || !Directory.Exists(path) ||
                            (!File.Exists(marker) && !Directory.Exists(marker)))
                        {
                            skipped++;
                            continue;
                        }
                        if (visited.Add(path))
                            await ScanRepositoryAsync(path, module.Path).ConfigureAwait(false);
                    }
                }, token);
                if (!_disposed)
                    Status = App.Text("FindBranchesRecursively.Found", _results.Count, scanned, failed, skipped);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (!_disposed)
                    Status = App.Text("FindBranchesRecursively.Canceled", _results.Count);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    Status = App.Text("FindContainingBranches.Failed", ex.Message);
            }
            finally
            {
                _cancellation = null;
                IsSearching = false;
            }
        }

        public void OpenResult(RecursiveBranchSearchResult result)
        {
            if (_disposed || result == null || _repo.UIStates == null)
                return;
            if (result.RelativePath == ".")
                App.GetLauncher()?.OpenRepositoryInTab(RepositoryPath, null);
            else
                _repo.OpenSubmodule(result.RelativePath);
        }

        public void Cancel()
        {
            if (_cancellation != null)
                _ = _cancellation.CancelAsync();
        }

        public void Dispose()
        {
            _disposed = true;
            Cancel();
        }

        private void FilterResults()
        {
            var query = SearchText.Trim();
            VisibleResults = _results.Select(result => (Result: result, Rank: Models.BranchNameMatcher.Rank(result.Name, query)))
                .Where(item => item.Rank >= 0).OrderBy(item => item.Rank)
                .ThenBy(item => item.Result.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Result.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item => item.Result).ToList();
        }

        private readonly Repository _repo;
        private readonly List<RecursiveBranchSearchResult> _results = [];
        private IReadOnlyList<RecursiveBranchSearchResult> _visibleResults = [];
        private string _searchText;
        private string _status = string.Empty;
        private string _currentRepository = string.Empty;
        private string _errors = string.Empty;
        private bool _isSearching;
        private bool _disposed;
        private CancellationTokenSource _cancellation;
    }
}

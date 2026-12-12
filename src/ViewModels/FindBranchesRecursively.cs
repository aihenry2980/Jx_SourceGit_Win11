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
    public enum RepositoryBranchSearchState { Matched, NotFound, Uninitialized, Failed }

    public class RecursiveBranchSearchResult
    {
        public string RepositoryPath { get; init; }
        public string RelativePath { get; init; }
        public string ParentRelativePath { get; init; }
        public string NameInParent { get; init; }
        public int Depth { get; init; }
        public bool IsSubmodule => Depth > 0;
        public Avalonia.Thickness HierarchyIndent => new(4 + Depth * 18, 2, 4, 2);
        public IReadOnlyList<string> Matches { get; init; } = [];
        public RepositoryBranchSearchState State { get; init; }
        public string Error { get; init; } = string.Empty;
        public string RepositoryLabel => RelativePath == "." ? Path.GetFileName(RepositoryPath) : NameInParent ?? RelativePath;
        public string MatchingBranches => string.Join(Environment.NewLine, Matches);
        public string MatchPreview => string.IsNullOrEmpty(Error) ? string.Join(", ", Matches.Take(8)) + (Matches.Count > 8 ? " ..." : string.Empty) : Error;
        public bool HasDetail => HasMatch || !string.IsNullOrEmpty(Error);
        public bool HasMatch => State == RepositoryBranchSearchState.Matched;
        public bool CanOpen => State is RepositoryBranchSearchState.Matched or RepositoryBranchSearchState.NotFound;
        public string StatusText => App.Text("FindBranchesRecursively." + State);
        public uint StatusColor => State switch
        {
            RepositoryBranchSearchState.Matched => 0xFF10893E,
            RepositoryBranchSearchState.Failed => 0xFFC43B1B,
            RepositoryBranchSearchState.Uninitialized => 0xFF916000,
            _ => 0xFF606060,
        };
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
                    OnPropertyChanged(nameof(CanSearch));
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
                OnPropertyChanged(nameof(CanSearch));
            }
        }
        public bool CanSearch => !_disposed && !IsSearching && !string.IsNullOrWhiteSpace(SearchText);
        public bool IsEmpty => _hasSearched && !IsSearching && VisibleResults.Count == 0;
        public string ResultCount => _hasSearched ? App.Text("FindBranchesRecursively.Repositories", VisibleResults.Count, _query) : string.Empty;

        public FindBranchesRecursively(Repository repo, string query = "")
        {
            _repo = repo;
            _searchText = query ?? string.Empty;
        }

        public async Task SearchAsync()
        {
            if (!CanSearch)
                return;

            _query = SearchText.Trim();
            var query = _query;
            _hasSearched = true;
            IsSearching = true;
            _results.Clear();
            VisibleResults = [];
            Errors = string.Empty;
            Status = App.Text("FindBranchesRecursively.Searching");
            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            var token = cancellation.Token;
            var matched = 0;
            var failed = 0;
            var skipped = 0;
            try
            {
                await Task.Run(async () =>
                {
                    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    var root = Path.GetFullPath(RepositoryPath).Replace('\\', '/').TrimEnd('/');
                    var visited = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                    var pending = new Stack<(string Path, string RelativePath, string Parent, string Name, int Depth)>();
                    pending.Push((root, ".", null, null, 0));
                    while (pending.TryPop(out var target))
                    {
                        token.ThrowIfCancellationRequested();
                        if (!visited.Add(target.Path))
                            continue;
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            if (!_disposed && !token.IsCancellationRequested)
                                CurrentRepository = target.Path;
                        });

                        RecursiveBranchSearchResult result;
                        var marker = Path.Combine(target.Path, ".git");
                        if (target.RelativePath != "." && (!target.Path.StartsWith(root + "/", comparison) ||
                            !Directory.Exists(target.Path) || (!File.Exists(marker) && !Directory.Exists(marker))))
                        {
                            skipped++;
                            result = new()
                            {
                                RepositoryPath = target.Path, RelativePath = target.RelativePath,
                                ParentRelativePath = target.Parent, NameInParent = target.Name, Depth = target.Depth,
                                State = RepositoryBranchSearchState.Uninitialized,
                            };
                        }
                        else
                        {
                            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
                            try
                            {
                                var matches = await new Commands.QueryMatchingBranches(target.Path, query) { CancellationToken = linked.Token }
                                    .GetResultAsync().ConfigureAwait(false);
                                token.ThrowIfCancellationRequested();
                                var modules = File.Exists(Path.Combine(target.Path, ".gitmodules"))
                                    ? await new Commands.QuerySubmodules(target.Path, 1, false) { CancellationToken = linked.Token }.GetResultAsync().ConfigureAwait(false)
                                    : [];
                                linked.Token.ThrowIfCancellationRequested();
                                // Preserve superproject-to-submodule order without touching sidebar collections or filters.
                                for (var i = modules.Count - 1; i >= 0; i--)
                                {
                                    var path = Path.GetFullPath(Path.Combine(target.Path, modules[i].Path)).Replace('\\', '/').TrimEnd('/');
                                    var relative = target.RelativePath == "." ? modules[i].Path : target.RelativePath + "/" + modules[i].Path;
                                    pending.Push((path, relative, target.RelativePath, modules[i].Path, target.Depth + 1));
                                }
                                if (matches.Count > 0)
                                    matched++;
                                result = new()
                                {
                                    RepositoryPath = target.Path, RelativePath = target.RelativePath, Matches = matches,
                                    ParentRelativePath = target.Parent, NameInParent = target.Name, Depth = target.Depth,
                                    State = matches.Count > 0 ? RepositoryBranchSearchState.Matched : RepositoryBranchSearchState.NotFound,
                                };
                            }
                            catch (Exception ex) when (!token.IsCancellationRequested)
                            {
                                failed++;
                                result = new()
                                {
                                    RepositoryPath = target.Path, RelativePath = target.RelativePath, State = RepositoryBranchSearchState.Failed,
                                    ParentRelativePath = target.Parent, NameInParent = target.Name, Depth = target.Depth,
                                    Error = timeout.IsCancellationRequested ? App.Text("FindContainingBranches.TimedOut") : ex.Message,
                                };
                            }
                        }
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            if (_disposed || token.IsCancellationRequested)
                                return;
                            _results.Add(result);
                            VisibleResults = _results.ToArray();
                            if (!string.IsNullOrEmpty(result.Error))
                                Errors += result.RelativePath + ": " + result.Error + Environment.NewLine;
                            Status = App.Text("FindBranchesRecursively.Progress", _results.Count);
                        });
                    }
                }, token);
                if (!_disposed)
                    Status = App.Text("FindBranchesRecursively.Found", VisibleResults.Count, matched, failed, skipped);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (!_disposed)
                    Status = App.Text("FindBranchesRecursively.Canceled", VisibleResults.Count);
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
            if (_disposed || result?.CanOpen != true || _repo.UIStates == null)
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
            OnPropertyChanged(nameof(CanSearch));
        }

        private readonly Repository _repo;
        private readonly List<RecursiveBranchSearchResult> _results = [];
        private IReadOnlyList<RecursiveBranchSearchResult> _visibleResults = [];
        private string _searchText;
        private string _query = string.Empty;
        private string _status = string.Empty;
        private string _currentRepository = string.Empty;
        private string _errors = string.Empty;
        private bool _isSearching;
        private bool _hasSearched;
        private bool _disposed;
        private CancellationTokenSource _cancellation;
    }
}

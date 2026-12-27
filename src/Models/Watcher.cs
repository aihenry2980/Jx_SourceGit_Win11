using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Threading;

namespace SourceGit.Models
{
    public class Watcher : IDisposable
    {
        public class LockContext : IDisposable
        {
            public LockContext(Watcher target)
            {
                _target = target;
                Interlocked.Increment(ref _target._lockCount);
            }

            public void Dispose()
            {
                var target = Interlocked.Exchange(ref _target, null);
                if (target != null)
                    Interlocked.Decrement(ref target._lockCount);
            }

            private Watcher _target;
        }

        public Watcher(IRepository repo, string fullpath, string gitDir)
        {
            _repo = repo;
            _root = new DirectoryInfo(fullpath).FullName;
            _watchers = new List<FileSystemWatcher>();
            _submoduleRoots = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

            var testGitDir = new DirectoryInfo(Path.Combine(fullpath, ".git")).FullName;
            var desiredDir = new DirectoryInfo(gitDir).FullName;
            if (testGitDir.Equals(desiredDir, StringComparison.Ordinal))
            {
                var combined = new FileSystemWatcher();
                combined.Path = fullpath;
                combined.Filter = "*";
                combined.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.DirectoryName | NotifyFilters.FileName;
                combined.IncludeSubdirectories = true;
                if (OperatingSystem.IsWindows())
                    combined.InternalBufferSize = 64 * 1024;
                combined.Created += OnRepositoryChanged;
                combined.Renamed += OnRepositoryChanged;
                combined.Changed += OnRepositoryChanged;
                combined.Deleted += OnRepositoryChanged;
                combined.Error += OnWatcherError;
                combined.EnableRaisingEvents = false;

                _watchers.Add(combined);
            }
            else
            {
                var wc = new FileSystemWatcher();
                wc.Path = fullpath;
                wc.Filter = "*";
                wc.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.DirectoryName | NotifyFilters.FileName;
                wc.IncludeSubdirectories = true;
                if (OperatingSystem.IsWindows())
                    wc.InternalBufferSize = 64 * 1024;
                wc.Created += OnWorkingCopyChanged;
                wc.Renamed += OnWorkingCopyChanged;
                wc.Changed += OnWorkingCopyChanged;
                wc.Deleted += OnWorkingCopyChanged;
                wc.Error += OnWatcherError;
                wc.EnableRaisingEvents = false;

                var git = new FileSystemWatcher();
                git.Path = gitDir;
                git.Filter = "*";
                git.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.DirectoryName | NotifyFilters.FileName;
                git.IncludeSubdirectories = true;
                if (OperatingSystem.IsWindows())
                    git.InternalBufferSize = 64 * 1024;
                git.Created += OnGitDirChanged;
                git.Renamed += OnGitDirChanged;
                git.Changed += OnGitDirChanged;
                git.Deleted += OnGitDirChanged;
                git.Error += OnWatcherError;
                git.EnableRaisingEvents = false;

                _watchers.Add(wc);
                _watchers.Add(git);
            }

            _timer = new Timer(Tick, null, 100, 100);

            // Starts filesystem watchers in another thread to avoid UI blocking
            var watchers = _watchers.ToArray();
            Task.Run(async () =>
            {
                foreach (var watcher in watchers)
                {
                    if (Volatile.Read(ref _disposed) != 0)
                        return;

                    try
                    {
                        watcher.EnableRaisingEvents = true;
                    }
                    catch
                    {
                        // May fail if disposed or the path is temporarily unavailable. Retry once.
                        try
                        {
                            await Task.Delay(500).ConfigureAwait(false);
                            if (Volatile.Read(ref _disposed) != 0)
                                return;
                            watcher.EnableRaisingEvents = true;
                        }
                        catch
                        {
                            // Give up. Manual refresh (F5) still works.
                        }
                    }
                }
            });
        }

        public IDisposable Lock()
        {
            return new LockContext(this);
        }

        public void MarkBranchUpdated(bool includeWorkingCopy = true)
        {
            Interlocked.Exchange(ref _updateBranch, 0);
            if (includeWorkingCopy)
                Interlocked.Exchange(ref _updateWC, 0);
        }

        public void MarkTagUpdated()
        {
            Interlocked.Exchange(ref _updateTags, 0);
        }

        public void MarkWorkingCopyUpdated()
        {
            Interlocked.Exchange(ref _updateWC, 0);
        }

        public void MarkStashUpdated()
        {
            Interlocked.Exchange(ref _updateStashes, 0);
        }

        public void MarkSubmodulesUpdated()
        {
            Interlocked.Exchange(ref _updateSubmodules, 0);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            Interlocked.Exchange(ref _timer, null)?.Dispose();
            foreach (var watcher in _watchers)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }

            _watchers.Clear();
        }

        private void Tick(object sender)
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                Interlocked.Read(ref _lockCount) > 0 ||
                Interlocked.CompareExchange(ref _tickQueued, 1, 0) != 0)
                return;

            // Serialize refresh scheduling with repository close and coalesce timer ticks while UI is busy.
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    if (Volatile.Read(ref _disposed) == 0 && Interlocked.Read(ref _lockCount) == 0)
                        ProcessChanges();
                }
                finally
                {
                    Volatile.Write(ref _tickQueued, 0);
                }
            }, DispatcherPriority.Background);
        }

        private void ProcessChanges()
        {
            var now = DateTime.Now.ToFileTime();
            var refreshCommits = false;
            var refreshSubmodules = false;
            var refreshWC = false;

            var oldUpdateBranch = Interlocked.Exchange(ref _updateBranch, -1);
            if (oldUpdateBranch > 0)
            {
                if (now > oldUpdateBranch)
                {
                    refreshCommits = true;
                    refreshSubmodules = _repo.MayHaveSubmodules();
                    refreshWC = true;

                    _repo.RefreshBranches();
                    _repo.RefreshWorktrees();
                }
                else
                {
                    Interlocked.CompareExchange(ref _updateBranch, oldUpdateBranch, -1);
                }
            }

            if (refreshWC)
            {
                Interlocked.Exchange(ref _updateWC, -1);
                _repo.RefreshWorkingCopyChanges();
            }
            else
            {
                var oldUpdateWC = Interlocked.Exchange(ref _updateWC, -1);
                if (oldUpdateWC > 0)
                {
                    if (now > oldUpdateWC)
                        _repo.RefreshWorkingCopyChanges();
                    else
                        Interlocked.CompareExchange(ref _updateWC, oldUpdateWC, -1);
                }
            }

            if (refreshSubmodules)
            {
                Interlocked.Exchange(ref _updateSubmodules, -1);
                _repo.RefreshSubmodules();
            }
            else
            {
                var oldUpdateSubmodule = Interlocked.Exchange(ref _updateSubmodules, -1);
                if (oldUpdateSubmodule > 0)
                {
                    if (now > oldUpdateSubmodule)
                        _repo.RefreshSubmodules();
                    else
                        Interlocked.CompareExchange(ref _updateSubmodules, oldUpdateSubmodule, -1);
                }
            }

            var oldUpdateStashes = Interlocked.Exchange(ref _updateStashes, -1);
            if (oldUpdateStashes > 0)
            {
                if (now > oldUpdateStashes)
                    _repo.RefreshStashes();
                else
                    Interlocked.CompareExchange(ref _updateStashes, oldUpdateStashes, -1);
            }

            var oldUpdateTags = Interlocked.Exchange(ref _updateTags, -1);
            if (oldUpdateTags > 0)
            {
                if (now > oldUpdateTags)
                {
                    refreshCommits = true;
                    _repo.RefreshTags();
                }
                else
                {
                    Interlocked.CompareExchange(ref _updateTags, oldUpdateTags, -1);
                }
            }

            if (refreshCommits)
                _repo.RefreshCommits();
        }

        private void OnRepositoryChanged(object o, FileSystemEventArgs e)
        {
            try
            {
                if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(e.Name) || e.Name.Equals(".git", StringComparison.Ordinal))
                    return;

                var name = e.Name.Replace('\\', '/').TrimEnd('/');
                if (name.EndsWith("/.git", StringComparison.Ordinal))
                    return;

                if (name.StartsWith(".git/", StringComparison.Ordinal))
                    HandleGitDirFileChanged(name.Substring(5));
                else
                    HandleWorkingCopyFileChanged(name, e.FullPath);
            }
            catch
            {
                // Never let an exception escape on the FileSystemWatcher thread.
            }
        }

        /// <summary>
        ///     The internal buffer overflowed (a large fetch or checkout writes thousands of files), so
        ///     some events were dropped and we cannot know which. Reload everything once things settle.
        /// </summary>
        private void OnWatcherError(object o, ErrorEventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            // Try to re-arm the watcher. On Windows the underlying directory handle can be
            // lost (directory renamed/recreated, removable drive hiccup), after which the
            // watcher stops raising events permanently.
            if (o is FileSystemWatcher watcher)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.EnableRaisingEvents = true;
                }
                catch
                {
                    // The watcher may be disposed or the path permanently gone.
                }
            }

            var desired = DateTime.Now.AddSeconds(1).ToFileTime();
            Interlocked.Exchange(ref _updateBranch, desired);
            Interlocked.Exchange(ref _updateTags, desired);
            Interlocked.Exchange(ref _updateStashes, desired);
            Interlocked.Exchange(ref _updateWC, desired);
            if (_repo.MayHaveSubmodules())
                Interlocked.Exchange(ref _updateSubmodules, desired);
        }

        private void OnGitDirChanged(object o, FileSystemEventArgs e)
        {
            try
            {
                if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(e.Name))
                    return;

                var name = e.Name.Replace('\\', '/').TrimEnd('/');
                HandleGitDirFileChanged(name);
            }
            catch
            {
                // Never let an exception escape on the FileSystemWatcher thread.
            }
        }

        private void OnWorkingCopyChanged(object o, FileSystemEventArgs e)
        {
            try
            {
                if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(e.Name))
                    return;

                var name = e.Name.Replace('\\', '/').TrimEnd('/');
                if (name.Equals(".git", StringComparison.Ordinal) ||
                    name.StartsWith(".git/", StringComparison.Ordinal) ||
                    name.EndsWith("/.git", StringComparison.Ordinal))
                    return;

                HandleWorkingCopyFileChanged(name, e.FullPath);
            }
            catch
            {
                // Never let an exception escape on the FileSystemWatcher thread.
            }
        }

        private void HandleGitDirFileChanged(string name)
        {
            if (name.Contains("fsmonitor--daemon/", StringComparison.Ordinal) ||
                name.EndsWith(".lock", StringComparison.Ordinal) ||
                name.StartsWith("lfs/", StringComparison.Ordinal))
                return;

            if (name.StartsWith("modules", StringComparison.Ordinal))
            {
                if (name.EndsWith("/HEAD", StringComparison.Ordinal) ||
                    name.EndsWith("/ORIG_HEAD", StringComparison.Ordinal))
                {
                    var desired = DateTime.Now.AddSeconds(1).ToFileTime();
                    Interlocked.Exchange(ref _updateSubmodules, desired);
                    Interlocked.Exchange(ref _updateWC, desired);
                }
            }
            else if (name.Equals("MERGE_HEAD", StringComparison.Ordinal) ||
                name.Equals("AUTO_MERGE", StringComparison.Ordinal))
            {
                if (_repo.MayHaveSubmodules())
                    Interlocked.Exchange(ref _updateSubmodules, DateTime.Now.AddSeconds(1).ToFileTime());
            }
            else if (name.StartsWith("refs/tags", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _updateTags, DateTime.Now.AddSeconds(.5).ToFileTime());
            }
            else if (name.StartsWith("refs/stash", StringComparison.Ordinal) || name.Equals("logs/refs/stash", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _updateStashes, DateTime.Now.AddSeconds(.5).ToFileTime());
            }
            else if (name.Equals("HEAD", StringComparison.Ordinal) ||
                name.Equals("BISECT_START", StringComparison.Ordinal) ||
                name.StartsWith("refs/heads/", StringComparison.Ordinal) ||
                name.StartsWith("refs/remotes/", StringComparison.Ordinal) ||
                (name.StartsWith("worktrees/", StringComparison.Ordinal) && name.EndsWith("/HEAD", StringComparison.Ordinal)))
            {
                Interlocked.Exchange(ref _updateBranch, DateTime.Now.AddSeconds(.5).ToFileTime());
            }
            else if (name.Equals("packed-refs", StringComparison.Ordinal))
            {
                var desired = DateTime.Now.AddSeconds(.5).ToFileTime();
                Interlocked.Exchange(ref _updateBranch, desired);
                Interlocked.Exchange(ref _updateTags, desired);
            }
            else if (name.StartsWith("reftable/", StringComparison.Ordinal))
            {
                var desired = DateTime.Now.AddSeconds(.5).ToFileTime();
                Interlocked.Exchange(ref _updateBranch, desired);
                Interlocked.Exchange(ref _updateTags, desired);
                Interlocked.Exchange(ref _updateStashes, desired);
            }
            else if (name.StartsWith("objects/", StringComparison.Ordinal) || name.Equals("index", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _updateWC, DateTime.Now.AddSeconds(1).ToFileTime());
            }
        }

        private void HandleWorkingCopyFileChanged(string name, string fullpath)
        {
            if (name.StartsWith(".vs/", StringComparison.Ordinal))
                return;

            if (name.Equals(".gitmodules", StringComparison.Ordinal))
            {
                var desired = DateTime.Now.AddSeconds(1).ToFileTime();
                Interlocked.Exchange(ref _updateSubmodules, desired);
                Interlocked.Exchange(ref _updateWC, desired);
                return;
            }

            var dir = Directory.Exists(fullpath) ? fullpath : Path.GetDirectoryName(fullpath);
            if (IsInSubmodule(dir))
            {
                Interlocked.Exchange(ref _updateSubmodules, DateTime.Now.AddSeconds(1).ToFileTime());
                return;
            }

            Interlocked.Exchange(ref _updateWC, DateTime.Now.AddSeconds(1).ToFileTime());
        }

        private bool IsInSubmodule(string folder)
        {
            if (string.IsNullOrEmpty(folder))
                return false;

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var current = new DirectoryInfo(folder).FullName;
            while (!current.Equals(_root, comparison))
            {
                lock (_submoduleRoots)
                {
                    foreach (var root in _submoduleRoots)
                    {
                        if (current.Equals(root, comparison) ||
                            (current.StartsWith(root, comparison) &&
                             current.Length > root.Length &&
                             (current[root.Length] == Path.DirectorySeparatorChar || current[root.Length] == Path.AltDirectorySeparatorChar)))
                            return true;
                    }
                }

                if (File.Exists(Path.Combine(current, ".git")))
                {
                    lock (_submoduleRoots)
                        _submoduleRoots.Add(current);

                    return true;
                }

                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || parent.Equals(current, comparison))
                    break;

                current = parent;
            }

            return false;
        }

        private readonly IRepository _repo;
        private readonly string _root;
        private List<FileSystemWatcher> _watchers;
        private readonly HashSet<string> _submoduleRoots;
        private Timer _timer;
        private int _disposed;
        private int _tickQueued;

        private long _lockCount;
        private long _updateWC;
        private long _updateBranch;
        private long _updateSubmodules;
        private long _updateStashes;
        private long _updateTags;
    }
}

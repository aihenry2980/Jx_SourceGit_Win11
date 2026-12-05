using System.Reflection;
using Avalonia.Threading;
using SourceGit.Models;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestCrashSafety()
    {
        TestCancellationCallbackSafety();
        TestWatcherCloseSafety();
        TestRepositoryCloseSafety();
        TestConcurrentCommandOutputSafety();
    }

    private static void TestCancellationCallbackSafety()
    {
        var log = new CommandLog("Cancellation after process cleanup");
        var cancellation = new CancellationTokenSource();
        log.SetCancelAction(cancellation.Cancel);
        cancellation.Dispose();
        log.Cancel();
        log.Complete(false);
        Check(log.IsCancellationRequested && !log.CanCancel && log.Content.Contains("already ended"),
            "A late Cancel click on a disposed cancellation source is harmless and explained in the log");

        using var active = new CancellationTokenSource();
        using var brokenCallback = active.Token.Register(() => throw new InvalidOperationException("fixture cancellation callback"));
        log = new CommandLog("Failing cancellation callback");
        log.SetCancelAction(active.Cancel);
        log.Cancel();
        log.Complete(false);
        Check(active.IsCancellationRequested && log.Content.Contains("fixture cancellation callback"),
            "Cancellation callback failures are reported without escaping into the UI");

        var calls = 0;
        log = new CommandLog("Normal cancellation");
        log.SetCancelAction(() => calls++);
        log.Cancel();
        log.Cancel();
        log.Complete(false);
        log.Cancel();
        Check(calls == 1 && log.IsCancellationRequested && !log.IsSuccessful,
            "Normal cancellation still runs exactly once and is never recorded as successful");
    }

    private static void TestWatcherCloseSafety()
    {
        var path = NewRepository("watcher close safety");
        var probe = new CrashSafetyRefreshProbe();
        using var watcher = new Watcher(probe, path, Path.Combine(path, ".git"));
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        ((Timer)typeof(Watcher).GetField("_timer", flags).GetValue(watcher)).Change(Timeout.Infinite, Timeout.Infinite);
        void MarkBranch() => typeof(Watcher).GetField("_updateBranch", flags)
            .SetValue(watcher, DateTime.Now.AddSeconds(-2).ToFileTime());
        void Tick() => Task.Run(() => Invoke(watcher, "Tick", new object[] { null })).GetAwaiter().GetResult();

        MarkBranch();
        Tick();
        Check(probe.BranchRefreshes == 0, "File watcher timer never mutates repository UI state from its worker thread");
        PumpFor(50);
        Check(probe.BranchRefreshes == 1 && probe.AllOnUiThread, "Watcher refreshes are applied on the UI thread");

        var firstLock = watcher.Lock();
        using (var secondLock = watcher.Lock())
        {
            firstLock.Dispose();
            firstLock.Dispose();
            MarkBranch();
            Tick();
            PumpFor(30);
            Check(probe.BranchRefreshes == 1, "Disposing a watcher lock twice cannot release another running operation's lock");
        }
        Tick();
        PumpFor(30);
        Check(probe.BranchRefreshes == 2, "Watcher resumes when the last operation releases its lock");

        MarkBranch();
        for (var i = 0; i < 100; i++)
            Tick();
        PumpFor(30);
        Check(probe.BranchRefreshes == 3, "Pending watcher timer ticks are coalesced instead of flooding the UI queue");

        MarkBranch();
        Tick();
        watcher.Dispose();
        PumpFor(50);
        Check(probe.BranchRefreshes == 3, "Disposing a watcher invalidates already queued refreshes before repository teardown");
        watcher.Dispose();
        Tick();
        PumpFor(30);
        Check(probe.BranchRefreshes == 3, "Watcher disposal and late timer callbacks are idempotent");
    }

    private static void TestRepositoryCloseSafety()
    {
        var path = NewRepository("repository close safety");
        Git(path, "commit", "--allow-empty", "-m", "initial");
        var repo = Open(path);
        var states = repo.UIStates;
        var copy = repo.WorkingCopy;
        var gitDir = repo.GitDir;
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        using var watcherLock = repo.LockWatcher();
        var mergeMessage = Path.Combine(gitDir, "MERGE_MSG");
        File.WriteAllText(Path.Combine(gitDir, "MERGE_HEAD"), Git(path, "rev-parse", "HEAD"));
        var merge = Wait(MergeInProgress.CreateAsync(repo));
        typeof(WorkingCopy).GetField("_inProgressContext", flags).SetValue(copy, merge);
        copy.CommitMessage = "Important merge draft that must survive an I/O failure";
        var expected = copy.CommitMessage;
        var first = new CommandLog("Cancel removes a background task");
        var second = new CommandLog("Another background task");
        var tracked = typeof(Repository).GetMethod("TrackBackgroundTask", flags);
        var firstTask = (RepositoryBackgroundTask)tracked.Invoke(repo, [first]);
        tracked.Invoke(repo, [second]);
        var canceled = false;
        first.SetCancelAction(() => repo.BackgroundTasks.Remove(firstTask));
        second.SetCancelAction(() => canceled = true);
        File.WriteAllText(mergeMessage, "existing merge message");
        try
        {
            using (var blocked = new FileStream(mergeMessage, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                repo.Close();
            Check(repo.WorkingCopy == null && repo.UIStates == null && repo.BackgroundTasks.Count == 0 && canceled,
                "Closing completes teardown even when saving MERGE_MSG fails and cancellation mutates the task list");
            Check(states.LastCommitMessage == expected && RepositoryUIStates.Load(gitDir).LastCommitMessage == expected,
                "An unwritable merge message keeps the user's draft in persisted repository UI state");
            Check(File.ReadAllText(mergeMessage) == "existing merge message", "Failed draft persistence leaves the existing merge message intact");
            repo.Close();
            Check(repo.WorkingCopy == null, "Closing the same repository twice is harmless");
            var reopened = Open(path);
            try
            {
                WaitUntil(() => reopened.WorkingCopy.InProgressContext is MergeInProgress, "Merge context did not reload after close.");
                Check(reopened.WorkingCopy.CommitMessage == expected,
                    "Reopening an in-progress merge restores the fallback draft instead of overwriting it with stale MERGE_MSG");
            }
            finally { reopened.Close(); }
            Check(File.ReadAllText(mergeMessage) == expected && string.IsNullOrEmpty(RepositoryUIStates.Load(gitDir).LastCommitMessage),
                "A later successful close saves the draft normally and clears its UI-state fallback");
        }
        finally
        {
            first.Complete(false);
            second.Complete(false);
            if (repo.WorkingCopy != null)
                repo.Close();
        }
    }

    private static void TestConcurrentCommandOutputSafety()
    {
        var command = new SourceGit.Commands.Command();
        var errors = new List<string>();
        var receive = typeof(SourceGit.Commands.Command).GetMethod("HandleOutput", BindingFlags.NonPublic | BindingFlags.Instance)
            .CreateDelegate<Action<string, List<string>>>(command);
        var tasks = Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++)
                receive($"error {worker}:{i}", errors);
        })).ToArray();
        Wait(Task.WhenAll(tasks));
        Check(errors.Count == 16000 && errors.Distinct().Count() == 16000,
            "Concurrent stdout and stderr callbacks retain every error without corrupting shared storage");
    }

    private sealed class CrashSafetyRefreshProbe : IRepository
    {
        public int BranchRefreshes;
        public bool AllOnUiThread = true;
        public bool MayHaveSubmodules() => false;
        public void RefreshBranches() { CheckThread(); BranchRefreshes++; }
        public void RefreshWorktrees() => CheckThread();
        public void RefreshTags() => CheckThread();
        public void RefreshCommits() => CheckThread();
        public void RefreshSubmodules(bool force = false) => CheckThread();
        public void RefreshWorkingCopyChanges() => CheckThread();
        public void RefreshStashes() => CheckThread();
        private void CheckThread() => AllOnUiThread &= Dispatcher.UIThread.CheckAccess();
    }
}

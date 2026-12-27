using SourceGit.Models;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestRefRefresh()
    {
        var path = NewRepository("automatic ref refresh");
        var remote = Path.Combine(_root, "refresh-remote.git");
        Git(_root, "init", "--bare", remote);
        Git(path, "remote", "add", "origin", remote);
        Git(path, "commit", "--allow-empty", "-m", "base");
        Git(path, "push", "-u", "origin", "main");
        Git(path, "checkout", "-b", "incoming");
        File.WriteAllText(Path.Combine(path, "other.txt"), "incoming");
        Git(path, "add", ".");
        Git(path, "commit", "-m", "incoming");
        Git(path, "checkout", "main");
        File.WriteAllText(Path.Combine(path, "local.txt"), "local");
        Git(path, "add", ".");
        Git(path, "commit", "-m", "local");
        var repo = Open(path);
        try
        {
            using var watcherLock = repo.LockWatcher();
            var before = repo.CurrentBranch.Head;
            var incoming = repo.Branches.Single(b => b.IsLocal && b.Name == "incoming");
            Check(Wait(new Rebase(repo, repo.CurrentBranch, incoming, false).Sure()), "Rebase succeeds without watcher updates");
            var head = Git(path, "rev-parse", "HEAD");
            Check(head != before && repo.CurrentBranch.Head == head && repo.CurrentBranch.Ahead.Count == 2 &&
                repo.Histories.Commits.Any(c => c.SHA == head && c.IsCurrentHead),
                "Rebase updates HEAD, history and ahead count before returning");
            Check(Wait(new Push(repo, repo.CurrentBranch).Sure()), "Push succeeds without watcher updates");
            Check(!repo.CurrentBranch.IsTrackStatusVisible && repo.Branches.Any(b => b.FullName == "refs/remotes/origin/main" && b.Head == head) &&
                repo.Histories.Commits.Single(c => c.SHA == head).Decorators.Any(d => d.Name == "origin/main"),
                "Push updates the remote decoration, branch and ahead count before returning");
        }
        finally { repo.Close(); }
    }

    private static void TestPatchMergeIntegration()
    {
        var path = NewRepository("mailbox apply integration");
        File.WriteAllText(Path.Combine(path, "file.txt"), "base\n");
        Git(path, "add", ".");
        Git(path, "commit", "-m", "base");
        Git(path, "checkout", "-b", "incoming");
        File.WriteAllText(Path.Combine(path, "file.txt"), "incoming\n");
        Git(path, "commit", "-am", "mail subject");
        var patch = Path.Combine(_root, "mailbox.patch");
        File.WriteAllText(patch, Git(path, "format-patch", "-1", "--stdout") + "\n");
        Git(path, "checkout", "main");
        File.WriteAllText(Path.Combine(path, "file.txt"), "ours\n");
        Git(path, "commit", "-am", "local subject");
        var original = Git(path, "rev-parse", "HEAD");
        var repo = Open(path);
        try
        {
            using var watcherLock = repo.LockWatcher();
            var apply = new SourceGit.ViewModels.Apply(repo) { PatchFile = patch, CommitChanges = true };
            Check(apply.CanCreateCommit, "Format-patch files enable creating commits while applying a patch");
            Check(!Wait(apply.Sure()), "Conflicting mailbox patch enters git am state without pretending to succeed");
            WaitUntil(() => repo.WorkingCopy.InProgressContext is AmInProgress, "Mailbox progress state did not load.");
            Check(repo.WorkingCopy.CommitMessage.Contains("mail subject"), "Mailbox progress loads its final commit message");
            Wait(repo.WorkingCopy.InProgressContext.AbortAsync(new CommandLog("Abort mailbox fixture")));
            Invoke(repo.WorkingCopy, "ScheduleUpdateInProgressState");
            WaitUntil(() => repo.WorkingCopy.InProgressContext == null, "Mailbox progress did not clear after abort.");
            Check(Git(path, "rev-parse", "HEAD") == original && File.ReadAllText(Path.Combine(path, "file.txt")).TrimEnd('\r', '\n') == "ours",
                "Aborting mailbox application restores the branch and original file content");
            Check(string.IsNullOrEmpty(repo.WorkingCopy.CommitMessage), "Aborting mailbox application clears its auto-loaded message");

            var rebase = new Rebase(repo, repo.CurrentBranch, repo.Branches.Single(b => b.Name == "incoming"), false);
            Check(!Wait(rebase.Sure()) && repo.WorkingCopy.HasUnsolvedConflicts, "Rebase exposes conflicts with the watcher locked");
            WaitUntil(() => repo.WorkingCopy.InProgressContext is RebaseInProgress, "Async rebase progress did not load.");
            Check(((RebaseInProgress)repo.WorkingCopy.InProgressContext).StoppedAt?.SHA == original,
                "Mailbox integration preserves asynchronous rebase metadata loading");
            Wait(repo.WorkingCopy.AbortMergeAsync());
            WaitUntil(() => repo.WorkingCopy.InProgressContext == null, "Rebase progress did not clear after abort.");
            Check(Git(path, "rev-parse", "HEAD") == original && repo.CurrentBranch.Head == original &&
                !repo.WorkingCopy.HasUnsolvedConflicts && repo.LocalChangesCount == 0,
                "Aborting rebase restores its original branch and clears conflicts");

            var staleApply = Path.Combine(path, ".git", "rebase-apply");
            Directory.CreateDirectory(staleApply);
            Invoke(repo.WorkingCopy, "ScheduleUpdateInProgressState");
            WaitUntil(() => !Directory.Exists(staleApply), "Stale apply metadata was not cleaned up.");
            Check(repo.WorkingCopy.InProgressContext == null, "A leftover apply directory without an applying marker is not mistaken for an active mailbox operation");
        }
        finally
        {
            PumpFor(100);
            repo.Close();
        }
    }
}

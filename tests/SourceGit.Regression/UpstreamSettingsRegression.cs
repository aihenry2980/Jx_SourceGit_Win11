using System.Diagnostics;
using System.Reflection;
using SourceGit.Models;
using SourceGit.ViewModels;

internal static partial class Program
{
    private static void TestUpstreamSettings()
    {
        var path = NewRepository("push-remote");
        Git(path, "commit", "--allow-empty", "-m", "base");
        Git(path, "remote", "add", "origin", "https://example.invalid/fork.git");
        Git(path, "remote", "add", "upstream", "https://example.invalid/project.git");
        Git(path, "update-ref", "refs/remotes/upstream/main", "HEAD");
        Git(path, "branch", "--set-upstream-to=upstream/main");
        Git(path, "config", "branch.main.pushRemote", "origin");
        Git(path, "config", "branch.Main.pushRemote", "upstream");
        var repo = Open(path);
        try
        {
            var push = new Push(repo, repo.CurrentBranch);
            Check(push.SelectedRemote.Name == "origin" && push.SelectedRemoteBranch.Name == "main" && !push.Tracking,
                "Push honors case-sensitive pushRemote without changing tracking");
            var flow = repo.SubmoduleCommitFlow;
            Wait(flow.RefreshAsync());
            WaitUntil(() => !flow.IsLoading, "Commit Flow scan timed out");
            var node = flow.Nodes.Single(n => n.Depth == 0);
            Check(node.PushRemote == "origin" && node.PushRemoteBranch == "main" && !node.SetPushTracking,
                "Commit Flow targets the fork and preserves upstream");
            var resolve = typeof(Rebase).GetMethod("TryResolveForcePushTarget", BindingFlags.Static | BindingFlags.NonPublic);
            object[] args = [repo, repo.CurrentBranch, true, null, null, false];
            Check((bool)resolve.Invoke(null, args) && ((Remote)args[3]).Name == "origin" &&
                ((Branch)args[4]).Name == "main" && !(bool)args[5], "Rebase force-push targets the fork");

            Git(path, "config", "branch.main.pushRemote", "removed");
            Wait(InvokeTask(repo, "RefreshBranchesAsync"));
            Check(!Rebase.CanForcePushAfterRebase(repo, repo.CurrentBranch), "Missing pushRemote cannot fall back to upstream");
            TestAutoFetchSettings(repo);
        }
        finally
        {
            repo.Close();
        }

        TestDetachedAction();
    }

    private static void TestAutoFetchSettings(Repository repo)
    {
        var preferences = Preferences.Instance;
        var (enabled, interval) = (preferences.EnableAutoFetch, preferences.AutoFetchInterval);
        var timer = typeof(Repository).GetField("_autoFetchTimer", BindingFlags.Instance | BindingFlags.NonPublic);
        try
        {
            var settings = new RepositoryConfigure(repo);
            preferences.AutoFetchInterval = 23;
            preferences.EnableAutoFetch = true;
            Check(!settings.OverrideAutoFetch && repo.CanAutoFetch && settings.AutoFetchInterval == 23 &&
                timer.GetValue(repo) != null, "Global schedule starts on an already open repository");
            settings.OverrideAutoFetch = true;
            settings.EnableAutoFetch = false;
            repo.EnsureAutoFetchTimerState();
            Check(!repo.CanAutoFetch && timer.GetValue(repo) == null, "Explicit local off overrides global on");
            settings.EnableAutoFetch = true;
            settings.AutoFetchInterval = 7;
            preferences.EnableAutoFetch = false;
            Check(repo.CanAutoFetch && repo.EffectiveAutoFetchInterval == 7 && timer.GetValue(repo) != null,
                "Explicit local schedule overrides global off");
            settings.EnableAutoSyncAll = true;
            Check(repo.EffectiveAutoSyncAll && !repo.EffectiveAutoFetch, "Automatic sync remains exclusive");
            settings.OverrideAutoFetch = false;
            Check(!repo.CanAutoFetch && !repo.EffectiveAutoSyncAll, "Inheriting global off stops local sync");
            Check(new RepositorySettings { EnableAutoSyncAll = true }.OverrideAutoFetch, "Legacy sync is preserved");
        }
        finally
        {
            preferences.EnableAutoFetch = enabled;
            preferences.AutoFetchInterval = interval;
        }
    }

    private static void TestDetachedAction()
    {
        var path = NewRepository("detached action");
        var probe = new CustomActionRefreshProbe();
        using var watcher = new Watcher(probe, path, Path.Combine(path, ".git"));
        var repo = new Repository(false, path, Path.Combine(path, ".git"));
        typeof(Repository).GetField("_watcher", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(repo, watcher);
        var child = new CustomAction
        {
            Executable = Environment.ProcessPath,
            Arguments = (Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                ? $"\"{typeof(Program).Assembly.Location}\" " : "") + "--custom-action-child quiet",
            WaitForExit = false,
        };
        try
        {
            PumpFor(100);
            Check(Wait(new ExecuteCustomAction(repo, child, null).Sure()), "Detached action launches");
            WaitUntil(() => File.Exists(Path.Combine(path, "ready")), "Detached action failed to start");
            using var process = Process.GetProcessById(int.Parse(File.ReadAllText(Path.Combine(path, "child.pid"))));
            WaitUntil(() => probe.Count > 0, "Detached child blocked the repository watcher");
            Check(!process.HasExited && repo.Logs.Count == 0, "Detached action does not wait for exit or create a monitored log");
            File.WriteAllText(Path.Combine(path, "release"), "");
            WaitUntil(() => process.HasExited, "Detached child did not exit");
        }
        finally
        {
            File.WriteAllText(Path.Combine(path, "release"), "");
        }
    }
}

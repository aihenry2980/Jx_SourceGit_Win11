using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public interface ICustomActionControlParameter
    {
        string GetValue();
    }

    public class CustomActionControlTextBox : ICustomActionControlParameter
    {
        public string Label { get; set; }
        public string Placeholder { get; set; }
        public string Text { get; set; }
        public string Formatter { get; set; }

        public CustomActionControlTextBox(string label, string placeholder, string defaultValue, string formatter)
        {
            Label = label + ":";
            Placeholder = placeholder;
            Text = defaultValue;
            Formatter = formatter;
        }

        public string GetValue()
        {
            if (string.IsNullOrEmpty(Text))
                return string.Empty;
            return string.IsNullOrEmpty(Formatter) ? Text : Formatter.Replace("${VALUE}", Text);
        }
    }

    public class CustomActionControlPathSelector : ObservableObject, ICustomActionControlParameter
    {
        public string Label { get; set; }
        public string Placeholder { get; set; }
        public bool IsFolder { get; set; }

        public string Path
        {
            get => _path;
            set => SetProperty(ref _path, value);
        }

        public CustomActionControlPathSelector(string label, string placeholder, bool isFolder, string defaultValue)
        {
            Label = label + ":";
            Placeholder = placeholder;
            IsFolder = isFolder;
            _path = defaultValue;
        }

        public string GetValue() => _path;

        private string _path;
    }

    public class CustomActionControlCheckBox : ICustomActionControlParameter
    {
        public string Label { get; set; }
        public string ToolTip { get; set; }
        public string CheckedValue { get; set; }
        public bool IsChecked { get; set; }

        public CustomActionControlCheckBox(string label, string tooltip, string checkedValue, bool isChecked)
        {
            Label = label;
            ToolTip = string.IsNullOrEmpty(tooltip) ? null : tooltip;
            CheckedValue = checkedValue;
            IsChecked = isChecked;
        }

        public string GetValue() => IsChecked ? CheckedValue : string.Empty;
    }

    public class CustomActionControlComboBox : ObservableObject, ICustomActionControlParameter
    {
        public string Label { get; set; }
        public string Description { get; set; }
        public List<string> Options { get; set; } = [];
        public string Value { get; set; }

        public CustomActionControlComboBox(string label, string description, string options)
        {
            Label = label;
            Description = description;

            var parts = options.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length > 0)
            {
                Options.AddRange(parts);
                Value = parts[0];
            }
        }

        public string GetValue() => Value;
    }

    public class CustomActionControlBranchSelector : ObservableObject, ICustomActionControlParameter
    {
        public string Label { get; set; }
        public string Description { get; set; }
        public List<Models.Branch> Branches { get; set; } = [];
        public Models.Branch SelectedBranch { get; set; }

        public CustomActionControlBranchSelector(string label, string description, Repository repo, bool isLocal, bool useFriendlyName, object target)
        {
            Label = label;
            Description = description;
            _useFriendlyName = useFriendlyName;

            foreach (var b in repo.Branches)
            {
                if (b.IsLocal == isLocal && !b.IsDetachedHead)
                    Branches.Add(b);
            }

            if (Branches.Count == 0)
                return;

            if (target is Models.Branch branch)
            {
                if (isLocal)
                {
                    var prefer = Branches.Find(b => b.FullName.Equals(branch.FullName, StringComparison.Ordinal));
                    if (prefer != null)
                    {
                        SelectedBranch = prefer;
                        return;
                    }
                }
                else if (!string.IsNullOrEmpty(branch.Upstream))
                {
                    var upstream = Branches.Find(b => b.FullName.Equals(branch.Upstream, StringComparison.Ordinal));
                    if (upstream != null)
                    {
                        SelectedBranch = upstream;
                        return;
                    }
                }
            }

            SelectedBranch = Branches[0];
        }

        public string GetValue()
        {
            if (SelectedBranch == null)
                return string.Empty;

            return _useFriendlyName ? SelectedBranch.FriendlyName : SelectedBranch.Name;
        }

        private bool _useFriendlyName = false;
    }

    public class ExecuteCustomAction : Popup
    {
        public Models.CustomAction CustomAction
        {
            get;
        }

        public object Target
        {
            get;
        }

        public List<ICustomActionControlParameter> ControlParameters
        {
            get;
        } = [];

        public ExecuteCustomAction(Repository repo, Models.CustomAction action, object scopeTarget)
        {
            _repo = repo;
            CustomAction = action;
            Target = scopeTarget ?? Models.Null.Instance;

            foreach (var ctl in CustomAction.Controls)
            {
                switch (ctl.Type)
                {
                    case Models.CustomActionControlType.TextBox:
                        ControlParameters.Add(new CustomActionControlTextBox(ctl.Label, ctl.Description, PrepareStringByTarget(ctl.StringValue), ctl.StringFormatter));
                        break;
                    case Models.CustomActionControlType.PathSelector:
                        ControlParameters.Add(new CustomActionControlPathSelector(ctl.Label, ctl.Description, ctl.BoolValue, PrepareStringByTarget(ctl.StringValue)));
                        break;
                    case Models.CustomActionControlType.CheckBox:
                        ControlParameters.Add(new CustomActionControlCheckBox(ctl.Label, ctl.Description, ctl.StringValue, ctl.BoolValue));
                        break;
                    case Models.CustomActionControlType.ComboBox:
                        ControlParameters.Add(new CustomActionControlComboBox(ctl.Label, ctl.Description, PrepareStringByTarget(ctl.StringValue)));
                        break;
                    case Models.CustomActionControlType.LocalBranchSelector:
                        ControlParameters.Add(new CustomActionControlBranchSelector(ctl.Label, ctl.Description, _repo, true, false, scopeTarget ?? _repo.CurrentBranch));
                        break;
                    case Models.CustomActionControlType.RemoteBranchSelector:
                        ControlParameters.Add(new CustomActionControlBranchSelector(ctl.Label, ctl.Description, _repo, false, ctl.BoolValue, scopeTarget ?? _repo.CurrentBranch));
                        break;
                }
            }
        }

        public override Task<bool> Sure()
        {
            ProgressDescription = "Run custom action ...";

            var cmdline = PrepareStringByTarget(CustomAction.Arguments);
            for (var i = ControlParameters.Count - 1; i >= 0; i--)
            {
                var param = ControlParameters[i];
                cmdline = cmdline.Replace($"${i + 1}", param.GetValue());
            }

            if (!CustomAction.WaitForExit)
                return StartDetachedAsync(cmdline);

            var log = _repo.CreateLog(CustomAction.Name);
            log.AutoCloseOnSuccess = true;
            Use(log);

            log.AppendLine($"$ {CustomAction.Executable} {cmdline}\n");
            ShowOrFocusLogs(log);

            var cancellation = new CancellationTokenSource();
            log.SetCancelAction(cancellation.Cancel);
            // The action window closes immediately. Transfer ownership to the background
            // operation so ref updates cannot trigger refreshes halfway through a fetch.
            var lockWatcher = _repo.LockWatcher();
            _ = Task.Run(async () =>
            {
                using (cancellation)
                using (lockWatcher)
                    await RunAsync(cmdline, log, cancellation.Token).ConfigureAwait(false);
            });
            return Task.FromResult(true);
        }

        private string PrepareStringByTarget(string org)
        {
            var repoPath = OperatingSystem.IsWindows() ? _repo.FullPath.Replace("/", "\\") : _repo.FullPath;
            org = org.Replace("${REPO}", repoPath);

            if (Target is Models.Branch { IsDetachedHead: false } targetBranch)
                org = org.Replace("${BRANCH}", targetBranch.Name).Replace("${BRANCH_FRIENDLY_NAME}", targetBranch.FriendlyName).Replace("${REMOTE}", targetBranch.Remote);
            else if (_repo.CurrentBranch is { IsDetachedHead: false } currentBranch)
                org = org.Replace("${BRANCH}", currentBranch.Name).Replace("${BRANCH_FRIENDLY_NAME}", currentBranch.FriendlyName);
            else
                org = org.Replace("${BRANCH}", "HEAD").Replace("${BRANCH_FRIENDLY_NAME}", "HEAD");

            return Target switch
            {
                Models.Branch b => org.Replace("${SHA}", b.Head),
                Models.Commit c => org.Replace("${SHA}", c.SHA),
                Models.Tag t => org.Replace("${SHA}", t.SHA).Replace("${TAG}", t.Name),
                Models.Remote r => org.Replace("${REMOTE}", r.Name),
                Models.CustomActionTargetFile f => org.Replace("${SHA}", f.Revision?.SHA ?? "HEAD").Replace("${FILE}", f.File),
                _ => org
            };
        }

        private async Task<bool> StartDetachedAsync(string args)
        {
            try
            {
                var start = new ProcessStartInfo(CustomAction.Executable, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = _repo.FullPath,
                };
                // Dispose the process handle, not the child. No output pipes or watcher lock.
                using var process = await Task.Run(() => Process.Start(start));
                return process != null;
            }
            catch (Exception e)
            {
                _repo.SendNotification(e.Message, true);
                return false;
            }
        }

        private async Task RunAsync(string args, CommandLog log, CancellationToken cancellationToken)
        {
            using var proc = new Process();
            using var reading = new CancellationTokenSource();
            var started = false;
            var succeeded = false;
            Task output = Task.CompletedTask;
            Task errors = Task.CompletedTask;
            var lastOutput = Environment.TickCount64;
            var errorTail = new StringBuilder();
            try
            {
                var start = new ProcessStartInfo();
                start.FileName = CustomAction.Executable;
                start.Arguments = args;
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                start.StandardOutputEncoding = Encoding.UTF8;
                start.StandardErrorEncoding = Encoding.UTF8;
                start.WorkingDirectory = _repo.FullPath;

                proc.StartInfo = start;

                cancellationToken.ThrowIfCancellationRequested();
                proc.Start();
                started = true;
                log.AppendLine($"[Process started: PID {proc.Id}; working directory: {_repo.FullPath}]");
                output = ReadOutputAsync(proc.StandardOutput, false);
                errors = ReadOutputAsync(proc.StandardError, true);

                // Do not use BeginOutputReadLine: an inherited pipe can outlive the BAT,
                // and an unterminated progress line can grow without bound in its reader.
                var exit = proc.WaitForExitAsync(cancellationToken);
                while (!exit.IsCompleted)
                {
                    var interval = Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                    if (await Task.WhenAny(exit, interval).ConfigureAwait(false) == exit)
                        break;
                    cancellationToken.ThrowIfCancellationRequested();
                    if (output.IsFaulted)
                        await output.ConfigureAwait(false);
                    if (errors.IsFaulted)
                        await errors.ConfigureAwait(false);
                    var quietSeconds = (Environment.TickCount64 - Interlocked.Read(ref lastOutput)) / 1000;
                    if (quietSeconds >= 30)
                        log.AppendLine($"[No output for {quietSeconds}s. The script may be waiting for network access or input. Use Cancel task to stop it.]");
                }
                await exit.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    log.AppendLine("[The script exited, but a child process kept its output pipe open. Stopped waiting for output.]");
                    await reading.CancelAsync().ConfigureAwait(false);
                }

                var exitCode = proc.ExitCode;
                log?.AppendLine($"[Process exited with code {exitCode}]");
                if (exitCode != 0)
                {
                    string errMsg;
                    lock (errorTail)
                        errMsg = errorTail.ToString().Trim();
                    if (!string.IsNullOrEmpty(errMsg))
                        App.RaiseException(_repo.FullPath, errMsg);
                    else
                        App.RaiseException(_repo.FullPath, $"Custom action exited with code {exitCode}.");
                }

                succeeded = exitCode == 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // WaitForExitAsync cancels the wait, not the BAT or its children. Do
                // process-tree termination here on the worker, never in the UI callback.
                if (started)
                    await StopProcessAsync().ConfigureAwait(false);

                log.AppendLine("[Custom action canceled]");
            }
            catch (Exception e)
            {
                if (started)
                    await StopProcessAsync().ConfigureAwait(false);
                log?.AppendLine(e.Message);
                App.RaiseException(_repo.FullPath, e.Message);
            }
            finally
            {
                await reading.CancelAsync().ConfigureAwait(false);
                try
                {
                    await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (reading.IsCancellationRequested)
                {
                    // Cancellation also releases reads held open by child processes.
                }
                catch (Exception e)
                {
                    log.AppendLine($"[Stopped reading custom action output: {e.Message}]");
                }

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    log.Complete(succeeded);
                    Cleanup();
                });
            }

            async Task StopProcessAsync()
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                    await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    log.AppendLine($"[Could not finish stopping the custom action: {e.Message}]");
                }
            }

            async Task ReadOutputAsync(StreamReader reader, bool isError)
            {
                // A continuously readable stdout must not delay starting stderr or the exit monitor.
                await Task.Yield();
                var buffer = new char[4096];
                var line = new StringBuilder();
                var skipLineFeed = false;
                try
                {
                    int count;
                    while ((count = await reader.ReadAsync(buffer.AsMemory(), reading.Token).ConfigureAwait(false)) > 0)
                    {
                        reading.Token.ThrowIfCancellationRequested();
                        Interlocked.Exchange(ref lastOutput, Environment.TickCount64);
                        for (var i = 0; i < count; i++)
                        {
                            var ch = buffer[i];
                            if (ch == '\n' && skipLineFeed)
                            {
                                skipLineFeed = false;
                                continue;
                            }
                            skipLineFeed = ch == '\r';
                            if (ch == '\r' || ch == '\n')
                            {
                                PublishLine();
                            }
                            else
                            {
                                line.Append(ch);
                                if (line.Length >= buffer.Length)
                                    PublishLine();
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (reading.IsCancellationRequested)
                {
                    // Keep the final partial progress line when stopping a script.
                }
                finally
                {
                    if (line.Length > 0)
                        PublishLine();
                }

                void PublishLine()
                {
                    var text = line.ToString();
                    line.Clear();
                    log.AppendLine(text);
                    if (isError)
                    {
                        // Only the tail is needed for the failure notification.
                        lock (errorTail)
                        {
                            errorTail.AppendLine(text);
                            if (errorTail.Length > 16 * 1024)
                                errorTail.Remove(0, errorTail.Length - 16 * 1024);
                        }
                    }
                }
            }
        }

        private void ShowOrFocusLogs(CommandLog log)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (App.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { Windows: { } windows })
                {
                    foreach (var window in windows)
                    {
                        if (window is Views.ViewLogs &&
                            window.DataContext is ViewModels.ViewLogs vm &&
                            ReferenceEquals(vm.Logs, _repo.Logs))
                        {
                            vm.SelectedLog = log;

                            if (window.WindowState == WindowState.Minimized)
                                window.WindowState = WindowState.Normal;

                            window.Activate();
                            return;
                        }
                    }
                }

                App.ShowWindow(new ViewModels.ViewLogs(_repo));
            });
        }

        private readonly Repository _repo = null;
    }
}

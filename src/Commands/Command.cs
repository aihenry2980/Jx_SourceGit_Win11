using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public partial class Command
    {
        public class Result
        {
            public bool IsSuccess { get; set; } = false;
            public string StdOut { get; set; } = string.Empty;
            public string StdErr { get; set; } = string.Empty;

            public static Result Failed(string reason) => new Result() { StdErr = reason };
        }

        public enum EditorType
        {
            None,
            CoreEditor,
            RebaseEditor,
        }

        public string Context { get; set; } = string.Empty;
        public string WorkingDirectory { get; set; } = null;
        public EditorType Editor { get; set; } = EditorType.CoreEditor;
        public string SSHKey { get; set; } = string.Empty;
        public string Args { get; set; } = string.Empty;

        // Only used in `ExecAsync` mode.
        public CancellationToken CancellationToken { get; set; } = CancellationToken.None;
        public bool RaiseError { get; set; } = true;
        public Models.ICommandLog Log { get; set; } = null;
        public Action<string> OnOutputLine { get; set; } = null;

        public async Task<bool> ExecAsync()
        {
            if (CancellationToken.IsCancellationRequested ||
                !await ConfirmBeforeExecutionAsync().ConfigureAwait(false) ||
                CancellationToken.IsCancellationRequested)
                return false;

            Log?.AppendLine($"$ git {Args}\n");

            var errs = new List<string>();

            using var proc = new Process();
            proc.StartInfo = CreateGitStartInfo(true);
            proc.OutputDataReceived += (_, e) => HandleOutput(e.Data, errs);
            proc.ErrorDataReceived += (_, e) => HandleOutput(e.Data, errs);

            var captured = new CapturedProcess() { Process = proc };
            var capturedLock = new object();
            CancellationTokenRegistration registration = default;
            try
            {
                proc.Start();

                // Not safe, please only use `CancellationToken` in readonly commands.
                if (CancellationToken.CanBeCanceled)
                {
                    registration = CancellationToken.Register(() =>
                    {
                        lock (capturedLock)
                        {
                            try
                            {
                                if (captured is { Process: { HasExited: false } })
                                    Native.OS.TerminateProcess(captured.Process);
                            }
                            catch
                            {
                                // Ignore errors when trying to terminate the process.
                            }
                        }
                    });
                }
            }
            catch (Exception e)
            {
                if (RaiseError)
                    RaiseException(e.Message);

                Log?.AppendLine(string.Empty);
                return false;
            }

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            try
            {
                await proc.WaitForExitAsync(CancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                HandleOutput(e.Message, errs);
            }

            lock (capturedLock)
            {
                captured.Process = null;
            }
            registration.Dispose();

            Log?.AppendLine(string.Empty);

            if (CancellationToken.IsCancellationRequested)
                return false;

            if (proc.ExitCode != 0)
            {
                if (RaiseError)
                {
                    string errMsg;
                    lock (errs)
                        errMsg = string.Join("\n", errs).Trim();
                    if (!string.IsNullOrEmpty(errMsg))
                        RaiseException(errMsg);
                }

                return false;
            }

            return true;
        }

        protected virtual Task<bool> ConfirmBeforeExecutionAsync() => Task.FromResult(true);

        protected Result ReadToEnd()
        {
            using var proc = new Process();
            proc.StartInfo = CreateGitStartInfo(true);

            try
            {
                proc.Start();
            }
            catch (Exception e)
            {
                return Result.Failed(e.Message);
            }

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            Task.WaitAll(stdoutTask, stderrTask);
            proc.WaitForExit();

            return new Result()
            {
                IsSuccess = proc.ExitCode == 0,
                StdOut = stdoutTask.Result,
                StdErr = stderrTask.Result,
            };
        }

        protected async Task<Result> ReadToEndAsync()
        {
            return await ReadToEndAndKillOnCancelAsync().ConfigureAwait(false);
        }

        protected async Task<Result> ReadToEndAndKillOnCancelAsync()
        {
            using var proc = new Process();
            proc.StartInfo = CreateGitStartInfo(true);

            var captured = new CapturedProcess() { Process = proc };
            var capturedLock = new object();
            CancellationTokenRegistration registration = default;
            try
            {
                proc.Start();

                if (CancellationToken.CanBeCanceled)
                {
                    registration = CancellationToken.Register(() =>
                    {
                        lock (capturedLock)
                        {
                            if (captured is { Process: { HasExited: false } })
                                Native.OS.TerminateProcess(captured.Process);
                        }
                    });
                }
            }
            catch (Exception e)
            {
                return Result.Failed(e.Message);
            }

            try
            {
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(CancellationToken);
                var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken);
                var waitForExitTask = proc.WaitForExitAsync(CancellationToken);
                await Task.WhenAll(stdoutTask, stderrTask, waitForExitTask).ConfigureAwait(false);

                return new Result
                {
                    IsSuccess = proc.ExitCode == 0,
                    StdOut = await stdoutTask.ConfigureAwait(false),
                    StdErr = await stderrTask.ConfigureAwait(false),
                };
            }
            catch (OperationCanceledException)
            {
                return Result.Failed("Command canceled.");
            }
            finally
            {
                registration.Dispose();

                lock (capturedLock)
                {
                    captured.Process = null;
                }
            }
        }

        protected ProcessStartInfo CreateGitStartInfo(bool redirect)
        {
            var useSetSid = CancellationToken.CanBeCanceled && Native.OS.SupportSetSid();
            var selfExecFile = Environment.ProcessPath;
            var builder = new StringBuilder(2048);

            if (useSetSid)
                builder.Append(Native.OS.GitExecutable.Quoted()).Append(' ');

            builder
                .Append("--no-pager -c core.quotepath=off -c credential.helper=")
                .Append(Native.OS.CredentialHelper)
                .Append(' ');

            switch (Editor)
            {
                case EditorType.CoreEditor:
                    builder.Append($"""-c core.editor="\"{selfExecFile}\" --core-editor" """);
                    break;
                case EditorType.RebaseEditor:
                    builder.Append($"""-c core.editor="\"{selfExecFile}\" --rebase-message-editor" -c sequence.editor="\"{selfExecFile}\" --rebase-todo-editor" -c rebase.abbreviateCommands=true """);
                    break;
                default:
                    builder.Append("-c core.editor=true ");
                    break;
            }

            builder.Append(Args);

            var start = new ProcessStartInfo();
            start.FileName = useSetSid ? Native.OS.GetSetSidExecutable() : Native.OS.GitExecutable;
            start.Arguments = builder.ToString();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;

            if (redirect)
            {
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                start.StandardOutputEncoding = Encoding.UTF8;
                start.StandardErrorEncoding = Encoding.UTF8;
            }

            // Force using this app as SSH askpass program
            start.Environment.Add("SSH_ASKPASS", selfExecFile); // Can not use parameter here, because it invoked by SSH with `exec`
            start.Environment.Add("SSH_ASKPASS_REQUIRE", "prefer");
            start.Environment.Add("SOURCEGIT_LAUNCH_AS_ASKPASS", "TRUE");
            if (!OperatingSystem.IsLinux())
                start.Environment.Add("DISPLAY", "required");

            // If an SSH private key was provided, sets the environment.
            if (!start.Environment.ContainsKey("GIT_SSH_COMMAND") && !string.IsNullOrEmpty(SSHKey))
                start.Environment.Add("GIT_SSH_COMMAND", $"ssh -i '{SSHKey}' -o AddKeysToAgent=yes");

            // Keep Git output deterministic and parseable without losing UTF-8 filenames on Unix.
            if (!OperatingSystem.IsWindows())
            {
                start.Environment["LANG"] = "C.UTF-8";
                start.Environment["LC_ALL"] = "C.UTF-8";
            }

            // Working directory
            if (!string.IsNullOrEmpty(WorkingDirectory))
                start.WorkingDirectory = WorkingDirectory;

            return start;
        }

        protected void RaiseException(string error)
        {
            Models.Notification.Send(Context, error, true);
        }

        private void HandleOutput(string line, List<string> errs)
        {
            if (line == null)
                return;

            Log?.AppendLine(line);
            try
            {
                OnOutputLine?.Invoke(line);
            }
            catch
            {
                // Output observers are best-effort and should never break the command.
            }

            // Lines to hide in error message.
            if (line.Length > 0)
            {
                if (line.StartsWith("remote: Enumerating objects:", StringComparison.Ordinal) ||
                    line.StartsWith("remote: Counting objects:", StringComparison.Ordinal) ||
                    line.StartsWith("remote: Compressing objects:", StringComparison.Ordinal) ||
                    line.StartsWith("Filtering content:", StringComparison.Ordinal) ||
                    line.StartsWith("hint:", StringComparison.Ordinal))
                    return;

                if (REG_PROGRESS().IsMatch(line))
                    return;
            }

            // stdout and stderr callbacks can run concurrently.
            lock (errs)
                errs.Add(line);
        }

        private class CapturedProcess
        {
            public Process Process { get; set; } = null;
        }

        [GeneratedRegex(@"\d+%")]
        private static partial Regex REG_PROGRESS();
    }
}

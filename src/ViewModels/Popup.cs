using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class Popup : ObservableValidator, Models.ICommandLogReceiver
    {
        public bool CanTerminate
        {
            get => _canTerminate;
            protected set
            {
                if (OperatingSystem.IsWindows() || Native.OS.SupportSetSid())
                    SetProperty(ref _canTerminate, value);
            }
        }

        public bool InProgress
        {
            get => _inProgress;
            set
            {
                if (SetProperty(ref _inProgress, value))
                    OnPropertyChanged(nameof(IsContentInteractive));
            }
        }

        public string ProgressDescription
        {
            get => _progressDescription;
            set => SetProperty(ref _progressDescription, value);
        }

        public CommandLog ActiveLog => _log;

        [UnconditionalSuppressMessage("AssemblyLoadTrimming", "IL2026:RequiresUnreferencedCode")]
        public bool Check()
        {
            if (HasErrors)
                return false;
            ValidateAllProperties();
            return !HasErrors;
        }

        public void OnReceiveCommandLog(string data)
        {
            var lines = data?.Split(['\r', '\n'], System.StringSplitOptions.RemoveEmptyEntries);
            if (lines is { Length: > 0 })
                ProgressDescription = lines[^1].Trim();
        }

        public void OnResetCommandLog(string content)
        {
            var lines = content?.Split(['\r', '\n'], System.StringSplitOptions.RemoveEmptyEntries);
            if (lines is { Length: > 0 })
                ProgressDescription = lines[^1];
        }

        public void Cleanup()
        {
            _log?.Unsubscribe(this);
        }

        public virtual bool CanStartDirectly()
        {
            return true;
        }

        public virtual bool ShowOptions => true;
        public virtual bool ShowCheckoutActions => false;
        public virtual bool ShowCheckoutSubmoduleAction => false;
        public virtual double PopupWidth => 512;
        public virtual bool AllowCancelWhenRunning => false;
        public virtual bool AllowContentInteractionWhenRunning => false;
        public bool IsContentInteractive => !_inProgress || AllowContentInteractionWhenRunning;

        public virtual Task<bool> Sure()
        {
            return Task.FromResult(false);
        }

        public virtual Task<bool> SureWithSubmodules() => Sure();

        public virtual void Terminate()
        {
        }

        protected void Use(CommandLog log)
        {
            _log?.Unsubscribe(this);
            _log = log;
            _log.Subscribe(this);
            if (CanTerminate && !log.CanCancel)
                log.SetCancelAction(Terminate);
            OnPropertyChanged(nameof(ActiveLog));
        }

        private bool _canTerminate = false;
        private bool _inProgress = false;
        private string _progressDescription = string.Empty;
        private CommandLog _log = null;
    }
}

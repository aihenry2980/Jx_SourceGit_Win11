using System;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class CreateBranch : CheckoutPopup
    {
        public override double PopupWidth => 720;
        public override bool ShowCheckoutActions => CheckoutAfterCreated && !_repo.IsBare;

        [Required(ErrorMessage = "Branch name is required!")]
        [CustomValidation(typeof(CreateBranch), nameof(ValidateBranchName))]
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value, true);
        }

        public object BasedOn
        {
            get;
        }

        public bool HasLocalChanges
        {
            get => _repo.LocalChangesCount > 0;
        }

        public Models.DealWithLocalChanges DealWithLocalChanges
        {
            get;
            set;
        }

        public bool CheckoutAfterCreated
        {
            get => _forceCheckout || _repo.UIStates.CheckoutBranchOnCreateBranch;
            set
            {
                if (_forceCheckout)
                    return;
                if (_repo.UIStates.CheckoutBranchOnCreateBranch != value)
                {
                    _repo.UIStates.CheckoutBranchOnCreateBranch = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ShowCheckoutActions));
                    OnPropertyChanged(nameof(ShowCheckoutSubmoduleAction));
                    UpdateOverrideTip();
                }
            }
        }

        public bool IsBareRepository
        {
            get => _repo.IsBare;
        }

        public string OverrideTip
        {
            get => _overrideTip;
            private set => SetProperty(ref _overrideTip, value);
        }

        public bool AllowOverwrite
        {
            get => _allowOverwrite;
            set
            {
                if (SetProperty(ref _allowOverwrite, value))
                    ValidateProperty(_name, nameof(Name));
            }
        }

        public CreateBranch(Repository repo, Models.Branch branch, bool forceCheckout = false) : base(repo)
        {
            _repo = repo;
            _forceCheckout = forceCheckout;
            _baseOnRevision = branch.Head;
            _committerDate = branch.CommitterDate;
            _head = branch.Head;

            if (!branch.IsLocal)
                Name = branch.Name;

            BasedOn = branch;
            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;
            UpdateOverrideTip();
        }

        public CreateBranch(Repository repo, Models.Commit commit) : base(repo)
        {
            _repo = repo;
            _baseOnRevision = commit.SHA;
            _committerDate = commit.CommitterTime;
            _head = commit.SHA;

            BasedOn = commit;
            Name = GuessLocalBranchNameFromCommitRemoteDecorators(commit);
            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;
            UpdateOverrideTip();
        }

        public CreateBranch(Repository repo, Models.Tag tag) : base(repo)
        {
            _repo = repo;
            _baseOnRevision = tag.SHA;
            _committerDate = tag.CreatorDate;
            _head = tag.SHA;

            BasedOn = tag;
            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;
            UpdateOverrideTip();
        }

        private readonly bool _forceCheckout;

        public static ValidationResult ValidateBranchName(string name, ValidationContext ctx)
        {
            if (ctx.ObjectInstance is CreateBranch creator)
            {
                if (!Models.RefName.IsValidBranchName(name))
                    return new ValidationResult("Bad branch name format!");

                if (!creator._allowOverwrite)
                {
                    foreach (var b in creator._repo.Branches)
                    {
                        if (b.FriendlyName.Equals(name, StringComparison.Ordinal))
                            return new ValidationResult("A branch with same name already exists!");
                    }
                }

                return ValidationResult.Success;
            }

            return new ValidationResult("Missing runtime context to create branch!");
        }

        protected override async Task<bool> CheckoutAsync(bool updateSubmodules)
        {
            using var lockWatcher = _repo.LockWatcher();

            var log = _repo.CreateLog($"Create Branch '{_name}'");
            Use(log);

            if (CheckoutAfterCreated)
            {
                if (_repo.CurrentBranch is { IsDetachedHead: true } && !_repo.CurrentBranch.Head.Equals(_baseOnRevision, StringComparison.Ordinal))
                {
                    var refs = await new Commands.QueryRefsContainsCommit(_repo.FullPath, _repo.CurrentBranch.Head).GetResultAsync();
                    if (refs.Count == 0)
                    {
                        var msg = App.Text("Checkout.WarnLostCommits");
                        var shouldContinue = await App.AskConfirmAsync(msg);
                        if (!shouldContinue)
                            return true;
                    }
                }
            }

            Models.Branch created = new()
            {
                Name = _name,
                FullName = $"refs/heads/{_name}",
                CommitterDate = _committerDate,
                Head = _head,
                IsLocal = true,
            };

            bool succ;
            var submodulesUpdated = true;
            var localChangesRestored = true;
            if (CheckoutAfterCreated && !_repo.IsBare)
            {
                var needPopStash = false;
                if (DealWithLocalChanges == Models.DealWithLocalChanges.DoNothing)
                {
                    succ = await new Commands.Checkout(_repo.FullPath, false)
                        .Use(log)
                        .BranchAsync(_name, _baseOnRevision, false, _allowOverwrite);
                }
                else if (DealWithLocalChanges == Models.DealWithLocalChanges.StashAndReapply)
                {
                    var changes = await new Commands.CountLocalChanges(_repo.FullPath, false).GetResultAsync();
                    if (changes > 0)
                    {
                        succ = await new Commands.Stash(_repo.FullPath)
                            .Use(log)
                            .PushAsync("CREATE_BRANCH_AUTO_STASH", false);
                        if (!succ)
                        {
                            log.Complete();
                            _repo.MarkWorkingCopyDirtyManually();
                            return false;
                        }

                        needPopStash = true;
                    }

                    succ = await new Commands.Checkout(_repo.FullPath, false)
                        .Use(log)
                        .BranchAsync(_name, _baseOnRevision, false, _allowOverwrite);
                }
                else
                {
                    succ = await new Commands.Checkout(_repo.FullPath, false)
                        .Use(log)
                        .BranchAsync(_name, _baseOnRevision, true, _allowOverwrite);
                }

                if (succ)
                {
                    submodulesUpdated = await UpdateSubmodulesAfterCheckoutAsync(_repo, log, updateSubmodules);

                    if (needPopStash)
                        localChangesRestored = await new Commands.Stash(_repo.FullPath)
                            .Use(log)
                            .PopAsync("stash@{0}");
                }
            }
            else
            {
                succ = await new Commands.Branch(_repo.FullPath, _name)
                    .Use(log)
                    .CreateAsync(_baseOnRevision, _allowOverwrite);
            }

            if (succ)
            {
                if (BasedOn is Models.Branch { IsLocal: false } basedOn && _name.Equals(basedOn.Name, StringComparison.Ordinal))
                {
                    await new Commands.Branch(_repo.FullPath, _name)
                        .Use(log)
                        .SetUpstreamAsync(basedOn);

                    created.Upstream = basedOn.FullName;
                }
                else
                {
                    created.Upstream = string.Empty;
                }

                _repo.RefreshAfterCreateBranch(created, CheckoutAfterCreated);
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }

            log.Complete(succ && submodulesUpdated && localChangesRestored);
            return true;
        }

        private void UpdateOverrideTip()
        {
            OverrideTip = CheckoutAfterCreated ? "-B in `git checkout`" : "-f in `git branch`";
        }

        private readonly Repository _repo = null;
        private readonly string _baseOnRevision = null;
        private readonly ulong _committerDate = 0;
        private readonly string _head = string.Empty;
        private string _name = null;
        private string _overrideTip = "-B";
        private bool _allowOverwrite = false;

        private string GuessLocalBranchNameFromCommitRemoteDecorators(Models.Commit commit)
        {
            if (commit == null)
                return null;

            if (commit.Decorators != null)
            {
                foreach (var decorator in commit.Decorators)
                {
                    if (decorator.Type != Models.DecoratorType.RemoteBranchHead || string.IsNullOrWhiteSpace(decorator.Name))
                        continue;

                    var remoteFriendlyName = decorator.Name.Trim();
                    foreach (var branch in _repo.Branches)
                    {
                        if (!branch.IsLocal &&
                            branch.FriendlyName.Equals(remoteFriendlyName, StringComparison.Ordinal) &&
                            !string.IsNullOrWhiteSpace(branch.Name))
                        {
                            return branch.Name;
                        }
                    }

                    var split = remoteFriendlyName.IndexOf('/');
                    if (split >= 0 && split < remoteFriendlyName.Length - 1)
                        return remoteFriendlyName.Substring(split + 1);

                    return remoteFriendlyName;
                }
            }

            // No remote branch points to this commit: fallback to short SHA.
            var baseName = commit.SHA;
            if (string.IsNullOrWhiteSpace(baseName))
                return null;

            baseName = baseName.Trim();
            if (baseName.Length > 10)
                baseName = baseName.Substring(0, 10);

            if (!IsBranchNameUsed(baseName))
                return baseName;

            for (var i = 2; i <= 1000; i++)
            {
                var candidate = $"{baseName}-{i}";
                if (!IsBranchNameUsed(candidate))
                    return candidate;
            }

            return baseName;
        }

        private bool IsBranchNameUsed(string name)
        {
            foreach (var branch in _repo.Branches)
            {
                if (branch.IsLocal)
                {
                    if (branch.Name.Equals(name, StringComparison.Ordinal))
                        return true;
                }
            }

            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class PresetBranchFilterDraft : ObservableObject
    {
        public string ExactNames
        {
            get => _exactNames;
            set
            {
                if (SetProperty(ref _exactNames, value ?? string.Empty))
                {
                    NotifyChanges();
                    Apply(false);
                }
            }
        }

        public string ContainsPatterns
        {
            get => _containsPatterns;
            set
            {
                if (SetProperty(ref _containsPatterns, value ?? string.Empty))
                {
                    NotifyChanges();
                    Apply(false);
                }
            }
        }

        public string ExcludeNames
        {
            get => _excludeNames;
            set
            {
                if (SetProperty(ref _excludeNames, value ?? string.Empty))
                {
                    NotifyChanges();
                    Apply(false);
                }
            }
        }

        public string ExactInput
        {
            get => _exactInput;
            set
            {
                if (SetProperty(ref _exactInput, value ?? string.Empty))
                    NotifyChanges();
            }
        }

        public string ContainsInput
        {
            get => _containsInput;
            set
            {
                if (SetProperty(ref _containsInput, value ?? string.Empty))
                    NotifyChanges();
            }
        }

        public string ExcludeInput
        {
            get => _excludeInput;
            set
            {
                if (SetProperty(ref _excludeInput, value ?? string.Empty))
                    NotifyChanges();
            }
        }

        public bool HasChanges => ExactNames != _repo.PresetBranchExactNames ||
            ContainsPatterns != _repo.PresetBranchContainsPatterns || ExcludeNames != _repo.PresetBranchExcludeNames ||
            !string.IsNullOrWhiteSpace(ExactInput) || !string.IsNullOrWhiteSpace(ContainsInput) || !string.IsNullOrWhiteSpace(ExcludeInput);

        public PresetBranchFilterDraft(Repository repo)
        {
            _repo = repo;
            Reset();
        }

        public IReadOnlyList<Models.BranchFilterPreset> Presets => _repo.Settings?.BranchFilterPresets ?? [];

        public Models.BranchFilterPreset FindPreset(string name) =>
            Presets.FirstOrDefault(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        public string MatchingPresetName => HasChanges ? null : Presets.FirstOrDefault(p =>
            p.ExactNames == ExactNames && p.ContainsPatterns == ContainsPatterns && p.ExcludeNames == ExcludeNames)?.Name;

        public void SavePreset(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (HasChanges)
                Apply();
            var previous = FindPreset(name);
            var preset = new Models.BranchFilterPreset(name.Trim(), ExactNames, ContainsPatterns, ExcludeNames);
            _repo.Settings.BranchFilterPresets = Presets.Where(p => p != previous).Append(preset)
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            PresetsChanged();
        }

        public void DeletePreset(Models.BranchFilterPreset preset)
        {
            _repo.Settings.BranchFilterPresets = Presets.Where(p => p != preset).ToList();
            PresetsChanged();
        }

        private void PresetsChanged()
        {
            _repo.Settings.Save();
            OnPropertyChanged(nameof(Presets));
            OnPropertyChanged(nameof(MatchingPresetName));
        }

        public void LoadPreset(Models.BranchFilterPreset preset)
        {
            if (!Presets.Contains(preset))
                return;

            // Replace all rules together so an intermediate combination is never applied.
            _synchronizing = true;
            try
            {
                ExactInput = ContainsInput = ExcludeInput = string.Empty;
                ExactNames = preset.ExactNames;
                ContainsPatterns = preset.ContainsPatterns;
                ExcludeNames = preset.ExcludeNames;
            }
            finally { _synchronizing = false; }
            Apply();
        }

        public void Reset()
        {
            Reset(true);
        }

        private void Reset(bool clearInputs)
        {
            _synchronizing = true;
            try
            {
                _appliedExact = _repo.PresetBranchExactNames;
                _appliedContains = _repo.PresetBranchContainsPatterns;
                _appliedExclude = _repo.PresetBranchExcludeNames;
                ExactNames = _appliedExact;
                ContainsPatterns = _appliedContains;
                ExcludeNames = _appliedExclude;
                if (clearInputs)
                    ExactInput = ContainsInput = ExcludeInput = string.Empty;
            }
            finally { _synchronizing = false; }
            NotifyChanges();
        }

        public void Apply()
        {
            Apply(true);
        }

        private void Apply(bool includeInputs)
        {
            if (_applying || _synchronizing)
                return;

            _applying = true;
            try
            {
                // Confirmed items apply immediately without consuming unfinished text
                // in this field or any of the other rule inputs.
                _repo.PresetBranchExactNames = includeInputs ? AppendInput(ExactNames, ExactInput) : ExactNames;
                _repo.PresetBranchContainsPatterns = includeInputs ? AppendInput(ContainsPatterns, ContainsInput) : ContainsPatterns;
                _repo.PresetBranchExcludeNames = includeInputs ? AppendInput(ExcludeNames, ExcludeInput) : ExcludeNames;
                _repo.ApplyPresetBranchFilter();
                Reset(includeInputs);
            }
            finally { _applying = false; }
        }

        public void SynchronizeAppliedRules()
        {
            if (_applying || _synchronizing)
                return;

            // Preserve pending edits when another entry point adds a branch to the active filter.
            _synchronizing = true;
            try
            {
                ExactNames = Rebase(ExactNames, _appliedExact, _repo.PresetBranchExactNames);
                ContainsPatterns = Rebase(ContainsPatterns, _appliedContains, _repo.PresetBranchContainsPatterns);
                ExcludeNames = Rebase(ExcludeNames, _appliedExclude, _repo.PresetBranchExcludeNames);
                _appliedExact = _repo.PresetBranchExactNames;
                _appliedContains = _repo.PresetBranchContainsPatterns;
                _appliedExclude = _repo.PresetBranchExcludeNames;
            }
            finally { _synchronizing = false; }
            NotifyChanges();
        }

        private static string Rebase(string draft, string previous, string current)
        {
            if (previous == current)
                return draft;
            if (draft == previous)
                return current;

            var oldRules = SplitRules(previous);
            var newRules = SplitRules(current);
            return string.Join('\n', SplitRules(draft).Except(oldRules.Except(newRules, StringComparer.Ordinal), StringComparer.Ordinal)
                .Concat(newRules.Except(oldRules, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal));
        }

        private static string[] SplitRules(string rules) => (rules ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private static string AppendInput(string rules, string input) => string.Join('\n', SplitRules(rules)
            .Concat((input ?? string.Empty).Split(['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal));

        private void NotifyChanges()
        {
            OnPropertyChanged(nameof(HasChanges));
            OnPropertyChanged(nameof(MatchingPresetName));
        }

        private readonly Repository _repo;
        private string _exactNames = string.Empty;
        private string _containsPatterns = string.Empty;
        private string _excludeNames = string.Empty;
        private string _exactInput = string.Empty;
        private string _containsInput = string.Empty;
        private string _excludeInput = string.Empty;
        private string _appliedExact;
        private string _appliedContains;
        private string _appliedExclude;
        private bool _applying;
        private bool _synchronizing;
    }
}

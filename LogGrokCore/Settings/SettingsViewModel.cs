using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using LogGrokCore.Bootstrap;
using LogGrokCore.Colors.Configuration;
using LogGrokCore.Correlation;

namespace LogGrokCore.Settings
{
    // One row of the section menu: the title with the muted description under it.
    public sealed record SettingsSection(string Title, string Description);

    // The view model of the settings window. The sections, the themes, the line colors,
    // and the page of the correlation rules with the loaded rules.
    public class SettingsViewModel : ViewModelBase
    {
        private bool _correlationEnabled;
        private bool _correlationAutoRun;
        private string _rulesFolder;
        private int _selectedSectionIndex;
        private string _selectedTheme;
        private IReadOnlyList<CorrelationRuleItem> _correlationRules = Array.Empty<CorrelationRuleItem>();
        private IReadOnlyList<string> _ruleSetErrors = Array.Empty<string>();
        private string _loadedRulesSummary = string.Empty;
        private IReadOnlyList<ColorRuleItem> _colorRules = Array.Empty<ColorRuleItem>();
        private bool _isEditing;
        private bool _isNewRule;
        private string _formTitle = string.Empty;
        private string _editPattern = string.Empty;
        private string _editForegroundColor = string.Empty;
        private string _editBackgroundColor = string.Empty;
        private string _editDarkForegroundColor = string.Empty;
        private string _editDarkBackgroundColor = string.Empty;
        private string _ruleError = string.Empty;
        private int _editIndex;

        public SettingsViewModel()
        {
            var settings = ApplicationSettings.Instance();
            _correlationEnabled = settings.CorrelationSettings.Enabled;
            _correlationAutoRun = settings.CorrelationSettings.AutoRun;
            _rulesFolder = settings.CorrelationSettings.RulesFolder;
            _selectedTheme = App.ResolvedTheme.Name;

            Themes = App.Themes.Keys.ToArray();
            RebuildColorRules();

            BrowseRulesFolderCommand = new DelegateCommand(() => RulesFolderBrowseRequested?.Invoke());
            UseDefaultRulesFolderCommand = new DelegateCommand(() => RulesFolder = string.Empty);
            ReloadRulesCommand = new DelegateCommand(LoadRules);
            AddRuleCommand = new DelegateCommand(StartAddRule);
            EditRuleCommand = DelegateCommand.Create<ColorRuleItem>(StartEditRule);
            DeleteRuleCommand = DelegateCommand.Create<ColorRuleItem>(DeleteRule);
            ToggleRuleEnabledCommand = DelegateCommand.Create<ColorRuleItem>(ToggleRuleEnabled);
            SaveRuleCommand = new DelegateCommand(SaveRule);
            CancelEditCommand = new DelegateCommand(CancelEdit);
            ShowEditor = ShowEditorWindow;
            LoadRules();
        }

        public IReadOnlyList<SettingsSection> Sections { get; } = new[]
        {
            new SettingsSection("Appearance", "Theme and line colors"),
            new SettingsSection("Correlation rules", "Auto-run, the folder, and the active rules"),
        };

        public IReadOnlyList<string> Themes { get; }

        public IReadOnlyList<ColorRuleItem> ColorRules
        {
            get => _colorRules;
            private set => SetAndRaiseIfChanged(ref _colorRules, value);
        }

        // The state of the editor form of the line color rules.
        public bool IsEditing
        {
            get => _isEditing;
            private set => SetAndRaiseIfChanged(ref _isEditing, value);
        }

        public bool IsNewRule
        {
            get => _isNewRule;
            private set => SetAndRaiseIfChanged(ref _isNewRule, value);
        }

        public string FormTitle
        {
            get => _formTitle;
            private set => SetAndRaiseIfChanged(ref _formTitle, value);
        }

        public string EditPattern
        {
            get => _editPattern;
            set => SetAndRaiseIfChanged(ref _editPattern, value ?? string.Empty);
        }

        public string EditForegroundColor
        {
            get => _editForegroundColor;
            set => SetAndRaiseIfChanged(ref _editForegroundColor, value ?? string.Empty);
        }

        public string EditBackgroundColor
        {
            get => _editBackgroundColor;
            set => SetAndRaiseIfChanged(ref _editBackgroundColor, value ?? string.Empty);
        }

        public string EditDarkForegroundColor
        {
            get => _editDarkForegroundColor;
            set => SetAndRaiseIfChanged(ref _editDarkForegroundColor, value ?? string.Empty);
        }

        public string EditDarkBackgroundColor
        {
            get => _editDarkBackgroundColor;
            set => SetAndRaiseIfChanged(ref _editDarkBackgroundColor, value ?? string.Empty);
        }

        // The error of the last save: empty when the form has no error.
        public string RuleError
        {
            get => _ruleError;
            private set => SetAndRaiseIfChanged(ref _ruleError, value);
        }

        public int SelectedSectionIndex
        {
            get => _selectedSectionIndex;
            set => SetAndRaiseIfChanged(ref _selectedSectionIndex, value);
        }

        public string SelectedTheme
        {
            get => _selectedTheme;
            set
            {
                if (string.Equals(_selectedTheme, value, StringComparison.Ordinal)) return;
                _selectedTheme = value;
                InvokePropertyChanged();
                ThemeChangeRequested?.Invoke(value);
            }
        }

        public bool CorrelationEnabled
        {
            get => _correlationEnabled;
            set
            {
                if (_correlationEnabled == value) return;
                _correlationEnabled = value;
                InvokePropertyChanged();
                PersistCorrelation();
            }
        }

        // Run the correlation rules after a log loads: the visibility of the button
        // Run rules in the document view follows this switch.
        public bool CorrelationAutoRun
        {
            get => _correlationAutoRun;
            set
            {
                if (_correlationAutoRun == value) return;
                _correlationAutoRun = value;
                InvokePropertyChanged();
                PersistCorrelation(autoRun: value);
            }
        }

        public string RulesFolder
        {
            get => _rulesFolder;
            set
            {
                value ??= string.Empty;
                if (string.Equals(_rulesFolder, value, StringComparison.Ordinal)) return;
                _rulesFolder = value;
                InvokePropertyChanged();
                InvokePropertyChanged(nameof(EffectiveRulesFolder));
                PersistCorrelation();
                LoadRules();
            }
        }

        // One row per correlation rule of the rule set, in the order of the set.
        public IReadOnlyList<CorrelationRuleItem> CorrelationRules
        {
            get => _correlationRules;
            private set => SetAndRaiseIfChanged(ref _correlationRules, value);
        }

        // For example: "10 rules loaded, 1 inactive."
        public string LoadedRulesSummary
        {
            get => _loadedRulesSummary;
            private set => SetAndRaiseIfChanged(ref _loadedRulesSummary, value);
        }

        // The error lines of the last load of the rule set.
        public IReadOnlyList<string> RuleSetErrors
        {
            get => _ruleSetErrors;
            private set => SetAndRaiseIfChanged(ref _ruleSetErrors, value);
        }

        // The folder that the correlator reads: the user folder, or the default folder
        // of the home directory when the user folder is empty.
        public string EffectiveRulesFolder =>
            string.IsNullOrEmpty(_rulesFolder)
                ? HomeDirectoryPathProvider.GetDirectoryFullPath("rules")
                : _rulesFolder;

        public DelegateCommand BrowseRulesFolderCommand { get; }

        public DelegateCommand UseDefaultRulesFolderCommand { get; }

        public DelegateCommand ReloadRulesCommand { get; }

        public DelegateCommand AddRuleCommand { get; }

        public DelegateCommand EditRuleCommand { get; }

        public DelegateCommand DeleteRuleCommand { get; }

        public DelegateCommand ToggleRuleEnabledCommand { get; }

        public DelegateCommand SaveRuleCommand { get; }

        public DelegateCommand CancelEditCommand { get; }

        // Opens the editor window and returns true when the window was shown.
        // The tests replace this factory: they run the commands without a window.
        public Func<bool>? ShowEditor { get; set; }

        // The view does not apply the theme: the main window owns that code.
        public event Action<string>? ThemeChangeRequested;

        public event Action? CorrelationSettingsSaved;

        public event Action? RulesFolderBrowseRequested;

        public void SetRulesFolder(string folder)
        {
            RulesFolder = folder;
        }

        // Every change of the correlation settings persists at once: the window has no save button.
        // The disabled rules go to the writer only when the caller passes them:
        // the writer keeps the stored block otherwise. The AutoRun line behaves the same way.
        private void PersistCorrelation(IReadOnlyList<string>? disabledRules = null, bool? autoRun = null)
        {
            ApplicationSettings.Instance().PersistCorrelationSettings(CorrelationEnabled, RulesFolder, disabledRules, autoRun);
            CorrelationSettingsSaved?.Invoke();
        }

        // Loads the correlation rules of the rules folder: the page and the run of the
        // correlator use the same call, so they see the same rules.
        private void LoadRules()
        {
            var ruleSet = RuleSetLoader.Load(RulesFolder, out _);
            var disabledRules = ApplicationSettings.Instance().CorrelationSettings.DisabledRules;

            var oldRules = _correlationRules;
            CorrelationRules = ruleSet.CorrelationRules
                .Select(rule => new CorrelationRuleItem(
                    rule.Title ?? rule.Key,
                    rule.Level ?? string.Empty,
                    rule.Name ?? string.Empty,
                    rule.Key,
                    isActive: !disabledRules.Contains(rule.Key)))
                .ToArray();

            foreach (var ruleItem in oldRules)
                ruleItem.IsActiveChanged -= OnRuleItemIsActiveChanged;
            foreach (var ruleItem in _correlationRules)
                ruleItem.IsActiveChanged += OnRuleItemIsActiveChanged;

            RuleSetErrors = ruleSet.Errors.ToArray();
            UpdateLoadedRulesSummary();
        }

        // A check box change updates the disabled rules of the settings and persists at once.
        private void OnRuleItemIsActiveChanged(CorrelationRuleItem ruleItem)
        {
            var correlationSettings = ApplicationSettings.Instance().CorrelationSettings;
            var disabledRules = new List<string>(correlationSettings.DisabledRules);
            if (ruleItem.IsActive)
            {
                disabledRules.Remove(ruleItem.Key);
            }
            else if (!disabledRules.Contains(ruleItem.Key))
            {
                disabledRules.Add(ruleItem.Key);
            }

            correlationSettings.DisabledRules = disabledRules.ToArray();
            UpdateLoadedRulesSummary();
            PersistCorrelation(correlationSettings.DisabledRules);
        }

        // Opens the form for a new rule. The dark colors stay empty: the dark theme
        // derives a readable color from the light colors when they are empty.
        private void StartAddRule()
        {
            _editIndex = -1;
            IsNewRule = true;
            FormTitle = "New rule";
            EditPattern = string.Empty;
            EditForegroundColor = string.Empty;
            EditBackgroundColor = string.Empty;
            EditDarkForegroundColor = string.Empty;
            EditDarkBackgroundColor = string.Empty;
            RuleError = string.Empty;
            IsEditing = true;
            ShowEditor?.Invoke();
        }

        // Opens the form with the values of the row.
        private void StartEditRule(ColorRuleItem ruleItem)
        {
            _editIndex = ruleItem.Index;
            IsNewRule = false;
            FormTitle = "Edit rule";
            EditPattern = ruleItem.RegexString;
            EditForegroundColor = ruleItem.ForegroundColor;
            EditBackgroundColor = ruleItem.BackgroundColor;
            EditDarkForegroundColor = ruleItem.DarkForegroundColor;
            EditDarkBackgroundColor = ruleItem.DarkBackgroundColor;
            RuleError = string.Empty;
            IsEditing = true;
            ShowEditor?.Invoke();
        }

        // The default factory of ShowEditor: the modal editor window, owned by the
        // settings window. A window needs a WPF application and an
        // STA thread; without them the factory does nothing.
        private bool ShowEditorWindow()
        {
            if (Application.Current is null || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                return false;
            var owner = Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(window => window is SettingsWindow);
            var editor = new ColorRuleEditWindow(this) { Owner = owner };
            editor.ShowDialog();
            return true;
        }

        private void CancelEdit()
        {
            IsEditing = false;
            RuleError = string.Empty;
        }

        private void SaveRule()
        {
            RuleError = string.Empty;

            if (!IsValidRegex(EditPattern))
            {
                RuleError = "The pattern is not a valid regular expression.";
                return;
            }

            if (!IsValidColor(EditForegroundColor) || !IsValidColor(EditBackgroundColor)
                || !IsValidColor(EditDarkForegroundColor) || !IsValidColor(EditDarkBackgroundColor))
            {
                RuleError = "One of the colors is not a valid color string.";
                return;
            }

            var rules = new List<ColorRule>(ApplicationSettings.Instance().ColorSettings.Rules);
            var newRule = new ColorRule
            {
                RegexString = EditPattern,
                ForegroundColor = EditForegroundColor,
                BackgroundColor = EditBackgroundColor,
                DarkForegroundColor = EditDarkForegroundColor,
                DarkBackgroundColor = EditDarkBackgroundColor,
                // The editor form has no field for the flag: an edit keeps the state of the rule.
                Enabled = !IsNewRule && rules[_editIndex].Enabled
            };
            if (IsNewRule)
                rules.Add(newRule);
            else
                rules[_editIndex] = newRule;

            ApplyRules(rules);
        }

        private void DeleteRule(ColorRuleItem ruleItem)
        {
            var rules = new List<ColorRule>(ApplicationSettings.Instance().ColorSettings.Rules);
            rules.RemoveAt(ruleItem.Index);
            ApplyRules(rules);
        }

        // A check box change rebuilds the rule with the opposite flag and applies everything at once.
        private void ToggleRuleEnabled(ColorRuleItem ruleItem)
        {
            var rules = new List<ColorRule>(ApplicationSettings.Instance().ColorSettings.Rules);
            var oldRule = rules[ruleItem.Index];
            rules[ruleItem.Index] = new ColorRule
            {
                RegexString = oldRule.RegexString,
                ForegroundColor = oldRule.ForegroundColor,
                BackgroundColor = oldRule.BackgroundColor,
                DarkForegroundColor = oldRule.DarkForegroundColor,
                DarkBackgroundColor = oldRule.DarkBackgroundColor,
                Enabled = !ruleItem.Enabled
            };
            ApplyRules(rules);
        }

        // Writes the rules to the settings file, applies them to the open documents,
        // and closes the form. Nothing changes when the write fails.
        private void ApplyRules(IReadOnlyList<ColorRule> rules)
        {
            var settings = ApplicationSettings.Instance();
            if (!settings.PersistColorRules(rules))
            {
                RuleError = "Cannot write the rules to the settings file.";
                return;
            }

            settings.ColorSettings.Rules = rules.ToArray();
            Colors.ColorSettings.NotifyThemeRulesChanged();
            RebuildColorRules();
            IsEditing = false;
            RuleError = string.Empty;
        }

        // One row per rule of the settings, in the order of the settings.
        private void RebuildColorRules()
        {
            ColorRules = ApplicationSettings.Instance().ColorSettings.Rules
                .Select((rule, index) => new ColorRuleItem(
                    index,
                    rule.Enabled,
                    rule.RegexString,
                    rule.ForegroundColor,
                    rule.BackgroundColor,
                    rule.DarkForegroundColor,
                    rule.DarkBackgroundColor))
                .ToArray();
        }

        private static bool IsValidRegex(string pattern)
        {
            try
            {
                new Regex(pattern);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool IsValidColor(string color)
        {
            if (color.Length == 0)
                return true;

            try
            {
                ColorConverter.ConvertFromString(color);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private void UpdateLoadedRulesSummary()
        {
            var count = _correlationRules.Count;
            var inactive = _correlationRules.Count(ruleItem => !ruleItem.IsActive);
            var rulesWord = count == 1 ? "rule" : "rules";
            LoadedRulesSummary = inactive == 0
                ? $"{count} {rulesWord} loaded."
                : $"{count} {rulesWord} loaded, {inactive} inactive.";
        }
    }
}

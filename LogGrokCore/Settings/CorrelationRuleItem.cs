using System;
using LogGrokCore;

namespace LogGrokCore.Settings
{
    // One row of the loaded rules card: the check box with the title, the level,
    // and the name of a correlation rule.
    public class CorrelationRuleItem : ViewModelBase
    {
        private bool _isActive;

        public CorrelationRuleItem(string title, string level, string name, string key, bool isActive)
        {
            Title = title;
            Level = level;
            Name = name;
            Key = key;
            _isActive = isActive;
        }

        public string Title { get; }

        public string Level { get; }

        public string Name { get; }

        // The key that the DisabledRules block of the settings file stores.
        public string Key { get; }

        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive == value) return;
                _isActive = value;
                InvokePropertyChanged();
                IsActiveChanged?.Invoke(this);
            }
        }

        // The view model of the page listens to this event: it updates the disabled
        // rules and persists the settings.
        public event Action<CorrelationRuleItem>? IsActiveChanged;
    }
}

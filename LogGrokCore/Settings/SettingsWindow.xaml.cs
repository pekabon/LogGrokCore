using System;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace LogGrokCore.Settings
{
    // The window of the settings. The view model comes from the constructor.
    // The implicit template in Styles/SettingsViewTemplate.xaml draws the view model.
    public partial class SettingsWindow
    {
        private readonly SettingsViewModel _viewModel;

        public SettingsWindow(SettingsViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = viewModel;
            viewModel.RulesFolderBrowseRequested += OnRulesFolderBrowseRequested;
        }

        // The Escape key closes the window.
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Close();
            base.OnPreviewKeyDown(e);
        }

        private void OnRulesFolderBrowseRequested()
        {
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog(this) == true)
            {
                _viewModel.SetRulesFolder(dialog.FolderName);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.RulesFolderBrowseRequested -= OnRulesFolderBrowseRequested;
            base.OnClosed(e);
        }
    }
}

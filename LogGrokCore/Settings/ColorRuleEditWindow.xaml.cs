using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace LogGrokCore.Settings
{
    // The modal window of the line color rule editor. The view model owns the
    // form state; the window closes when the view model leaves the edit mode.
    public partial class ColorRuleEditWindow : Window
    {
        private readonly SettingsViewModel _viewModel;

        public ColorRuleEditWindow(SettingsViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = viewModel;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        // The Escape key cancels the edit: the command leaves the edit mode,
        // and the change of IsEditing closes the window.
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                _viewModel.CancelEditCommand.Execute(null);
            base.OnPreviewKeyDown(e);
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsEditing) && !_viewModel.IsEditing)
                Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            base.OnClosed(e);
        }
    }
}

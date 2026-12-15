using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using LogGrokCore.Colors;

namespace LogGrokCore.Controls.ListControls
{
    public class ItemActivatedEventArgs : RoutedEventArgs
    {
        public ItemActivatedEventArgs(RoutedEvent routedEvent, object source, object itemContent) : base(routedEvent, source)
        {
            ItemContent = itemContent;

        }
        public object ItemContent { get; init; }
    }
    
    public class BaseLogListViewItem : ListViewItem
    {
        private readonly ItemsControl _itemsControl;

        private Brush? _overrideForeground;

        private Brush? _overrideBackground;

        private bool _isSubscribedToThemeRulesChanged;

        public BaseLogListViewItem(ItemsControl itemsControl)
        {
            _itemsControl = itemsControl;
            _itemsControl.Items.CurrentChanged += (_, _) =>
            {
                UpdateIsCurrentProperty();
            };
            SubscribeToThemeRulesChanged();
            // A virtualized container re-attaches later: subscribe and unsubscribe on each cycle.
            Loaded += (_, _) => SubscribeToThemeRulesChanged();
            Unloaded += (_, _) =>
            {
                if (!_isSubscribedToThemeRulesChanged) return;
                ColorSettings.ThemeRulesChanged -= OnThemeRulesChanged;
                _isSubscribedToThemeRulesChanged = false;
            };
        }

        // A theme toggle raises ThemeRulesChanged. The item re-resolves its rules and re-applies
        // the brushes through the same path that the content change uses.
        private void OnThemeRulesChanged(object? sender, EventArgs e)
        {
            var colorSettings = ColorSettings.GetColorSettings(this);
            if (colorSettings == null) return;
            colorSettings.ReResolve(ColorSettings.GetResolvedThemeName());
            ApplyColorRule(colorSettings);
        }

        private void SubscribeToThemeRulesChanged()
        {
            if (_isSubscribedToThemeRulesChanged) return;
            ColorSettings.ThemeRulesChanged += OnThemeRulesChanged;
            _isSubscribedToThemeRulesChanged = true;
        }

        public static readonly DependencyProperty OnItemActivatedCommandProperty = DependencyProperty.RegisterAttached(
            "OnItemActivatedCommand", typeof(ICommand), typeof(BaseLogListViewItem), new PropertyMetadata(default(ICommand), OnItemActivatedCommandChanged));

        public static readonly DependencyProperty IsSubscribedToItemActivatedEventProperty = DependencyProperty.RegisterAttached(
            "IsSubscribedToItemActivatedEvent", typeof(bool), typeof(BaseLogListViewItem), new PropertyMetadata(false));

        public static void SetIsSubscribedToItemActivatedEvent(DependencyObject element, bool value)
        {
            element.SetValue(IsSubscribedToItemActivatedEventProperty, value);
        }

        public static bool GetIsSubscribedToItemActivatedEvent(DependencyObject element)
        {
            return (bool)element.GetValue(IsSubscribedToItemActivatedEventProperty);
        }
        
        private static void OnItemActivatedCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (GetIsSubscribedToItemActivatedEvent(d)) return;
            if (d is not UIElement uiElement) return;
            uiElement.AddHandler(ItemActivatedEvent, new RoutedEventHandler((sender, args) =>
            {
                var command = GetOnItemActivatedCommand(d);
                if (command == null)
                    return;
                if (args is not ItemActivatedEventArgs itemActivatedEventArgs) throw new InvalidOperationException();
                var itemContent = itemActivatedEventArgs.ItemContent;
                if (command.CanExecute(itemContent))
                    command.Execute(itemContent);
            }));
            SetIsSubscribedToItemActivatedEvent(d, true);
        }

        public static void SetOnItemActivatedCommand(DependencyObject element, ICommand value)
        {
            element.SetValue(OnItemActivatedCommandProperty, value);
        }

        public static ICommand? GetOnItemActivatedCommand(DependencyObject element)
        {
            return element.GetValue(OnItemActivatedCommandProperty) as ICommand;
        }
        
        public static readonly RoutedEvent ItemActivatedEvent = 
            EventManager.RegisterRoutedEvent(nameof(ItemActivated), RoutingStrategy.Bubble, 
                typeof(RoutedEventHandler), typeof(BaseLogListViewItem));
        
        public event RoutedEventHandler ItemActivated
        {
            add => AddHandler(ItemActivatedEvent, value);
            remove => RemoveHandler(ItemActivatedEvent, value);
        }

        public static readonly DependencyProperty IsCurrentItemProperty = DependencyProperty.Register(
            "IsCurrentItem", typeof(bool), typeof(BaseLogListViewItem), 
            new PropertyMetadata(false));

        public bool IsCurrentItem
        {
            get => (bool) GetValue(IsCurrentItemProperty);
            set
            {
                var oldValue = IsCurrentItem;
                SetValue(IsCurrentItemProperty, value);
                if (value && value != oldValue)
                {
                    RaiseEvent(new ItemActivatedEventArgs(ItemActivatedEvent, this, Content));
                }
            }
        }

        // Theme default of a row that no color rule colors. The active palette dictionary owns the key.
        private const string LogRowForegroundKey = "LogRowForeground";

        private static Brush DefaultForegroundBrush =>
            Application.Current?.TryFindResource(LogRowForegroundKey) as Brush
            ?? SystemColors.ControlTextBrush;

        private new static readonly DependencyProperty ForegroundProperty =
            TextElement.ForegroundProperty.AddOwner(typeof(BaseLogListViewItem),
                new FrameworkPropertyMetadata(DefaultForegroundBrush,
                    FrameworkPropertyMetadataOptions.None,
                    (_, _) => { },
                    CoerceForegroundProperty));
        
        private new static readonly DependencyProperty BackgroundProperty = 
            Panel.BackgroundProperty.AddOwner(typeof(BaseLogListViewItem), 
                new FrameworkPropertyMetadata(Panel.BackgroundProperty.DefaultMetadata.DefaultValue, 
                    FrameworkPropertyMetadataOptions.None,
                    (_, _) => { },
                    CoerceBackgroundProperty));

        private static object CoerceBackgroundProperty(DependencyObject d, object baseValue)
        {
            return (d as BaseLogListViewItem)?._overrideBackground ?? baseValue;
        }

        private static object CoerceForegroundProperty(DependencyObject d, object baseValue)
        {
            return (d as BaseLogListViewItem)?._overrideForeground ?? baseValue;
        }

        protected override void OnContentChanged(object oldContent, object? newContent)
        {
            base.OnContentChanged(oldContent, newContent);
            UpdateIsCurrentProperty();
            var colorSettings = ColorSettings.GetColorSettings(this);
            if (oldContent == newContent || colorSettings == null) return;
            ApplyColorRule(colorSettings);
        }

        private void ApplyColorRule(ColorSettings colorSettings)
        {
            var text = Content?.ToString();
            if (text == null) return;
            ColorSettings.ColorRule? rule = null;
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var i = 0; i < colorSettings.Rules.Count; i++)
            {
                var colorSettingsRule = colorSettings.Rules[i];
                if (!colorSettingsRule.IsMatch(text)) continue;
                rule = colorSettingsRule;
                break;
            }

            _overrideForeground = rule?.Foreground ?? DefaultForegroundBrush;
            _overrideBackground = rule?.Background;
            CoerceValue(ForegroundProperty);
            CoerceValue(BackgroundProperty);
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            if (IsCurrentItem)
                RaiseEvent(new ItemActivatedEventArgs(ItemActivatedEvent, this, Content));
            base.OnPreviewMouseDown(e);
        }

        private void UpdateIsCurrentProperty()
        {
            IsCurrentItem = Content.Equals(_itemsControl.Items.CurrentItem);
        }
    }
}
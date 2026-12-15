using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LogGrokCore.Controls.FilterPopup
{
    public static class ItemsFilteringBehavior
    {
        private static readonly DependencyProperty FilterDelayTimerProperty = DependencyProperty.RegisterAttached(
            "FilterDelayTimer", typeof(DispatcherTimer), typeof(ItemsFilteringBehavior),
            new PropertyMetadata(default(DispatcherTimer)));

        public static readonly DependencyProperty TextFilterProperty = DependencyProperty.RegisterAttached(
            "TextFilter", typeof(string), typeof(ItemsFilteringBehavior), 
            new PropertyMetadata(null, TextFilterChanged));

        public static void SetTextFilter(ItemsControl element, string? value)
        {
            element.SetValue(TextFilterProperty, value);
        }

        public static string? GetTextFilter(ItemsControl element)
        {
            return (string) element.GetValue(TextFilterProperty);
        }

        public static readonly DependencyProperty FilteredPropertyProperty = DependencyProperty.RegisterAttached(
            "FilteredProperty", typeof(string), typeof(ItemsFilteringBehavior), 
            new PropertyMetadata(default(string)));

        public static void SetFilteredProperty(ItemsControl control, string value)
        {
            control.SetValue(FilteredPropertyProperty, value);
        }

        public static string GetFilteredProperty(ItemsControl control)
        {
            return (string) control.GetValue(FilteredPropertyProperty);
        }

        private static Type? GetEnumerableInterface(Type type)
        {
            return type.GetInterfaces()
                .Concat(type.Yield())
                .FirstOrDefault(
                    o => o.IsGenericType 
                         && o.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        }
        
        private static Type? GetEnumerationType(Type type)
        {
            return GetEnumerableInterface(type)?.GetGenericArguments().First();            
        }
        
       private static void TextFilterChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
        {
            var itemsControl = (ItemsControl)dependencyObject;
            var timer = GetOrCreateFilterDelayTimer(itemsControl);
            timer.Stop();
            timer.Start();
        }

        private static DispatcherTimer GetOrCreateFilterDelayTimer(ItemsControl itemsControl)
        {
            if (itemsControl.GetValue(FilterDelayTimerProperty) is DispatcherTimer timer)
                return timer;

            timer = new DispatcherTimer(DispatcherPriority.Background, itemsControl.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            timer.Tick += (_, _) => ApplyTextFilter(itemsControl);
            itemsControl.SetValue(FilterDelayTimerProperty, timer);
            return timer;
        }

        private static void ApplyTextFilter(ItemsControl itemsControl)
        {
            ((DispatcherTimer)itemsControl.GetValue(FilterDelayTimerProperty)).Stop();

            var items = itemsControl.ItemsSource switch
            {
                ICollectionView itemsSource => itemsSource.SourceCollection,
                { } itemsSource => itemsSource
            };

            if (items == null) return;

            var filteredPropertyName = GetFilteredProperty(itemsControl);
            var filteredProperty = GetEnumerationType(items.GetType())?.GetProperty(filteredPropertyName);
            if (filteredProperty == null) return;

            var textFilter = GetTextFilter(itemsControl);

            Task.Run(() =>
            {
                HashSet<object>? matchedItems;
                try
                {
                    matchedItems = GetMatchedItems(items, filteredProperty, textFilter);
                }
                catch (InvalidOperationException)
                {
                    // The source collection is changed during the enumeration. The next text change restarts the filtering.
                    return;
                }

                itemsControl.Dispatcher.BeginInvoke(() =>
                {
                    // A newer text change is on the way: skip the stale result.
                    if (GetTextFilter(itemsControl) != textFilter) return;
                    itemsControl.Items.Filter = CreateItemsFilter(matchedItems);
                    itemsControl.Items.Refresh();
                });
            });
        }

        private static HashSet<object>? GetMatchedItems(object items, PropertyInfo filteredProperty, string? textFilter)
        {
            if (string.IsNullOrWhiteSpace(textFilter) || items is not IEnumerable enumerable)
                return null;

            var matchedItems = new HashSet<object>();
            foreach (var item in enumerable)
            {
                var value = filteredProperty.GetValue(item, null);
                if (value == null) continue;
                if (value.ToString()?.IndexOf(textFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                    matchedItems.Add(item);
            }

            return matchedItems;
        }

        private static Predicate<object>? CreateItemsFilter(HashSet<object>? matchedItems)
        {
            return matchedItems == null ? null : item => matchedItems.Contains(item);
        }
    }
}

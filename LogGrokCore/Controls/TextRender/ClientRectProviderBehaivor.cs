using System;
using System.Collections.Generic;
using System.Windows;
using LogGrokCore.Data;

namespace LogGrokCore.Controls.TextRender;

public static class ClippingRectProviderBehavior
{
    private static readonly Dictionary<DependencyObject, Dictionary<IClippingRectChangesAware, (Rect rect, WeakReference<IClippingRectChangesAware>)>>
        Subscriptions = new();

    public static readonly DependencyProperty ClippingRectProviderProperty = DependencyProperty.RegisterAttached(
        "ClippingRectProvider", typeof(FrameworkElement), typeof(ClippingRectProviderBehavior),
        new FrameworkPropertyMetadata(default(FrameworkElement),
            FrameworkPropertyMetadataOptions.Inherits, ClippingRectProviderChanged));
   
    public static Rect GetClippingRect(FrameworkElement container, FrameworkElement element)
    {
        var elementRect = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        var containerRectInElementCoordinates = new Rect(
            container.TranslatePoint(new Point(0, 0), element),
            container.TranslatePoint(new Point(container.ActualWidth, container.ActualHeight), element));
        containerRectInElementCoordinates.Intersect(elementRect);
        return containerRectInElementCoordinates;
    }

    public static void SetClippingRectProvider(DependencyObject element, FrameworkElement value)
        => element.SetValue(ClippingRectProviderProperty, value);

    public static FrameworkElement? GetClippingRectProvider(DependencyObject element)
        => (FrameworkElement?)element.GetValue(ClippingRectProviderProperty);

    private static void ClippingRectProviderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not (IClippingRectChangesAware targetObject and FrameworkElement targetElement))
        {
            return;
        }

        foreach (var (_, subscriptionsList) in Subscriptions)
        {
            _ = subscriptionsList.Remove(targetObject);
        }

        if (e.NewValue is not FrameworkElement containerElement)
        {
            return;
        }

        if (!Subscriptions.TryGetValue(containerElement, out var subscriptionList))
        {
            subscriptionList = new Dictionary<IClippingRectChangesAware, (Rect, WeakReference<IClippingRectChangesAware>)>();
            containerElement.LayoutUpdated += (_, _) =>
            {
                using var changedRects =
                    new PooledList<(IClippingRectChangesAware, (Rect, WeakReference<IClippingRectChangesAware>))>();
                
                using var toDelete = new PooledList<IClippingRectChangesAware>();

                foreach (var (target, (rect, weakRef)) in subscriptionList)
                {
                    if (!weakRef.TryGetTarget(out var liveTarget))
                    {
                        toDelete.Add(target);
                        continue;
                    }

                    var clippingRect = GetClippingRect(containerElement, (FrameworkElement)liveTarget);
                    if (rect != clippingRect)
                    {
                        changedRects.Add((liveTarget, (clippingRect, weakRef)));
                        liveTarget.OnChildRectChanged(rect);
                    }
                }

                foreach (var target in toDelete)
                {
                    _ = subscriptionList.Remove(target);
                }

                foreach (var (target, value) in changedRects)
                {
                    subscriptionList[target] = value;
                }
            };
            Subscriptions[containerElement] = subscriptionList;
        }

        var clippingRect = GetClippingRect(containerElement, targetElement);  
        subscriptionList[targetObject] =
            (clippingRect,
                new WeakReference<IClippingRectChangesAware>(targetObject));
        targetObject.OnChildRectChanged(clippingRect);
    }
}
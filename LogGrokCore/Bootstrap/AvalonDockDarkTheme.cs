using System;
using AvalonDock.Themes;

namespace LogGrokCore.Bootstrap
{
    public sealed class AvalonDockDarkTheme : Theme
    {
        public override Uri GetResourceUri()
        {
            return new Uri("/LogGrokCore;component/Styles/AvalonDockDark.xaml", UriKind.Relative);
        }
    }
}

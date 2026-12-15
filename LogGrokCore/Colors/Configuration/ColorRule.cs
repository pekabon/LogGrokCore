namespace LogGrokCore.Colors.Configuration
{
    public class ColorRule
    {
        // A rule with Enabled false keeps its colors in the file but does not color lines.
        public bool Enabled { get; set; } = true;

        public string ForegroundColor { get; set; } = string.Empty;
        public string BackgroundColor { get; set; } = string.Empty;

        // The dark theme uses these colors when they are set. An empty string keeps the base color.
        public string DarkForegroundColor { get; set; } = string.Empty;
        public string DarkBackgroundColor { get; set; } = string.Empty;

        public string RegexString { get; set; } = string.Empty;
    }
}
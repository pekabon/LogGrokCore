namespace LogGrokCore.Settings
{
    // One line of the line colors section of the settings window.
    // The index is the position of the rule in the settings: the edit and delete commands use it.
    public sealed record ColorRuleItem(
        int Index,
        bool Enabled,
        string RegexString,
        string ForegroundColor,
        string BackgroundColor,
        string DarkForegroundColor,
        string DarkBackgroundColor);
}

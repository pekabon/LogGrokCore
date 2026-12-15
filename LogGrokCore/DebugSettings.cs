namespace LogGrokCore
{
    public class DebugSettings
    {
        public bool EnableCrashDumps { get; set; } = false;
        public int MaxDumpsCount { get; set; } = 10;
        public bool LogFirstChanceExceptions { get; set; } = false;
    }
}
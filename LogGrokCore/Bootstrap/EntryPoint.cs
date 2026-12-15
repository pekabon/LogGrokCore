using System;
using System.Diagnostics;
using System.IO;
using LogGrokCore.Diagnostics;
using Microsoft.Win32;

namespace LogGrokCore.Bootstrap
{
    static class EntryPoint
    {
        private static string LogGrokErrorReportingKeyPath = $@"SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\{Path.GetFileName(Environment.ProcessPath)}";
        private const string CrashDumpsMarkerFileName = "CrashDumps.enabled";

        internal enum ErrorReportingAction
        {
            None,
            Enable,
            Disable
        }

        [STAThread]
        public static void Main(string[] args)
        {
            var commandLine = CommandLine.Parse(args);

            foreach (var invalidPath in commandLine.InvalidPaths)
                Logger.Get(typeof(EntryPoint).Namespace).Warn($"Invalid path is skipped: {invalidPath}");

            if (commandLine.Command == CommandLine.EnableWerOnly)
            {
                EvaluateIfNeed(EnableErrorReporting, CommandLine.EnableWerOnly, commandLine.Command);
                return;
            }

            if (commandLine.Command == CommandLine.DisableWerOnly)
            {
                EvaluateIfNeed(DisableErrorReporting, CommandLine.DisableWerOnly, commandLine.Command);
                return;
            }

            ConfigureErrorReporting();

            var manager = new SingleInstanceManager();
            manager.Run(commandLine.Files);
        }

        private static void ConfigureErrorReporting()
        {
            ErrorReportingAction action;
            try
            {
                action = ReadErrorReportingAction();
            }
            catch (Exception exception)
            {
                Logger.Get(typeof(EntryPoint).Namespace).Warn($"Crash dumps configuration is skipped: {exception.Message}");
                return;
            }

            switch (action)
            {
                case ErrorReportingAction.Enable:
                    EvaluateIfNeed(EnableErrorReporting, CommandLine.EnableWerOnly, null);
                    break;
                case ErrorReportingAction.Disable:
                    EvaluateIfNeed(DisableErrorReporting, CommandLine.DisableWerOnly, null);
                    break;
            }
        }

        internal static ErrorReportingAction DecideErrorReportingAction(
            bool isCrashDumpsEnabled,
            int maxDumpsCount,
            bool isMarkerFilePresent,
            int? registryDumpCount)
        {
            var effectiveMaxDumpsCount = Math.Max(1, maxDumpsCount);

            if (isCrashDumpsEnabled)
            {
                // A mismatch of the dump count matters only when the dumps are on.
                return registryDumpCount != effectiveMaxDumpsCount
                    ? ErrorReportingAction.Enable
                    : ErrorReportingAction.None;
            }

            // The application turns the dumps off only when it turned them on itself.
            return registryDumpCount != null && isMarkerFilePresent
                ? ErrorReportingAction.Disable
                : ErrorReportingAction.None;
        }

        private static ErrorReportingAction ReadErrorReportingAction()
        {
            var debugSettings = ApplicationSettings.Instance().DebugSettings;
            var isMarkerFilePresent = File.Exists(GetCrashDumpsMarkerFilePath());

            int? registryDumpCount = null;
            using (var key = Registry.LocalMachine.OpenSubKey(LogGrokErrorReportingKeyPath))
            {
                if (key != null)
                    registryDumpCount = (int)key.GetValue("DumpCount", -1);
            }

            return DecideErrorReportingAction(
                debugSettings.EnableCrashDumps,
                debugSettings.MaxDumpsCount,
                isMarkerFilePresent,
                registryDumpCount);
        }

        private static string GetCrashDumpsMarkerFilePath()
        {
            return HomeDirectoryPathProvider.GetDataFileFullPath(CrashDumpsMarkerFileName);
        }

        private static bool IsNeedStopExecution(string? command)
        {
            return command == CommandLine.EnableWerOnly || command == CommandLine.DisableWerOnly;
        }

        private static void EvaluateIfNeed(Action func, string arguemntToEvaluatedProcess, string? currentCommand)
        {
            try
            {
                func();
            }
            catch (UnauthorizedAccessException)
            {
                if (IsNeedStopExecution(currentCommand))
                    return;

                StartElevatedInstanceWithParam(arguemntToEvaluatedProcess);
            }
        }

        private static void EnableErrorReporting()
        {
            using (var key = Registry.LocalMachine.CreateSubKey(LogGrokErrorReportingKeyPath))
            {
                key.SetValue("DumpFolder",
                    HomeDirectoryPathProvider.GetDirectoryFullPath("Dumps"),
                    RegistryValueKind.ExpandString);
                key.SetValue("DumpCount",
                    Math.Max(1, ApplicationSettings.Instance().DebugSettings.MaxDumpsCount),
                    RegistryValueKind.DWord);
                key.SetValue("DumpType", 2, RegistryValueKind.DWord);
            }

            // The marker file remembers that the application turned the dumps on itself.
            File.WriteAllText(GetCrashDumpsMarkerFilePath(), string.Empty);
        }

        private static void DisableErrorReporting()
        {
            Registry.LocalMachine.DeleteSubKey(LogGrokErrorReportingKeyPath);
            File.Delete(GetCrashDumpsMarkerFilePath());
        }

        private static void StartElevatedInstanceWithParam(string argsToInstance)
        {
            var processPath = Environment.ProcessPath;
            if (processPath == null)
                return;

            var info = new ProcessStartInfo(processPath)
            {
                UseShellExecute = true,
                Arguments = argsToInstance,
                Verb = "runas"
            };

            try
            {
                var process = Process.Start(info);
                process?.WaitForExit(30000);
            }
            catch (Exception)
            {
                // ignored
            }
        }
    }
}

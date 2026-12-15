using System;
using System.Collections.Generic;
using System.IO;

namespace LogGrokCore.Bootstrap
{
    public sealed record CommandLineParseResult(
        string? Command,
        string[] Files,
        string[] InvalidPaths);

    public static class CommandLine
    {
        public const string EnableWerOnly = "EnableWerOnly";
        public const string DisableWerOnly = "DisableWerOnly";

        public static CommandLineParseResult Parse(string[] args)
        {
            if (args.Length == 1 && (args[0] == EnableWerOnly || args[0] == DisableWerOnly))
                return new CommandLineParseResult(args[0], Array.Empty<string>(), Array.Empty<string>());

            var files = new List<string>(args.Length);
            var invalidPaths = new List<string>();
            foreach (var arg in args)
            {
                try
                {
                    files.Add(Path.GetFullPath(arg));
                }
                catch (Exception)
                {
                    invalidPaths.Add(arg);
                }
            }

            return new CommandLineParseResult(null, files.ToArray(), invalidPaths.ToArray());
        }
    }
}

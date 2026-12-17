using System;
using System.IO;

namespace CoolRetroTerm
{
    /// <summary>A log in %TEMP%\cool-retro-term.log, for what goes wrong where no one sees it.</summary>
    internal static class Log
    {
        static readonly object gate = new object();
        public static readonly string FilePath = Path.Combine(Path.GetTempPath(), "cool-retro-term.log");
        public static bool Verbose;

        public static void Write(string message)
        {
            try
            {
                lock (gate)
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
            }
            catch { }
        }

        public static void Debug(string message)
        {
            if (Verbose) Write(message);
        }
    }
}

using BepInEx.Logging;

namespace NOVISR.Core
{
    /// <summary>
    /// Thin logging wrapper. Low-volume diagnostics are gated behind the
    /// <c>General.VerboseLogging</c> config entry; lifecycle and error messages
    /// are always written.
    /// </summary>
    internal static class Log
    {
        internal static ManualLogSource Source { get; set; }
        internal static VisrConfig Config { get; set; }

        internal static void Info(string message)
        {
            if (Config != null && Config.VerboseLogging.Value)
                Write(LogLevel.Info, message);
        }

        internal static void Always(string message) => Write(LogLevel.Info, message);
        internal static void Warn(string message) => Write(LogLevel.Warning, message);
        internal static void Error(string message) => Write(LogLevel.Error, message);

        private static void Write(LogLevel level, string message)
        {
            if (Source == null)
                return;

            Source.Log(level, message);
        }
    }
}

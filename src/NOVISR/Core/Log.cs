using BepInEx.Logging;

namespace NOVISR.Core
{
    /// <summary>
    /// Thin logging wrapper. Lifecycle and error messages are always written;
    /// there is no verbose logging switch in the minimal build.
    /// </summary>
    internal static class Log
    {
        internal static ManualLogSource Source { get; set; }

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

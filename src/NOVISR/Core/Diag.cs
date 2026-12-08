#if NOVISR_DEV
using System;

namespace NOVISR.Core
{
    /// <summary>
    /// Build-time switch for the diagnostic surface.
    ///
    /// <para>
    /// The published (Release) build never defines <c>NOVISR_DEV</c>: the <c>99. Debug</c>
    /// configuration group, the mask-debug overlay, the force-unit probe pass and the
    /// on-disk unit dump are not compiled at all. Development builds
    /// (<c>dotnet build -c Debug</c>, or <c>-p:NOVISR_DEV=true</c>) compile the full
    /// diagnostic toolset gated behind <see cref="DebugGate"/>.
    /// </para>
    /// </summary>
    internal static class Diag
    {
#if NOVISR_DEV
        private static VisrConfig Config => Plugin.Settings;

        internal static bool MaskDebug => Config != null && Config.MaskDebug.Value;

        internal static bool MaskAll => Config != null && Config.MaskAll.Value;

        internal static bool ForceUnits => Config != null && Config.ForceUnits.Value;
#else
        // Release: no diagnostic switches exist. Deliberately not const so the compiler
        // does not flag the (never taken) branches as unreachable code.
        internal static readonly bool MaskDebug = false;
        internal static readonly bool MaskAll = false;
        internal static readonly bool ForceUnits = false;
#endif
    }
}
#endif

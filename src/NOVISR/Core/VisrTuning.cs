namespace NOVISR.Core
{
    /// <summary>
    /// Fixed values for the minimal build. These used to be user-facing tuning
    /// entries; the basic overlay now ships with sensible constants so the
    /// configuration surface stays small.
    /// </summary>
    internal static class VisrTuning
    {
        /// <summary>Buildings, units and static props farther than this are not drawn (metres).</summary>
        internal const float MaxTargetDistance = 20000f;

        /// <summary>Targets whose radius/distance is below this are skipped.</summary>
        internal const float MinAngularSize = 0.0012f;

        /// <summary>Static props smaller than this (metres) are ignored.</summary>
        internal const float MinPropSize = 1.5f;

        /// <summary>Linear depth stored for pixels with no opaque geometry.</summary>
        internal const float SkyDepth = 500000f;

        /// <summary>Soft edge of the view-centre limit, in degrees.</summary>
        internal const float CenterLimitFeatherDegrees = 6f;

        /// <summary>Grain update rate; a lower rate than the framerate looks like sensor noise.</summary>
        internal const float NoiseFrameRate = 30f;
    }
}

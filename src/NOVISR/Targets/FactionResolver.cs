using NOVISR.Core;
using UnityEngine;

namespace NOVISR.Targets
{
    /// <summary>Friendly / enemy / neutral resolution for units and their parts.</summary>
    internal static class FactionResolver
    {
        internal static Faction GetLocalFaction()
        {
            try
            {
                if (GameManager.GetLocalHQ(out FactionHQ hq) && hq != null)
                    return hq.faction;
            }
            catch
            {
                // Game state is not ready yet.
            }

            return null;
        }

        internal static VisrCategory Resolve(
            Unit unit,
            Faction localFaction,
            VisrCategory friendly,
            VisrCategory enemy,
            VisrCategory neutral)
        {
            if (unit == null || localFaction == null)
                return neutral;

            FactionHQ hq;
            try
            {
                hq = unit.NetworkHQ;
            }
            catch
            {
                return neutral;
            }

            if (hq == null || hq.faction == null)
                return neutral;

            return hq.faction == localFaction ? friendly : enemy;
        }
    }
}

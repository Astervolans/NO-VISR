using System.Collections.Generic;
using NOVISR.Core;
using UnityEngine;

namespace NOVISR.Targets
{
    /// <summary>Friendly / enemy / neutral resolution for units, airbases and buildings.</summary>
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

        internal static VisrCategory Resolve(Unit unit, Faction localFaction, IReadOnlyList<Airbase> airbases)
        {
            if (unit == null || localFaction == null)
                return VisrCategory.Neutral;

            try
            {
                FactionHQ hq = unit.NetworkHQ;
                if (hq == null && unit is Missile missile && missile.owner != null)
                    hq = missile.owner.NetworkHQ;

                Airbase airbase = null;
                if (hq == null)
                {
                    airbase = unit.GetAirbase() ?? unit.MapAirbase;
                    if (airbase == null)
                        airbase = unit.GetComponentInParent<Airbase>();
                    if (airbase == null)
                        airbase = unit.GetComponentInParent<Hangar>()?.parentAirbase;
                    if (airbase == null && unit is Building building)
                        airbase = FindOwningAirbase(building, airbases);

                    if (airbase != null)
                        hq = airbase.CurrentHQ;
                }

                if (hq == null)
                    hq = unit.MapHQ;

                // Non-faction buildings that do not belong to any airbase are treated
                // as terrain/static world structures rather than independent neutral targets.
                if (hq == null && airbase == null && unit is Building)
                    return VisrCategory.Terrain;

                return ResolveHQ(hq, localFaction);
            }
            catch
            {
                return VisrCategory.Neutral;
            }
        }

        internal static VisrCategory ResolveAirbase(Airbase airbase, Faction localFaction)
        {
            if (airbase == null || localFaction == null)
                return VisrCategory.Neutral;

            try
            {
                return ResolveHQ(airbase.CurrentHQ, localFaction);
            }
            catch
            {
                return VisrCategory.Neutral;
            }
        }

        internal static VisrCategory ResolveHQ(FactionHQ hq, Faction localFaction)
        {
            if (hq == null || hq.faction == null || localFaction == null)
                return VisrCategory.Neutral;

            return hq.faction == localFaction ? VisrCategory.Friendly : VisrCategory.Enemy;
        }

        private static Airbase FindOwningAirbase(Building building, IReadOnlyList<Airbase> airbases)
        {
            if (building == null || airbases == null || airbases.Count == 0)
                return null;

            for (int i = 0; i < airbases.Count; i++)
            {
                Airbase airbase = airbases[i];
                if (airbase != null && airbase.buildings != null && airbase.buildings.Contains(building))
                    return airbase;
            }

            return null;
        }
    }
}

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

        /// <summary>
        /// The local player's faction HQ, which owns the datalink/tracking database.
        /// </summary>
        internal static FactionHQ GetLocalHQ()
        {
            try
            {
                if (GameManager.GetLocalHQ(out FactionHQ hq) && hq != null)
                    return hq;
            }
            catch
            {
                // Game state is not ready yet.
            }

            return null;
        }

        /// <summary>
        /// True when the local faction's datalink currently holds a live contact for the
        /// unit. This is the game's own detection state:
        /// <c>FactionHQ.IsTargetBeingTracked</c> returns false when the unit is absent
        /// from <c>FactionHQ.trackingDatabase</c> or when its last spot is older than the
        /// game's four-second freshness window. Limited mode uses this so VISR can never
        /// reveal more than the aircraft's own sensors and datalink already know.
        /// </summary>
        internal static bool IsDetectedByLocalFaction(Unit unit, FactionHQ localHq)
        {
            if (unit == null || localHq == null)
                return false;

            try
            {
                if (localHq.trackingDatabase == null)
                    return false;

                return localHq.IsTargetBeingTracked(unit);
            }
            catch
            {
                // Fail closed: an unreadable tracking database must not expose targets.
                return false;
            }
        }

        /// <summary>
        /// Resolves the faction channel for a unit, using the caller's channel
        /// set (building or mobile unit). Unresolvable targets fall back to the
        /// neutral channel and still get a solid mask entry, so their silhouette
        /// is never merged into terrain.
        /// </summary>
        internal static VisrCategory Resolve(
            Unit unit,
            Faction localFaction,
            IReadOnlyList<Airbase> airbases,
            VisrCategory friendly,
            VisrCategory enemy,
            VisrCategory neutral)
        {
            if (unit == null || localFaction == null)
                return neutral;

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

                return ResolveHQ(hq, localFaction, friendly, enemy, neutral);
            }
            catch
            {
                return neutral;
            }
        }

        internal static VisrCategory ResolveAirbase(
            Airbase airbase,
            Faction localFaction,
            VisrCategory friendly,
            VisrCategory enemy,
            VisrCategory neutral)
        {
            if (airbase == null || localFaction == null)
                return neutral;

            try
            {
                return ResolveHQ(airbase.CurrentHQ, localFaction, friendly, enemy, neutral);
            }
            catch
            {
                return neutral;
            }
        }

        /// <summary>
        /// Resolves the airbase a building stands on. Kept separate from Resolve so
        /// TargetRegistry can cache the expensive hierarchy/airbase scan.
        /// </summary>
        internal static Airbase FindBuildingAirbase(Building building, IReadOnlyList<Airbase> airbases)
        {
            if (building == null)
                return null;

            try
            {
                Airbase airbase = building.GetAirbase();
                if (airbase == null)
                    airbase = building.MapAirbase;
                if (airbase == null)
                    airbase = building.GetComponentInParent<Airbase>();
                if (airbase == null)
                {
                    Hangar hangar = building.GetComponentInParent<Hangar>();
                    if (hangar != null)
                        airbase = hangar.parentAirbase;
                }
                if (airbase == null)
                    airbase = FindOwningAirbase(building, airbases);

                return airbase;
            }
            catch
            {
                return null;
            }
        }

        internal static VisrCategory ResolveHQ(
            FactionHQ hq,
            Faction localFaction,
            VisrCategory friendly,
            VisrCategory enemy,
            VisrCategory neutral)
        {
            if (hq == null || hq.faction == null || localFaction == null)
                return neutral;

            return hq.faction == localFaction ? friendly : enemy;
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

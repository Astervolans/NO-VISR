using System;

namespace NOVISR.Core
{
    /// <summary>
    /// The single source of truth for "is VISR on". Independent from the game's
    /// night vision: VISR can be toggled on its own, or while NVG is already on.
    /// </summary>
    internal sealed class VisrState
    {
        private bool _active;

        internal bool Active
        {
            get => _active;
            private set
            {
                if (_active == value)
                    return;

                _active = value;
                Changed?.Invoke(value);
            }
        }

        internal event Action<bool> Changed;

        internal void Toggle()
        {
            Active = !Active;
            Log.Always("VISR " + (Active ? "enabled" : "disabled") + ".");
        }

        internal void Set(bool active)
        {
            if (Active == active)
                return;

            Active = active;
            Log.Always("VISR " + (Active ? "enabled" : "disabled") + ".");
        }
    }
}

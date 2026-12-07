using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Player / agent inputs for the boat.
    /// rudder: -1..1, positive = turn to starboard (bow swings right).
    /// sheet:   0..1, 0 = sail hauled in tight, 1 = fully eased.
    /// </summary>
    [Serializable]
    public struct BoatControls
    {
        public float rudder;   // -1..1, positive = turn to starboard
        public float sheet;    // 0..1, 0 = sail hauled in tight, 1 = fully eased

        public BoatControls(float rudder, float sheet)
        {
            this.rudder = rudder;
            this.sheet = sheet;
        }

        /// <summary>Controls used when no control source is attached: rudder centred, sheet half eased.</summary>
        public static BoatControls Neutral
        {
            get { return new BoatControls(0f, 0.5f); }
        }

        /// <summary>Returns a copy with both values clamped to their valid ranges (NaN becomes neutral).</summary>
        public BoatControls Clamped()
        {
            float r = float.IsNaN(rudder) ? 0f : Mathf.Clamp(rudder, -1f, 1f);
            float s = float.IsNaN(sheet) ? 0.5f : Mathf.Clamp01(sheet);
            return new BoatControls(r, s);
        }

        public override string ToString()
        {
            return string.Format("(rudder {0:F2}, sheet {1:F2})", rudder, sheet);
        }
    }

    public interface IBoatControlSource
    {
        BoatControls GetControls();
    }
}

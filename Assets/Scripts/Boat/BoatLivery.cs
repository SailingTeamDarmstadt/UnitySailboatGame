using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>Paint scheme of a boat, so racers can be told apart on the water and on the minimap.</summary>
    [Serializable]
    public class BoatLivery
    {
        public Color hull = new Color(0.95f, 0.95f, 0.97f);
        public Color stripe = new Color(0.05f, 0.12f, 0.35f);
        public Color sail = new Color(0.97f, 0.97f, 0.94f);
        /// <summary>Colour used for this boat in the HUD (minimap arrow, name tag); matches the hull so players can tell which arrow is theirs.</summary>
        public Color marker = new Color(0.97f, 0.97f, 1f);

        /// <summary>White hull, navy stripe: the original boat (player 1).</summary>
        public static BoatLivery Classic()
        {
            return new BoatLivery();
        }

        /// <summary>Red hull, white stripe, cream sail (player 2).</summary>
        public static BoatLivery Crimson()
        {
            return new BoatLivery
            {
                hull = new Color(0.72f, 0.10f, 0.10f),
                stripe = new Color(0.95f, 0.95f, 0.95f),
                sail = new Color(0.98f, 0.93f, 0.80f),
                marker = new Color(1f, 0.25f, 0.2f),
            };
        }

        /// <summary>Charcoal hull, orange stripe and sail (the bot).</summary>
        public static BoatLivery Bot()
        {
            return new BoatLivery
            {
                hull = new Color(0.16f, 0.17f, 0.20f),
                stripe = new Color(1f, 0.55f, 0.1f),
                sail = new Color(1f, 0.72f, 0.38f),
                marker = new Color(1f, 0.6f, 0.1f),
            };
        }
    }
}

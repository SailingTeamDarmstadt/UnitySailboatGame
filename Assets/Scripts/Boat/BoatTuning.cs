using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// A set of performance overrides for <see cref="Sailboat"/>. <see cref="Realistic"/> keeps the
    /// default keelboat; <see cref="Arcade"/> is the faster, more forgiving boat used by the race
    /// minigame (more sail, less wave-making drag, lower centre of mass, bigger rudder, and none of
    /// the added mass, Munk moment and keel downwash that make the realistic boat carry its turns).
    /// </summary>
    [Serializable]
    public class BoatTuning
    {
        public float sailArea = 14f;
        public float waveDragCoeff = 0.01f;
        public float frictionCoeff = 0.004f;
        public float centerOfMassHeight = -0.3f;
        public float rudderArea = 0.3f;
        public float yawDamping = 2500f;
        // Manoeuvring hydrodynamics (see Sailboat): the realistic boat carries its turns like a real hull;
        // the arcade boat leaves them out and answers the rudder at once.
        public float addedSwayMass = 1300f;
        public float addedYawInertia = 3000f;
        public float munkFactor = 0.6f;
        public float keelDownwash = 0.25f;
        public float keelStallDeg = 24f;

        public static BoatTuning Realistic()
        {
            return new BoatTuning();
        }

        public static BoatTuning Arcade()
        {
            return new BoatTuning
            {
                // ~9-11 kn reaching, 7-8 kn running in 8 m/s wind (SpeedTest)
                sailArea = 32f,
                waveDragCoeff = 0.001f,
                frictionCoeff = 0.002f,
                centerOfMassHeight = -1.3f,
                rudderArea = 0.5f,
                yawDamping = 2500f,
                addedSwayMass = 0f,
                addedYawInertia = 0f,
                munkFactor = 0f,
                keelDownwash = 0f,
                keelStallDeg = 18f,
            };
        }

        public void Apply(Sailboat boat)
        {
            if (boat == null) return;
            boat.sailArea = sailArea;
            boat.waveDragCoeff = waveDragCoeff;
            boat.frictionCoeff = frictionCoeff;
            boat.centerOfMassOffset = new Vector3(boat.centerOfMassOffset.x, centerOfMassHeight, boat.centerOfMassOffset.z);
            boat.rudderArea = rudderArea;
            boat.yawDamping = yawDamping;
            boat.addedSwayMass = addedSwayMass;
            boat.addedYawInertia = addedYawInertia;
            boat.munkFactor = munkFactor;
            boat.keelDownwash = keelDownwash;
            if (boat.keelProfile != null) boat.keelProfile.stallAngleDeg = keelStallDeg;
            boat.ApplyMassProperties();
        }
    }
}

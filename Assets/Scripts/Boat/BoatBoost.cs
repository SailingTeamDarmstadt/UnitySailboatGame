using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// One-shot speed kick from a power-up: adds speed along the bow at once (capped), and keeps a
    /// short timer the HUD uses to flash "BOOST!".
    /// </summary>
    [RequireComponent(typeof(Sailboat))]
    public class BoatBoost : MonoBehaviour
    {
        public float maxSpeed = 9f;          // m/s (17.5 kn): the kick never takes the boat above this
        public float flashSeconds = 1.5f;

        /// <summary>Seconds left of the HUD flash after the last kick (or other event, see <see cref="Flash"/>).</summary>
        public float FlashRemaining { get; private set; }
        public string FlashText { get; private set; }
        public Color FlashColor { get; private set; }

        Sailboat _boat;

        void Awake()
        {
            _boat = GetComponent<Sailboat>();
        }

        /// <summary>Add up to 'deltaV' m/s along the bow, without exceeding maxSpeed.</summary>
        public void Kick(float deltaV)
        {
            Flash("BOOST!", new Color(0.4f, 0.95f, 1f));
            if (_boat == null || _boat.Body == null || _boat.IsCapsized) return;
            Vector3 f = transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) return;
            float dv = Mathf.Min(deltaV, maxSpeed - Mathf.Max(0f, _boat.SpeedMps));
            if (dv > 0f) _boat.Body.AddForce(f.normalized * dv, ForceMode.VelocityChange);
        }

        /// <summary>Show a short message in this boat's HUD (e.g. "WHALE!").</summary>
        public void Flash(string text, Color color)
        {
            FlashText = text;
            FlashColor = color;
            FlashRemaining = flashSeconds;
        }

        public void Clear()
        {
            FlashRemaining = 0f;
        }

        void FixedUpdate()
        {
            if (FlashRemaining > 0f) FlashRemaining = Mathf.Max(0f, FlashRemaining - Time.fixedDeltaTime);
        }
    }
}

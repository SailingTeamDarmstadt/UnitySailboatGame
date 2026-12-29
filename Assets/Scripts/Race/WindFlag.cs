using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// A flag on a pole: this transform is the pivot at the top of the luff and the cloth hangs along its local +X,
    /// down its -Y. Each frame it turns to fly downwind in the local wind (EnvironmentManager.GetWind, gusts and
    /// patches included), flutters a little (faster in more wind) and droops against the pole in a near calm.
    /// Keyed on SimTime, so a frame at a given time always looks the same.
    /// </summary>
    public class WindFlag : MonoBehaviour
    {
        float _phase;

        /// <summary>A pivot for a flag under parent at localPos (the top of the luff); put the cloth under the pivot.</summary>
        public static Transform Pivot(Transform parent, Vector3 localPos)
        {
            var go = new GameObject("Flag");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.AddComponent<WindFlag>();
            return go.transform;
        }

        void Awake()
        {
            Vector3 p = transform.position;
            _phase = Mathf.Repeat(p.x * 0.37f + p.z * 0.73f + p.y * 1.3f, 100f);
        }

        void LateUpdate()
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            if (env == null) return;
            Vector3 w = env.GetWind(transform.position);
            w.y = 0f;
            float speed = w.magnitude;
            Vector3 down = speed > 0.05f ? w / speed : transform.parent != null ? transform.parent.right : Vector3.right;
            float t = env.SimTime;
            // flutter: a small yaw and twist about the pole, quicker and a little wider as the wind rises
            float f = Mathf.Clamp(speed, 0.5f, 14f);
            float yaw = Mathf.Sin(t * (1.2f + 0.35f * f) + _phase) * (4f + 0.6f * f)
                      + Mathf.Sin(t * (2.9f + 0.5f * f) + 1.7f * _phase) * 2.5f;
            // droop: hangs nearly straight down in a calm, flies out from about 4 m/s
            float droop = Mathf.Lerp(78f, 4f, Mathf.Clamp01(speed / 4f));
            Quaternion fly = Quaternion.LookRotation(Vector3.Cross(down, Vector3.up), Vector3.up);   // local +X downwind
            transform.rotation = fly * Quaternion.Euler(0f, yaw, -droop);
        }
    }
}

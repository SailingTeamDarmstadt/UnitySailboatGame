using UnityEngine;

namespace SailSim
{
    // Third-person chase camera. Follows only the target's heading (yaw), so the
    // horizon stays level while the boat heels. Right mouse drag orbits around the
    // boat, scroll wheel zooms between 5 and 40 m (only while the pointer is over this camera's viewport).
    public class ChaseCamera : MonoBehaviour
    {
        public Transform target;

        private const float DefaultDistance = 12f;   // m behind the boat
        private const float DefaultHeight = 5f;      // m above the boat at default distance
        private const float MinDistance = 5f;
        private const float MaxDistance = 40f;
        private const float MinCameraHeight = 1f;    // m above y = 0
        private const float LookAtHeight = 1.5f;     // m above the target origin
        private const float PositionSmoothTime = 0.3f;
        private const float RotationRate = 6f;       // 1/s, exponential smoothing
        private const float YawRate = 4f;            // 1/s, exponential smoothing
        private const float OrbitDegPerPixel = 0.3f;         // new Input System
        private const float OrbitDegPerLegacyAxisUnit = 3f;  // legacy Input Manager
        private const float ZoomStepMetres = 1.5f;
        private const float SnapDistance = 100f;     // teleports snap instead of smoothing

        private float distance = DefaultDistance;
        private float orbitYaw;      // deg, added to the boat heading
        private float smoothedYaw;   // deg, compass heading of the boat (smoothed)
        private Vector3 velocity;
        private bool initialised;
        private Camera cam;

        private void LateUpdate()
        {
            if (target == null) return;

            HandleInput();

            float dt = Time.deltaTime;

            float targetYaw;
            if (!TryGetHeading(target, out targetYaw)) targetYaw = smoothedYaw;

            if (!initialised) smoothedYaw = targetYaw;
            else smoothedYaw = Mathf.LerpAngle(smoothedYaw, targetYaw, 1f - Mathf.Exp(-YawRate * dt));

            float heightForDistance = distance * (DefaultHeight / DefaultDistance);
            Vector3 back = Quaternion.Euler(0f, smoothedYaw + orbitYaw, 0f) * Vector3.back;
            Vector3 desiredPos = target.position + back * distance + Vector3.up * heightForDistance;
            if (desiredPos.y < MinCameraHeight) desiredPos.y = MinCameraHeight;

            if (!initialised || (desiredPos - transform.position).sqrMagnitude > SnapDistance * SnapDistance)
            {
                transform.position = desiredPos;
                velocity = Vector3.zero;
            }
            else
            {
                transform.position = Vector3.SmoothDamp(transform.position, desiredPos, ref velocity, PositionSmoothTime, Mathf.Infinity, dt);
            }

            Vector3 pos = transform.position;
            if (pos.y < MinCameraHeight)
            {
                pos.y = MinCameraHeight;
                transform.position = pos;
            }

            Vector3 lookAt = target.position + Vector3.up * LookAtHeight;
            Vector3 toLook = lookAt - transform.position;
            if (toLook.sqrMagnitude > 0.0001f)
            {
                // LookRotation with world up keeps the horizon level (no roll).
                Quaternion desiredRot = Quaternion.LookRotation(toLook, Vector3.up);
                if (!initialised) transform.rotation = desiredRot;
                else transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, 1f - Mathf.Exp(-RotationRate * dt));
            }

            initialised = true;
        }

        // Compass heading (0 = +Z, 90 = +X) from the forward vector projected onto the
        // horizontal plane. Ignores roll and pitch.
        private static bool TryGetHeading(Transform t, out float headingDeg)
        {
            Vector3 f = t.forward;
            f.y = 0f;
            if (f.x * f.x + f.z * f.z < 1e-6f)
            {
                headingDeg = 0f;
                return false;
            }
            headingDeg = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            return true;
        }

        private void HandleInput()
        {
            // split screen: only the view under the mouse pointer reacts to orbit / zoom
            if (cam == null) cam = GetComponent<Camera>();
            Vector2 mouse;
            if (cam != null && KeyInput.TryGetMousePosition(out mouse) && !cam.pixelRect.Contains(mouse)) return;

            if (IsOrbitButtonHeld())
            {
                orbitYaw += ReadOrbitDelta();
                orbitYaw = Mathf.Repeat(orbitYaw + 180f, 360f) - 180f;
            }

            float scroll = ReadScrollY();
            if (Mathf.Abs(scroll) > 0.001f)
            {
                // Wheel up (positive) zooms in.
                distance = Mathf.Clamp(distance - Mathf.Sign(scroll) * ZoomStepMetres, MinDistance, MaxDistance);
            }
        }

#if ENABLE_INPUT_SYSTEM
        private static bool IsOrbitButtonHeld()
        {
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            return mouse != null && mouse.rightButton.isPressed;
        }

        private static float ReadOrbitDelta()
        {
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return 0f;
            return mouse.delta.ReadValue().x * OrbitDegPerPixel;
        }

        private static float ReadScrollY()
        {
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return 0f;
            return mouse.scroll.ReadValue().y;
        }
#else
        private static bool IsOrbitButtonHeld()
        {
            return UnityEngine.Input.GetMouseButton(1);
        }

        private static float ReadOrbitDelta()
        {
            return UnityEngine.Input.GetAxis("Mouse X") * OrbitDegPerLegacyAxisUnit;
        }

        private static float ReadScrollY()
        {
            return UnityEngine.Input.mouseScrollDelta.y;
        }
#endif
    }
}

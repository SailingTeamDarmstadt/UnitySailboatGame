using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Rigidbody sailing model. All forces are applied in FixedUpdate:
    ///  - buoyancy from volume samples ("voxels") of the analytic hull, each queried against the water height,
    ///  - mainsail as an aerodynamic foil in the apparent wind, boom swinging to leeward against the sheet limit,
    ///  - keel and rudder as hydrodynamic foils in the water-relative flow,
    ///  - hull resistance (friction + wave making), lateral hull drag, rotational damping, windage.
    ///
    /// Sign conventions (boat-local: +Z forward, +X starboard, +Y up):
    ///  HeelDeg > 0          heeling to starboard (starboard rail down)
    ///  PitchDeg > 0         bow up
    ///  BoomAngleDeg > 0     boom out to starboard
    ///  RudderAngleDeg > 0   rudder deflected so the boat turns to starboard (trailing edge to starboard)
    ///  ApparentWindAngleDeg 0 = from dead ahead, > 0 = wind coming from starboard
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Sailboat : MonoBehaviour
    {
        const float MpsToKnots = 1.943844f;

        [Header("Mass properties")]
        public float mass = 1000f;
        [Tooltip("Centre of mass in boat space. If autoTrim is on, z is added to the computed centre of buoyancy so the boat floats level.")]
        public Vector3 centerOfMassOffset = new Vector3(0f, -0.3f, 0f);
        public bool autoTrim = true;
        [Tooltip("Principal moments of inertia (x = pitch, y = yaw, z = roll), kg m^2.")]
        public Vector3 inertia = new Vector3(2600f, 2400f, 1500f);
        public float bodyLinearDamping = 0.02f;
        public float bodyAngularDamping = 0.1f;

        [Header("Buoyancy")]
        public float waterDensity = 1025f;
        [Tooltip("Vertical damping per m^3 of submerged volume (N s/m per m^3).")]
        public float buoyancyDamping = 9000f;
        [Tooltip("Fraction of the wave orbital velocity seen by hull and foils.")]
        public float orbitalVelocityFactor = 0.75f;
        [Tooltip("Not carried by surface currents (whirlpools); set for boats that ignore course hazards.")]
        public bool ignoreSurfaceCurrents;
        [Range(4, 32)] public int voxelsLength = 14;
        [Range(2, 16)] public int voxelsBeam = 6;
        [Range(2, 16)] public int voxelsHeight = 5;

        [Header("Mainsail")]
        public float airDensity = 1.225f;
        [Tooltip("Effective sail area (main + implied jib), m^2.")]
        public float sailArea = 14f;
        public Vector3 gooseneckLocal = BoatGeometry.Gooseneck;
        public float luffLength = BoatGeometry.LuffLength;
        public float footLength = BoatGeometry.FootLength;
        public FoilProfile sailProfile = new FoilProfile(1.4f, 20f, 15f, 0.06f, 0.10f, 1.0f, 1.5f);
        [Tooltip("Boom angle limit at sheet = 0 (deg).")]
        public float minBoomAngle = 5f;
        [Tooltip("Boom angle limit at sheet = 1 (deg).")]
        public float maxBoomAngle = 85f;
        public float sheetRateDegPerSec = 60f;
        public float boomTimeConstant = 0.3f;
        public float boomMaxRateDegPerSec = 150f;
        [Tooltip("How far by the lee (deg past dead downwind, measured as boom free angle) before the boom gybes.")]
        public float gybeThresholdDeg = 170f;
        [Tooltip("Shift of the sail centre of effort along the boat's z axis (helm balance tuning).")]
        public float sailCeLongitudinalOffset = 0.5f;

        [Header("Keel")]
        public Vector3 keelCenterLocal = new Vector3(0f, -0.8f, BoatGeometry.KeelZ);
        public float keelArea = 0.75f;
        // Stall at 24 deg gives a lift slope of ~3.8 per rad, about right for a fin of aspect ratio ~1.5
        // doubled by the hull above it (the arcade boat keeps the stiffer 18 deg).
        public FoilProfile keelProfile = new FoilProfile(1.0f, 24f, 12f, 0.015f, 0.12f, 0.9f, 1.6f);

        [Header("Rudder")]
        public Vector3 rudderCenterLocal = new Vector3(0f, -0.5f, -3.4f);
        public float rudderArea = 0.3f;
        public FoilProfile rudderProfile = new FoilProfile(1.0f, 20f, 12f, 0.015f, 0.15f, 0.9f, 1.6f);
        public float maxRudderAngle = 35f;
        public float rudderRateDegPerSec = 70f;

        [Header("Hull resistance")]
        public Vector3 hullDragPointLocal = new Vector3(0f, -0.15f, -0.2f);
        public float wettedArea = 8f;
        public float frictionCoeff = 0.004f;
        [Tooltip("Wave-making drag coefficient at Froude number 0.4 (grows with Fn^4).")]
        public float waveDragCoeff = 0.01f;
        public float waterlineLength = 6f;
        public float lateralArea = 1.2f;
        public float lateralDragCoeff = 0.8f;
        public float rollDamping = 1500f;
        public float pitchDamping = 3000f;
        public float yawDamping = 2500f;

        [Header("Manoeuvring hydrodynamics")]
        [Tooltip("Water accelerated with the boat when it moves sideways (kg): canoe body ~820, keel ~500, rudder ~100. " +
                 "Slows how fast leeway builds and so how fast the boat answers the rudder. 0 = off (arcade).")]
        public float addedSwayMass = 1300f;
        [Tooltip("Added mass along the boat (kg), small for a slender hull.")]
        public float addedSurgeMass = 50f;
        [Tooltip("Water turned with the boat when it yaws (kg m^2), added to the yaw inertia. 0 = off.")]
        public float addedYawInertia = 3000f;
        [Tooltip("Munk moment: a hull moving at a drift angle is turned further broadside, " +
                 "N = -k (m_sway - m_surge) u v with the canoe body's sway added mass. Fraction of the potential-flow value; 0 = off.")]
        public float munkFactor = 0.6f;
        [Tooltip("Canoe body's share of addedSwayMass (kg) for the Munk moment (the fins' share is in their lift).")]
        public float hullSwayAddedMass = 820f;
        [Tooltip("Keel downwash at the rudder, rad per unit of keel lift coefficient: the keel turns the flow " +
                 "the rudder sees, taking away part of its angle of attack. 0 = off.")]
        public float keelDownwash = 0.25f;

        [Header("Windage / rig in water")]
        public Vector3 windagePointLocal = new Vector3(0f, 1.2f, 0f);
        public float windageCdA = 1.5f;
        public float rigWaterDragCdA = 1.5f;

        [Header("Misc")]
        public float capsizeHeelDeg = 80f;
        [Tooltip("Safety cap on any single force element (N).")]
        public float maxElementForce = 40000f;

        [Header("Visual pivots (wired by BoatFactory)")]
        public Transform boomPivot;
        public Transform rudderPivot;
        public Transform sailVisual;

        // ---------------------------------------------------------------- public API

        public IBoatControlSource ControlSource { get; set; }

        public Rigidbody Body
        {
            get
            {
                if (rb == null) rb = GetComponent<Rigidbody>();
                return rb;
            }
        }

        public BoatControls CurrentControls { get { return controls; } }

        public float SpeedMps
        {
            get { return Vector3.Dot(Body.linearVelocity, FlatForward(Body.rotation)); }
        }

        public float SpeedKnots { get { return SpeedMps * MpsToKnots; } }

        public float HeadingDeg
        {
            get
            {
                Vector3 f = FlatForward(Body.rotation);
                return Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
            }
        }

        public float HeelDeg
        {
            get
            {
                Quaternion q = Body.rotation;
                Vector3 r = q * Vector3.right;
                Vector3 u = q * Vector3.up;
                return Mathf.Atan2(-r.y, u.y) * Mathf.Rad2Deg;
            }
        }

        public float PitchDeg
        {
            get
            {
                Vector3 f = Body.rotation * Vector3.forward;
                float h = new Vector2(f.x, f.z).magnitude;
                return Mathf.Atan2(f.y, h) * Mathf.Rad2Deg;
            }
        }

        public float BoomAngleDeg { get { return boomAngle; } }
        public float RudderAngleDeg { get { return rudderAngle; } }

        public Vector3 TrueWind
        {
            get
            {
                EnvironmentManager env = EnvironmentManager.Instance;
                return env != null ? env.GetWind(Body.position) : Vector3.zero;
            }
        }

        public float ApparentWindSpeed
        {
            get
            {
                Vector3 aw = TrueWind - Body.linearVelocity;
                aw.y = 0f;
                return aw.magnitude;
            }
        }

        public float ApparentWindAngleDeg
        {
            get
            {
                Vector3 aw = TrueWind - Body.linearVelocity;
                aw.y = 0f;
                if (aw.sqrMagnitude < 1e-6f) return 0f;
                Vector3 from = -aw;
                Vector3 f = FlatForward(Body.rotation);
                Vector3 r = new Vector3(f.z, 0f, -f.x);
                return Mathf.Atan2(Vector3.Dot(from, r), Vector3.Dot(from, f)) * Mathf.Rad2Deg;
            }
        }

        public bool IsCapsized { get { return Mathf.Abs(HeelDeg) > capsizeHeelDeg; } }

        // Extra diagnostics (not part of the fixed contract, handy for HUD / debugging).
        public float SailAngleOfAttackDeg { get { return sailAoA; } }
        public float KeelAngleOfAttackDeg { get { return keelAoA; } }
        public float BoomLimitDeg { get { return boomLimit; } }
        public float SubmergedRatio { get { return submergedRatio; } }
        public Vector3 LastSailForce { get { return lastSailForce; } }
        public Vector3 LastKeelForce { get { return lastKeelForce; } }
        public Vector3 LastRudderForce { get { return lastRudderForce; } }
        public Vector3 LastHullDragForce { get { return lastHullForce; } }

        public void ResetState(Vector3 position, float headingDeg)
        {
            Rigidbody body = Body;
            Quaternion rot = Quaternion.Euler(0f, headingDeg, 0f);
            transform.SetPositionAndRotation(position, rot);
            if (body != null)
            {
                body.position = position;
                body.rotation = rot;
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            controls = BoatControls.Neutral;
            boomAngle = 0f;
            rudderAngle = 0f;
            boomLimit = Mathf.Lerp(minBoomAngle, maxBoomAngle, controls.sheet);
            sailAoA = 0f;
            keelAoA = 0f;
            camberVisual = 0.2f;
            lastSailForce = lastKeelForce = lastRudderForce = lastHullForce = Vector3.zero;
            UpdateVisuals(0f);
            if (ownWake == null) ownWake = GetComponent<BoatWake>();
            if (ownWake != null) ownWake.Clear();
        }

        /// <summary>This boat's own waves, which it does not ride on (its wave drag stands for them).</summary>
        public void SetWake(BoatWake wake) { ownWake = wake; }

        /// <summary>Re-applies mass, centre of mass and inertia to the Rigidbody (call after changing colliders).</summary>
        public void ApplyMassProperties()
        {
            Rigidbody body = Body;
            if (body == null) return;
            BuildVoxels(); // cheap; recalibrates buoyancy for the current mass
            body.mass = Mathf.Max(1f, mass);
            Vector3 com = centerOfMassOffset;
            if (autoTrim) com.z += centreOfBuoyancyZ;
            body.centerOfMass = com;
            // The water turned with the hull adds to its yaw inertia (always immersed, so a constant is close enough).
            body.inertiaTensor = new Vector3(Mathf.Max(1f, inertia.x), Mathf.Max(1f, inertia.y + Mathf.Max(0f, addedYawInertia)),
                                             Mathf.Max(1f, inertia.z));
            body.inertiaTensorRotation = Quaternion.identity;
            body.linearDamping = bodyLinearDamping;
            body.angularDamping = bodyAngularDamping;
            body.maxAngularVelocity = 10f;
            body.useGravity = true;
        }

        // ---------------------------------------------------------------- state

        Rigidbody rb;
        BoatControls controls = BoatControls.Neutral;
        float boomAngle;
        float rudderAngle;
        float boomLimit = 45f;
        float sailAoA;
        float keelAoA;
        float camberVisual = 0.2f;
        float submergedRatio = 1f;
        bool warnedNaN;

        Vector3[] voxelLocal;
        float[] voxelVolume;
        Vector3 voxelSize;
        float designVolume = 1f;
        float centreOfBuoyancyZ;

        Vector3 lastSailForce, lastKeelForce, lastRudderForce, lastHullForce;
        Vector3 hydroAeroForce;            // sum of this step's sail, foil, hull and windage forces
        Vector3 keelLiftDir;
        float keelCl;
        Vector3 lastSailCe;

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            ApplyMassProperties();
            boomLimit = Mathf.Lerp(minBoomAngle, maxBoomAngle, controls.sheet);
        }

        // ---------------------------------------------------------------- buoyancy samples

        void BuildVoxels()
        {
            int nz = Mathf.Max(2, voxelsLength);
            int nx = Mathf.Max(2, voxelsBeam);
            int ny = Mathf.Max(2, voxelsHeight);
            const int sub = 3;

            float zMin = -HullShape.HalfLength, zMax = HullShape.HalfLength;
            float xMin = -HullShape.MaxHalfBeam, xMax = HullShape.MaxHalfBeam;
            float yMin = HullShape.MinY, yMax = HullShape.MaxY;
            float dz = (zMax - zMin) / nz;
            float dx = (xMax - xMin) / nx;
            float dy = (yMax - yMin) / ny;
            voxelSize = new Vector3(dx, dy, dz);
            float cellVol = dx * dy * dz;

            List<Vector3> pos = new List<Vector3>();
            List<float> vol = new List<float>();
            for (int iz = 0; iz < nz; iz++)
            for (int ix = 0; ix < nx; ix++)
            for (int iy = 0; iy < ny; iy++)
            {
                int inside = 0;
                Vector3 sum = Vector3.zero;
                for (int a = 0; a < sub; a++)
                for (int b = 0; b < sub; b++)
                for (int c = 0; c < sub; c++)
                {
                    Vector3 p = new Vector3(
                        xMin + (ix + (a + 0.5f) / sub) * dx,
                        yMin + (iy + (b + 0.5f) / sub) * dy,
                        zMin + (iz + (c + 0.5f) / sub) * dz);
                    if (HullShape.Contains(p)) { inside++; sum += p; }
                }
                if (inside == 0) continue;
                pos.Add(sum / inside);
                vol.Add(cellVol * inside / (float)(sub * sub * sub));
            }

            voxelLocal = pos.ToArray();
            voxelVolume = vol.ToArray();

            // Calibrate so that the boat floats with its origin on the waterline (upright, flat water).
            float v0 = 0f, mz = 0f;
            for (int i = 0; i < voxelLocal.Length; i++)
            {
                float frac = Mathf.Clamp01((0f - voxelLocal[i].y) / dy + 0.5f);
                v0 += voxelVolume[i] * frac;
                mz += voxelVolume[i] * frac * voxelLocal[i].z;
            }
            float needed = Mathf.Max(1f, mass) / Mathf.Max(1f, waterDensity);
            float scale = v0 > 1e-5f ? needed / v0 : 1f;
            for (int i = 0; i < voxelVolume.Length; i++) voxelVolume[i] *= scale;
            designVolume = needed;
            centreOfBuoyancyZ = v0 > 1e-5f ? mz / v0 : 0f;
        }

        // ---------------------------------------------------------------- simulation

        void FixedUpdate()
        {
            if (rb == null || rb.isKinematic) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;
            if (voxelLocal == null) BuildVoxels();

            if (GuardNaN()) return;

            EnvironmentManager env = EnvironmentManager.Instance;
            UpdateControls(dt);
            hydroAeroForce = Vector3.zero;

            Vector3 pos = rb.position;
            Quaternion rot = rb.rotation;
            Quaternion invRot = Quaternion.Inverse(rot);
            Vector3 fwd = rot * Vector3.forward;
            Vector3 up = rot * Vector3.up;
            Vector3 right = rot * Vector3.right;
            float g = Physics.gravity.magnitude;
            float boatMass = rb.mass;
            wakeAt = new Vector2(pos.x, pos.z);
            wakeRise = BoatWake.Rise(pos.x, pos.z, ownWake, out wakeSlope.x, out wakeSlope.y);

            // ---- 1. Buoyancy + heave/roll/pitch damping from submerged samples
            float extent = voxelSize.x * Mathf.Abs(right.y) + voxelSize.y * Mathf.Abs(up.y) + voxelSize.z * Mathf.Abs(fwd.y);
            extent = Mathf.Max(extent, 0.05f);
            float submerged = 0f;
            for (int i = 0; i < voxelLocal.Length; i++)
            {
                Vector3 p = pos + rot * voxelLocal[i];
                float hw = WaterHeight(env, p);
                float frac = Mathf.Clamp01((hw - p.y) / extent + 0.5f);
                if (frac <= 0f) continue;
                float v = voxelVolume[i] * frac;
                submerged += v;
                Vector3 rel = rb.GetPointVelocity(p) - WaterVelocity(env, p);
                float fy = waterDensity * g * v - buoyancyDamping * v * rel.y;
                rb.AddForceAtPosition(new Vector3(0f, fy, 0f), p, ForceMode.Force);
            }
            submergedRatio = submerged / Mathf.Max(1e-4f, designVolume);
            float hullFactor = Mathf.Clamp01(submergedRatio);

            // ---- 2. Mainsail
            Vector3 trueWind = env != null ? env.GetWind(pos) : Vector3.zero;
            Vector3 ceLocal = SailCeLocal();
            Vector3 ce = pos + rot * ceLocal;
            Vector3 aw = trueWind - rb.GetPointVelocity(ce);
            UpdateBoom(invRot * aw, dt);

            ceLocal = SailCeLocal();
            ce = pos + rot * ceLocal;
            lastSailCe = ce;
            float bRad = boomAngle * Mathf.Deg2Rad;
            Vector3 chord = rot * new Vector3(Mathf.Sin(bRad), 0f, -Mathf.Cos(bRad));
            Vector3 sailForce = FoilProfile.ComputeForce(aw, chord, up, sailArea, airDensity, sailProfile, out sailAoA);
            float ceWater = WaterHeight(env, ce);
            float sailExposure = Mathf.Clamp01((ce.y - ceWater) / 1.0f);
            sailForce = Cap(sailForce * sailExposure, maxElementForce);
            lastSailForce = sailForce;
            rb.AddForceAtPosition(sailForce, ce, ForceMode.Force);
            hydroAeroForce += sailForce;

            // Rig dragged through the water when knocked down.
            float rigDepth = ceWater + 0.5f - ce.y;
            if (rigDepth > 0f)
            {
                float k = Mathf.Clamp01(rigDepth / 1.0f);
                Vector3 rel = rb.GetPointVelocity(ce) - WaterVelocity(env, ce);
                Vector3 f = -0.5f * waterDensity * rigWaterDragCdA * k * rel.magnitude * rel;
                f = Cap(f, Mathf.Min(maxElementForce, boatMass * rel.magnitude / dt * 0.3f));
                rb.AddForceAtPosition(f, ce, ForceMode.Force);
                hydroAeroForce += f;
            }

            // ---- 3. Keel
            {
                Vector3 p = pos + rot * keelCenterLocal;
                float hw = WaterHeight(env, p);
                float immersion = Mathf.Clamp01((hw - p.y) / 0.3f);
                Vector3 flow = WaterVelocity(env, p) - rb.GetPointVelocity(p);
                Vector3 f = FoilProfile.ComputeForce(flow, -fwd, up, keelArea, waterDensity, keelProfile, out keelAoA);
                // Lift (the part across the flow) as a coefficient, for the downwash it sends back to the rudder.
                float q = 0.5f * waterDensity * flow.sqrMagnitude * keelArea;
                if (q > 1e-3f)
                {
                    Vector3 flowHat = flow.normalized;
                    Vector3 lift = f - flowHat * Vector3.Dot(f, flowHat);
                    keelLiftDir = lift.normalized;
                    keelCl = lift.magnitude / q * immersion;
                }
                else keelCl = 0f;
                f = Cap(f * immersion, maxElementForce);
                lastKeelForce = f;
                rb.AddForceAtPosition(f, p, ForceMode.Force);
                hydroAeroForce += f;
            }

            // ---- 4. Rudder (trailing edge swings to starboard for positive angle)
            {
                Vector3 p = pos + rot * rudderCenterLocal;
                float hw = WaterHeight(env, p);
                float immersion = Mathf.Clamp01((hw - p.y) / 0.3f);
                float rRad = rudderAngle * Mathf.Deg2Rad;
                Vector3 rudderChord = rot * new Vector3(Mathf.Sin(rRad), 0f, -Mathf.Cos(rRad));
                Vector3 flow = WaterVelocity(env, p) - rb.GetPointVelocity(p);
                // The keel has already turned this water away from its lift: the rudder sits in that downwash.
                if (keelDownwash > 0f && keelCl > 0f)
                    flow -= keelLiftDir * (Mathf.Tan(Mathf.Min(keelDownwash * keelCl, 0.5f)) * flow.magnitude);
                float rudderAoA;
                Vector3 f = FoilProfile.ComputeForce(flow, rudderChord, up, rudderArea, waterDensity, rudderProfile, out rudderAoA);
                f = Cap(f * immersion, maxElementForce);
                lastRudderForce = f;
                rb.AddForceAtPosition(f, p, ForceMode.Force);
                hydroAeroForce += f;
            }

            // ---- 5. Hull resistance (boat axes) + rotational damping
            {
                Vector3 p = pos + rot * hullDragPointLocal;
                Vector3 rel = rb.GetPointVelocity(p) - WaterVelocity(env, p);
                Vector3 vl = invRot * rel;

                float fn = Mathf.Abs(vl.z) / Mathf.Sqrt(Mathf.Max(0.1f, g) * Mathf.Max(0.5f, waterlineLength));
                float fnRatio = Mathf.Min(fn / 0.4f, 1.6f);
                float cTotal = frictionCoeff + waveDragCoeff * fnRatio * fnRatio * fnRatio * fnRatio;
                float fz = -0.5f * waterDensity * wettedArea * cTotal * vl.z * Mathf.Abs(vl.z);
                float fx = -0.5f * waterDensity * lateralArea * lateralDragCoeff * vl.x * Mathf.Abs(vl.x);
                // Never let quadratic drag reverse a velocity component within one step.
                float limZ = boatMass * Mathf.Abs(vl.z) / dt * 0.5f;
                float limX = boatMass * Mathf.Abs(vl.x) / dt * 0.5f;
                fz = Mathf.Clamp(fz, -limZ, limZ);
                fx = Mathf.Clamp(fx, -limX, limX);
                Vector3 f = rot * new Vector3(fx, 0f, fz) * hullFactor;
                f = Cap(f, maxElementForce);
                lastHullForce = f;
                rb.AddForceAtPosition(f, p, ForceMode.Force);
                hydroAeroForce += f;

                Vector3 wl = invRot * rb.angularVelocity;
                Vector3 tl = new Vector3(-pitchDamping * wl.x, -yawDamping * wl.y, -rollDamping * wl.z) * hullFactor;
                rb.AddRelativeTorque(tl, ForceMode.Force);
            }

            // ---- 6. Windage of hull and rig
            {
                Vector3 awc = trueWind - rb.linearVelocity;
                awc.y = 0f;
                Vector3 f = Cap(0.5f * airDensity * windageCdA * awc.magnitude * awc, maxElementForce);
                rb.AddForceAtPosition(f, pos + rot * windagePointLocal, ForceMode.Force);
                hydroAeroForce += f;
            }

            // ---- 7. Added mass in sway and the Munk moment
            ApplyManoeuvringHydrodynamics(env, hullFactor);
        }

        /// <summary>
        /// What a rigid body alone misses when a hull manoeuvres in water (Fossen's added-mass terms,
        /// for sway and yaw only):
        ///   (m + m_v) v' + (m + m_u) u r = Y     sideways: the water moved with the hull slows leeway changes
        ///   N_munk = -k (m_hull_v - m_u) u v     the hull's destabilising moment at a drift angle
        /// u, v: water-relative velocity forward and to starboard, r: yaw rate (+ = to starboard), Y: the
        /// sideways part of the forces applied this step. PhysX integrates m (v' + u r) = Y + Y_add, so
        /// Y_add = -Y m_v/(m + m_v) + m u r (m_v - m_u)/(m + m_v). Proportional to this step's forces, not
        /// to an acceleration, so it stays stable for added masses larger than the boat's. Contact forces
        /// are not included; added yaw inertia is in the inertia tensor (ApplyMassProperties).
        /// </summary>
        void ApplyManoeuvringHydrodynamics(EnvironmentManager env, float hullFactor)
        {
            if (addedSwayMass <= 0f && munkFactor <= 0f) return;
            Vector3 fwd = FlatForward(rb.rotation);
            Vector3 stbd = new Vector3(fwd.z, 0f, -fwd.x);
            Vector3 com = rb.worldCenterOfMass;
            Vector3 rel = rb.linearVelocity - WaterVelocity(env, com);
            float u = Vector3.Dot(rel, fwd), v = Vector3.Dot(rel, stbd);
            float r = rb.angularVelocity.y;
            float m = rb.mass;

            if (addedSwayMass > 0f)
            {
                float mv = addedSwayMass * hullFactor, mu = addedSurgeMass * hullFactor;
                float y = Vector3.Dot(hydroAeroForce, stbd);
                float yAdd = (-y * mv + m * u * r * (mv - mu)) / (m + mv);
                if (!float.IsNaN(yAdd))
                    rb.AddForce(stbd * Mathf.Clamp(yAdd, -maxElementForce, maxElementForce), ForceMode.Force);
            }
            if (munkFactor > 0f)
            {
                float n = -munkFactor * (hullSwayAddedMass - addedSurgeMass) * u * v * hullFactor;
                rb.AddTorque(Vector3.up * Mathf.Clamp(n, -maxElementForce, maxElementForce), ForceMode.Force);
            }
        }

        void UpdateControls(float dt)
        {
            BoatControls c = ControlSource != null ? ControlSource.GetControls() : BoatControls.Neutral;
            controls = c.Clamped();

            float rudderTarget = controls.rudder * maxRudderAngle;
            rudderAngle = Mathf.MoveTowards(rudderAngle, rudderTarget, rudderRateDegPerSec * dt);

            float limitTarget = Mathf.Lerp(minBoomAngle, maxBoomAngle, controls.sheet);
            boomLimit = Mathf.MoveTowards(boomLimit, limitTarget, sheetRateDegPerSec * dt);
        }

        /// <summary>
        /// The boom is free to weathervane in the apparent wind but is held by the sheet at +-boomLimit.
        /// awLocal: apparent wind (air velocity relative to boat) in boat space.
        /// </summary>
        void UpdateBoom(Vector3 awLocal, float dt)
        {
            float target = boomAngle;
            float awF = awLocal.z, awR = awLocal.x;
            if (awF * awF + awR * awR > 0.04f)
            {
                // Angle at which the boom trails straight downwind (positive = starboard).
                float free = Mathf.Atan2(awR, -awF) * Mathf.Rad2Deg;
                // Near dead downwind keep the boom on its current side until clearly by the lee.
                if (Mathf.Abs(boomAngle) > 1f && Mathf.Abs(free) > gybeThresholdDeg &&
                    Mathf.Sign(free) != Mathf.Sign(boomAngle))
                {
                    free = Mathf.Sign(boomAngle) * 180f;
                }
                target = Mathf.Clamp(free, -boomLimit, boomLimit);
            }
            float rate = (target - boomAngle) / Mathf.Max(0.02f, boomTimeConstant);
            rate = Mathf.Clamp(rate, -boomMaxRateDegPerSec, boomMaxRateDegPerSec);
            boomAngle += rate * dt;
            boomAngle = Mathf.Clamp(boomAngle, -boomLimit, boomLimit);
        }

        Vector3 SailCeLocal()
        {
            float bRad = boomAngle * Mathf.Deg2Rad;
            Vector3 boomDir = new Vector3(Mathf.Sin(bRad), 0f, -Mathf.Cos(bRad));
            return gooseneckLocal + Vector3.up * (luffLength / 3f) + boomDir * (footLength / 3f)
                   + new Vector3(0f, 0f, sailCeLongitudinalOffset);
        }

        bool GuardNaN()
        {
            Vector3 v = rb.linearVelocity;
            Vector3 w = rb.angularVelocity;
            Vector3 p = rb.position;
            bool bad = float.IsNaN(v.x + v.y + v.z + w.x + w.y + w.z + p.x + p.y + p.z) ||
                       float.IsInfinity(v.x + v.y + v.z + w.x + w.y + w.z);
            if (!bad && v.sqrMagnitude < 2500f) return false;
            if (!warnedNaN)
            {
                Debug.LogWarning("Sailboat: invalid or runaway state detected, resetting velocities.");
                warnedNaN = true;
            }
            if (float.IsNaN(p.x + p.y + p.z) || float.IsInfinity(p.x + p.y + p.z))
            {
                ResetState(Vector3.zero, 0f);
            }
            else
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            return true;
        }

        // the waves of the other boats under the hull, as a plane through the hull's centre (this step)
        Vector2 wakeAt, wakeSlope;
        BoatWake ownWake;
        float wakeRise;

        float WaterHeight(EnvironmentManager env, Vector3 p)
        {
            float h = wakeRise + wakeSlope.x * (p.x - wakeAt.x) + wakeSlope.y * (p.z - wakeAt.y);
            return env != null ? env.GetWaterHeight(p) + h : h;
        }

        Vector3 WaterVelocity(EnvironmentManager env, Vector3 p)
        {
            if (env == null) return Vector3.zero;
            Vector3 v = env.GetWaterVelocity(p) * orbitalVelocityFactor;
            if (!ignoreSurfaceCurrents) v += env.GetSurfaceCurrent(p);
            return v;
        }

        static Vector3 Cap(Vector3 f, float max)
        {
            if (float.IsNaN(f.x) || float.IsNaN(f.y) || float.IsNaN(f.z)) return Vector3.zero;
            float m = f.magnitude;
            return m > max ? f * (max / m) : f;
        }

        static Vector3 FlatForward(Quaternion rot)
        {
            Vector3 f = rot * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-6f)
            {
                // Bow pointing straight up/down: use the deck-up direction instead.
                f = rot * Vector3.up;
                f.y = 0f;
                if (f.sqrMagnitude < 1e-6f) return Vector3.forward;
            }
            return f.normalized;
        }

        // ---------------------------------------------------------------- visuals

        void LateUpdate()
        {
            UpdateVisuals(Time.deltaTime);
        }

        void UpdateVisuals(float dt)
        {
            if (boomPivot != null) boomPivot.localRotation = Quaternion.Euler(0f, -boomAngle, 0f);
            if (rudderPivot != null) rudderPivot.localRotation = Quaternion.Euler(0f, -rudderAngle, 0f);
            if (sailVisual != null)
            {
                // Camber bulges to the leeward side (sign of AoA); flattens when luffing.
                float fill = Mathf.Clamp01(Mathf.Abs(sailAoA) / 12f);
                float target = (sailAoA < 0f ? -1f : 1f) * Mathf.Lerp(0.15f, 1f, fill);
                camberVisual = dt > 0f ? Mathf.MoveTowards(camberVisual, target, 4f * dt) : target;
                float x = camberVisual;
                if (Mathf.Abs(x) < 0.05f) x = x < 0f ? -0.05f : 0.05f;
                sailVisual.localScale = new Vector3(x, 1f, 1f);
            }
        }

        void OnDrawGizmosSelected()
        {
            if (!Application.isPlaying || rb == null) return;
            const float s = 1f / 500f; // 500 N per metre
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(lastSailCe, lastSailCe + lastSailForce * s);
            Vector3 k = rb.position + rb.rotation * keelCenterLocal;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(k, k + lastKeelForce * s);
            Vector3 r = rb.position + rb.rotation * rudderCenterLocal;
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(r, r + lastRudderForce * s);
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(rb.worldCenterOfMass, 0.1f);
        }
    }
}

using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Craft;
using Assets.Scripts.Levels;
using UnityEngine;

namespace SP2RealAlerts
{
    internal struct PathSample
    {
        public float T;
        public float GroundY;
        public float Clearance;
        public int Lateral;   // -1 left, 0 centreline, +1 right
    }

    /// <summary>
    /// Per-tick snapshot of the local aircraft plus the forward-looking terrain probe.
    /// Everything here works in scene-local coordinates: raycasts against the
    /// floating-origin world would otherwise land in the wrong place.
    /// </summary>
    internal sealed class Probe
    {
        // Water(4) | Terrain(20) | CarrierDeck(23) — identical to
        // LevelBase.GetElevationAboveGroundLevel. Aircraft layers are excluded on
        // purpose so we never measure our own hull, and so traffic is TCAS's job.
        internal const int TerrainMask = (1 << 4) | (1 << 12) | (1 << 20) | (1 << 23);

        internal const int RangeCount = 10;

        private readonly PathSample[] _samples = new PathSample[RangeCount * 3];

        private float _prevRa;
        private bool _prevRaValid;

        public bool Valid;
        public AircraftScript Craft;
        public Vector3 Position;
        public Vector3 Velocity;

        public float Vg;
        public float Vy;
        public float FpaDeg;
        public float RollDeg;
        public float PitchDeg;
        public float VsFpm;
        public float RaM = float.PositiveInfinity;
        public bool RaValid;
        public float RaRateFpm;
        public float GroundY = float.NaN;
        public float SeaY;
        public bool SeaValid;
        public bool OnGround;
        public bool GearDown;

        /// <summary>True when the craft actually has landing gear parts.</summary>
        public bool HasGear;
        public float GearExtension = -1f;
        public bool AutopilotOn;
        public float Flaps;
        public float IasMs;

        /// <summary>Load factor along the aircraft's own up axis, 1.0 in level flight.</summary>
        public float GLoad = 1f;

        /// <summary>Angle of attack: velocity vector against the aircraft's nose.</summary>
        public float AoaDeg;

        private Vector3 _prevVelocity;
        private bool _hasPrevVelocity;

        public float RaFt => RaValid ? RaM * 3.28084f : float.PositiveInfinity;

        public void Clear()
        {
            Valid = false;
            Craft = null;
            _prevRaValid = false;
        }

        public void Read(AircraftScript craft, float dt)
        {
            if (craft == null || craft.MainCockpit == null || craft.OrientedCenterOfMassRigidBodies == null)
            {
                Clear();
                return;
            }

            Craft = craft;
            Position = craft.OrientedCenterOfMassRigidBodies.transform.position;
            Velocity = craft.Velocity;

            Vg = new Vector2(Velocity.x, Velocity.z).magnitude;
            Vy = Velocity.y;
            FpaDeg = Mathf.Atan2(Vy, Mathf.Max(Vg, 5f)) * Mathf.Rad2Deg;
            VsFpm = Vy * 196.8504f;

            var xf = craft.OrientedCenterOfMassRigidBodies;
            RollDeg = Mathf.DeltaAngle(0f, xf.eulerAngles.z);
            PitchDeg = Mathf.Asin(Mathf.Clamp(xf.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

            // Load factor: use the exact expression the game itself exposes to Lua
            // (AircraftScript.VerticalG / CraftProxy.VerticalG):
            //   dot(MainCockpit.up, Acceleration - Physics.gravity) / 9.81
            // Deriving it from our own velocity difference over-reported in a bank
            // or climb, because the old "+1 g" baseline assumed a vertical up axis.
            var cockpit = craft.MainCockpit;
            if (cockpit != null && cockpit.transform != null)
            {
                GLoad = Vector3.Dot(cockpit.transform.up, craft.Acceleration - Physics.gravity) / 9.81f;
            }
            else if (dt > 0.0001f && _hasPrevVelocity)
            {
                Vector3 dv = Velocity - _prevVelocity;
                GLoad = 1f + Vector3.Dot(dv, xf.up) / (9.81f * dt);
            }

            _prevVelocity = Velocity;
            _hasPrevVelocity = true;

            float speed = Velocity.magnitude;
            AoaDeg = speed > 5f && xf.forward.sqrMagnitude > 0.5f
                ? Vector3.Angle(xf.forward, Velocity / speed)
                : 0f;

            IasMs = craft.AirSpeed;

            var controls = craft.Controls;
            ReadGear(craft);
            Flaps = controls != null ? controls.Flaps : 0f;

            var level = LevelBase.CurrentLevel;
            AutopilotOn = level != null && level.AutopilotEnabled;

            OnGround = false;
            try
            {
                var wheels = craft.WheelParts;
                if (wheels != null)
                {
                    OnGround = wheels.Any(w => w != null && w.IsGrounded);
                }
            }
            catch
            {
                OnGround = false;
            }

            ReadSeaLevel();

            _terrainTimer -= dt;
            if (_terrainTimer <= 0f || _terrains == null)
            {
                _terrains = Terrain.activeTerrains;
                _terrainTimer = 2f;
            }

            ReadRadioAltitude(dt);
            GroundY = GroundBelow(Position);

            Valid = true;
        }

        /// <summary>
        /// Gear state comes from the control input, not the leg animator. Custom
        /// landing gear parts often have no GearLegScript, which made the old
        /// extension check report "gear up" even when the handle was down.
        /// </summary>
        private void ReadGear(AircraftScript craft)
        {
            var controls = craft.Controls;
            GearDown = controls != null && controls.LandingGearDown;
            GearExtension = -1f;

            // A craft with no landing gear at all must never get a "gear not down"
            // call: LandingGearDown is just the lever state and stays false there.
            bool hasGear = false;
            try
            {
                var wheels = craft.WheelParts;
                if (wheels != null)
                {
                    for (int i = 0; i < wheels.Count; i++)
                    {
                        if (wheels[i] != null)
                        {
                            hasGear = true;
                            break;
                        }
                    }
                }
            }
            catch
            {
                hasGear = false;
            }

            HasGear = hasGear;
        }

        private void ReadSeaLevel()
        {
            SeaValid = false;
            var world = GameWorld.Instance;
            if (world == null)
            {
                return;
            }

            float? sea = world.FloatingOriginSeaLevel;
            if (sea.HasValue)
            {
                SeaY = sea.Value;
                SeaValid = true;
            }
        }

        private static readonly RaycastHit[] GroundHits = new RaycastHit[8];
        private Terrain[] _terrains;
        private float _terrainTimer;

        /// <summary>
        /// Downward terrain ray that ignores the player's own craft. Some parts can
        /// briefly sit on layer 20 (TerrainLayer), and a self-hit would read zero
        /// radio altitude and fire PULL UP at random.
        /// </summary>
        private bool GroundRay(Vector3 origin, float maxDistance, out RaycastHit best)
        {
            best = default;
            int count = Physics.RaycastNonAlloc(
                origin, Vector3.down, GroundHits, maxDistance, TerrainMask, QueryTriggerInteraction.Ignore);

            float nearest = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = GroundHits[i];
                if (hit.collider == null)
                {
                    continue;
                }

                if (Craft != null && hit.collider.transform.IsChildOf(Craft.transform))
                {
                    continue;
                }

                if (hit.distance < nearest)
                {
                    nearest = hit.distance;
                    best = hit;
                    found = true;
                }
            }

            return found;
        }

        private void ReadRadioAltitude(float dt)
        {
            RaValid = false;
            RaM = float.PositiveInfinity;

            float ground = GroundHeightAt(Position, Position.y, Position.y - 2000f, Position.y + 2f);
            if (!float.IsNaN(ground))
            {
                RaM = Mathf.Max(0f, Position.y - ground);
                RaValid = true;
            }

            if (_prevRaValid && RaValid && dt > 1e-4f)
            {
                RaRateFpm = (RaM - _prevRa) / dt * 196.8504f;
            }
            else
            {
                RaRateFpm = 0f;
            }

            _prevRa = RaM;
            _prevRaValid = RaValid;
        }

        private float GroundBelow(Vector3 p)
        {
            return GroundHeightAt(p, p.y, p.y - 2000f, p.y + 2f);
        }

        /// <summary>
        /// Highest ground surface at a point: terrain heightmap, water, or a
        /// raycast hit (carrier deck / bridge). Terrain sampling is the important
        /// part: relying on the collider alone made the radio altimeter fall back
        /// to sea level, which reads as ASL instead of AGL.
        /// </summary>
        private float GroundHeightAt(Vector3 at, float rayTop, float rayBottom, float maxHeight)
        {
            float ground = float.NaN;

            Consider(ref ground, SeaValid ? SeaY : float.NaN, maxHeight);
            Consider(ref ground, SampleTerrainHeight(at, maxHeight), maxHeight);

            float len = rayTop - rayBottom;
            if (len > 1f && GroundRay(new Vector3(at.x, rayTop, at.z), len, out var hit))
            {
                Consider(ref ground, hit.point.y, maxHeight);
            }

            return ground;
        }

        /// <summary>
        /// Ignore a candidate that sits above the probe's ceiling. This is the
        /// guard that stops a bad terrain sample from reading "ground above the
        /// aircraft" and firing PULL UP during a climb.
        /// </summary>
        private static void Consider(ref float best, float candidate, float maxHeight)
        {
            if (float.IsNaN(candidate) || candidate > maxHeight)
            {
                return;
            }

            if (float.IsNaN(best) || candidate > best)
            {
                best = candidate;
            }
        }

        private float SampleTerrainHeight(Vector3 p, float maxHeight)
        {
            if (_terrains == null)
            {
                _terrains = Terrain.activeTerrains;
            }

            float best = float.NaN;

            for (int i = 0; i < _terrains.Length; i++)
            {
                Terrain terrain = _terrains[i];
                if (terrain == null || terrain.terrainData == null)
                {
                    continue;
                }

                Vector3 size = terrain.terrainData.size;
                if (size.x <= 0f || size.z <= 0f)
                {
                    continue;
                }

                // Use terrain-local coordinates + GetInterpolatedHeight, not
                // SampleHeight: that avoids the "world or local y" ambiguity and
                // works with the floating origin.
                Vector3 local = terrain.transform.InverseTransformPoint(p);
                float nx = local.x / size.x;
                float nz = local.z / size.z;
                if (nx < 0f || nx > 1f || nz < 0f || nz > 1f)
                {
                    continue;
                }

                float h = terrain.terrainData.GetInterpolatedHeight(nx, nz);
                float worldY = terrain.transform.position.y + h * terrain.transform.lossyScale.y;
                Consider(ref best, worldY, maxHeight);
            }

            return best;
        }

        /// <summary>
        /// Downward probe that starts above the aircraft and ends below sea level,
        /// so terrain that is *higher* than us can still be found.
        /// </summary>
        private float GroundAt(Vector3 at)
        {
            float top = Position.y + 3000f;
            float bottom = SeaValid ? SeaY - 200f : Position.y - 8000f;
            return GroundHeightAt(at, top, bottom, top);
        }

        /// <summary>
        /// Fill a corridor of samples along the projected ground track.
        /// Returns the number of samples written.
        /// </summary>
        public int SampleForward(AlertPreset preset, PathSample[] buffer)
        {
            if (preset == null || buffer == null || Vg < 5f)
            {
                return 0;
            }

            Vector3 dir = new Vector3(Velocity.x, 0f, Velocity.z);
            if (dir.sqrMagnitude < 1e-4f)
            {
                return 0;
            }

            dir.Normalize();
            Vector3 right = new Vector3(-dir.z, 0f, dir.x);

            // Bank turns the ground track. Cap it so a 60 deg bank does not throw
            // samples to the horizon.
            float latAcc = Mathf.Clamp(9.81f * Mathf.Tan(RollDeg * Mathf.Deg2Rad), -6f, 6f);
            float halfWidthBase = Mathf.Max(10f, preset.CorridorHalfWidthM);

            int n = 0;
            for (int i = 0; i < RangeCount; i++)
            {
                float u = (i + 1f) / RangeCount;
                float t = preset.LookAheadSeconds * Mathf.Pow(u, 1.5f);
                float d = Vg * t;
                float lateral = 0.5f * latAcc * t * t;

                Vector3 center = Position + dir * d + right * lateral;
                float halfWidth = Mathf.Clamp(
                    halfWidthBase + 0.08f * d + Mathf.Abs(lateral) * 0.5f,
                    halfWidthBase,
                    halfWidthBase * 6f);

                for (int j = -1; j <= 1; j++)
                {
                    // Gear down = landing configuration: sample the centreline
                    // only, so hills beside the runway cannot raise a terrain
                    // alert on short final.
                    if (GearDown && j != 0)
                    {
                        continue;
                    }

                    Vector3 at = center + right * (j * halfWidth);
                    float ground = GroundAt(at);
                    if (float.IsNaN(ground))
                    {
                        continue;
                    }

                    float predictedY = Position.y + Vy * t;
                    buffer[n] = new PathSample
                    {
                        T = t,
                        GroundY = ground,
                        Clearance = predictedY - ground,
                        Lateral = j
                    };
                    n++;

                    if (n >= buffer.Length)
                    {
                        return n;
                    }
                }
            }

            return n;
        }
    }
}

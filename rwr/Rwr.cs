using System.Collections.Generic;
using Assets.Scripts.Craft;
using Assets.Scripts.Craft.Parts;
using Assets.Scripts.Craft.Parts.Modifiers.Weapons;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Combat;
using Assets.Scripts.Multiplayer;
using UnityEngine;

namespace SP2RealAlerts
{
    internal enum RwrThreatKind
    {
        Search = 0,
        Lock = 1,
        Missile = 2
    }

    /// <summary>
    /// One thing the receiver knows about. Two displays read this list:
    ///
    ///   * the main scope (inside ring 2) draws radar emitters as SRC / TRK and
    ///     an active-radar missile as MSL;
    ///   * the MLWS band (between rings 2 and 3) draws every missile that passes
    ///     the approach test, whatever its seeker.
    ///
    /// A single contact can appear on both displays (an active-radar missile that
    /// is also closing on us), which is why the two flags are independent.
    /// </summary>
    internal sealed class RwrThreat
    {
        internal RwrThreatKind Kind;
        internal string Source;
        internal int Id;

        /// <summary>Body-frame vector to the contact (rotated, not translated).</summary>
        internal Vector3 Relative;

        internal float Distance;
        internal float BearingDeg;
        internal float ElevationDeg;
        internal int Clock = 12;
        internal bool High = true;
        internal bool HasBearing = true;

        /// <summary>Drawn on the main scope as SRC / TRK / MSL.</summary>
        internal bool Radar;

        /// <summary>Drawn in the ring 2..3 band as an approach icon.</summary>
        internal bool Mlws;

        /// <summary>Label flashes (MSL always, TRK while a radar weapon is away).</summary>
        internal bool Blink;

        /// <summary>
        /// 1 while the contact is live, counting down to 0 over one second after
        /// the missile's seeker loses us. The label keeps its full opacity at the
        /// moment of loss and then fades, so the pilot still sees where it was.
        /// </summary>
        internal float Alpha = 1f;

        /// <summary>A stale (de-locked) contact: shown until Alpha reaches 0, never played.</summary>
        internal bool Fading;
    }

    internal sealed class MissileTrackState
    {
        internal float Distance;
        internal Vector3 LosDir;
        internal float LosAt;
        internal float Seen;
        internal bool HasLos;

        /// <summary>Last time this round's own seeker was pointing at us.</summary>
        internal float RadarSeenAt = -999f;
    }

    /// <summary>
    /// Radar warning receiver plus missile launch warning.
    ///
    /// Everything here follows one rule: the scope shows what the *other* aircraft
    /// is radiating, the MLWS band shows what is flying at us.
    ///
    ///   RWR  - enemy radar searching us (SRC) or locked on us (TRK),
    ///          plus an active-radar missile whose own seeker has gone active (MSL).
    ///          Semi-active missiles never make an MSL: they have no transmitter.
    ///   MLWS - any missile, radar or not, that is still burning, close enough
    ///          and closing fast enough (threshold grows with range).
    ///
    /// The receiver is driven by the game's own alarm state where possible:
    /// TargetingSystem.CurrentWarningState only rises for radar emitters, so an
    /// IRST or a gun does not paint a contact.
    /// </summary>
    internal sealed class Rwr
    {
        // ---- tuning (set from the plugin) ------------------------------------

        /// <summary>Missiles are tracked out to this range (main scope).</summary>
        internal float MissileRangeM = 20000f;

        /// <summary>An active-radar missile acquires us inside this range.</summary>
        internal float ArhActiveRangeM = 16000f;

        /// <summary>How long a de-locked MSL label keeps fading, in seconds.</summary>
        internal float FadeSeconds = 1f;

        /// <summary>
        /// Seeker gimbal limit used for the MSL label: a round only paints MSL
        /// when it is actually locked on us *and* we are inside this cone of its
        /// nose. 90 degrees covers the gimbal range a real seeker can reach.
        /// </summary>
        internal float SeekerFovDeg = 90f;

        /// <summary>
        /// MLWS sensitivity: the closing rate (m/s) a round has to reach before it
        /// is announced *at the reference distance*. Lower is more sensitive.
        /// The 100 m/s value is the War Thunder baseline measured at 15 km.
        /// </summary>
        internal float MinClosureMps = 100f;

        /// <summary>
        /// Distance the sensitivity above is quoted at, in metres. Far away the
        /// plume is a faint smudge and the receiver needs a stronger closing
        /// signal; up close the same round is obvious. This is an attenuation
        /// model, not a range measurement.
        /// </summary>
        internal float MlwsRefM = 15000f;

        /// <summary>
        /// How fast the required signal grows with distance: 1 = linear, 2 = the
        /// inverse-square fall-off of a point source (default). Larger values make
        /// distant shots quiet and close ones loud.
        /// </summary>
        internal float MlwsFalloff = 2f;

        /// <summary>
        /// Closing rate an inbound round needs at <paramref name="distanceM"/>:
        /// MinClosureMps scaled by (d / MlwsRefM) ^ MlwsFalloff.
        /// </summary>
        internal float RequiredClosure(float distanceM)
        {
            float ratio = Mathf.Max(0.05f, distanceM / Mathf.Max(1f, MlwsRefM));
            return MinClosureMps * Mathf.Pow(ratio, Mathf.Max(0f, MlwsFalloff));
        }

        /// <summary>Highest line-of-sight rate that still counts as a threat to us.</summary>
        internal float MaxLosRateDeg = 10f;

        internal bool Directional = true;

        internal string PhraseMissile = "rwr_missile_launch";
        internal string PhraseLock = "rwr_radar_lock";
        internal string PhraseSearch = "rwr_contact";
        internal string PhraseLws = "rwr_lws";

        // ---- results ---------------------------------------------------------

        private readonly List<RwrThreat> _threats = new List<RwrThreat>();
        private readonly Dictionary<int, MissileTrackState> _missiles = new Dictionary<int, MissileTrackState>();
        private readonly Dictionary<int, RwrThreat> _missileThreats = new Dictionary<int, RwrThreat>();

        internal List<RwrThreat> Threats
        {
            get { return _threats; }
        }

        internal RwrThreat PrimaryThreat { get; private set; }

        /// <summary>At least one radar-guided weapon is guiding on us right now.</summary>
        internal bool LaunchWarning { get; private set; }

        /// <summary>
        /// A semi-active round is in the air, which means its launcher is holding
        /// a continuous-wave illuminator on us. Only this makes the TRK label
        /// flash: an active-radar round paints MSL and lights LAUNCH, but it does
        /// not illuminate us, so a tracked aircraft keeps a steady TRK.
        /// </summary>
        internal bool CwIllumination { get; private set; }

        /// <summary>At least one missile is inside the MLWS band.</summary>
        internal bool MlwsActive { get; private set; }

        /// <summary>Chinese bearing callout for the MLWS missile, or null.</summary>
        internal string RitaPhrase { get; private set; }

        /// <summary>Audio cue for the RWR channel (src / trk / msl / launch).</summary>
        internal string Phrase { get; private set; }

        internal int Level { get; private set; }

        internal float Repeat { get; private set; }

        private string _key;

        private Transform _reference;
        private float _now;
        private float _cacheAt;
        private MissileScript[] _missileCache = new MissileScript[0];
        private AircraftScript[] _aircraftCache = new AircraftScript[0];
        private readonly List<int> _stale = new List<int>();
        // LAUNCH is driven purely by illumination: the semi-active launcher's
        // continuous wave, or an active-radar round's own seeker painting us. The
        // launcher's radar state is irrelevant once the round is autonomous.

        internal void Clear()
        {
            _threats.Clear();
            _missiles.Clear();
            _missileThreats.Clear();
            PrimaryThreat = null;
            LaunchWarning = false;
            CwIllumination = false;
            MlwsActive = false;
            RitaPhrase = null;
            _key = null;
            Phrase = null;
            Level = 0;
            Repeat = 0f;
        }

        // ---- API used by the driver / overlay --------------------------------

        internal string GetKey()
        {
            return _key;
        }

        internal string GetPhrase()
        {
            return Phrase;
        }

        internal int GetLevel()
        {
            return Level;
        }

        internal float GetRepeat()
        {
            return Repeat;
        }

        internal string GetLwsPhrase()
        {
            return PhraseLws;
        }

        internal string GetRitaPhrase()
        {
            return RitaPhrase;
        }

        public void Tick(AircraftScript craft, float dt, float rangeM)
        {
            _now += dt;
            if (_now >= _cacheAt)
            {
                _cacheAt = _now + 1f;
                RefreshCache();
            }

            Rebuild(craft, rangeM);
            SelectAudio();
        }

        private void RefreshCache()
        {
            _missileCache = UnityEngine.Object.FindObjectsByType<MissileScript>(FindObjectsSortMode.None);
            _aircraftCache = UnityEngine.Object.FindObjectsByType<AircraftScript>(FindObjectsSortMode.None);
        }

        private void Rebuild(AircraftScript craft, float rangeM)
        {
            _threats.Clear();
            _missileThreats.Clear();
            PrimaryThreat = null;
            LaunchWarning = false;
            CwIllumination = false;
            MlwsActive = false;
            RitaPhrase = null;

            if (craft == null || craft.MainCockpit == null)
            {
                return;
            }

            _reference = BodyReference(craft);
            if (_reference == null)
            {
                return;
            }

            TargetingSystem.WarningState state = craft.TargetingSystem != null
                ? craft.TargetingSystem.CurrentWarningState
                : TargetingSystem.WarningState.None;

            // Missiles first: an active-radar round is itself an emitter, so its
            // launcher must not also be painted as a plain TRK contact.
            ScanMissiles(craft, rangeM);
            ScanEmitters(craft, state);

            _threats.Sort(CompareThreats);
            if (_threats.Count > 0)
            {
                PrimaryThreat = _threats[0];
            }

            // TRK labels flash only while a semi-active round is being guided on
            // us: that is the continuous-wave illumination. An active-radar round
            // lights LAUNCH and paints MSL, but it does not illuminate us.
            if (CwIllumination)
            {
                for (int i = 0; i < _threats.Count; i++)
                {
                    if (_threats[i].Kind == RwrThreatKind.Lock)
                    {
                        _threats[i].Blink = true;
                    }
                }
            }

            RitaPhrase = PickRitaPhrase();
            CleanupMissiles();
        }

        // ---- missiles --------------------------------------------------------

        private void ScanMissiles(AircraftScript craft, float rangeM)
        {
            Vector3 own = craft.Position;
            ushort team = craft.TeamId;

            for (int i = 0; i < _missileCache.Length; i++)
            {
                MissileScript missile = _missileCache[i];
                if (missile == null || missile.Detonated || !missile.Launched)
                {
                    continue;
                }

                PartScript part = missile.PartScript;
                AircraftScript owner = part != null ? part.Aircraft : null;
                if (owner == craft || (owner != null && SameTeam(team, owner.TeamId)))
                {
                    continue;
                }

                int id = missile.GetInstanceID();
                Vector3 position = missile.transform.position;
                float distance = Vector3.Distance(position, own);

                MissileTrackState track;
                bool had = _missiles.TryGetValue(id, out track);
                float closure = 0f;
                if (had && track != null)
                {
                    float elapsed = Mathf.Max(0.02f, _now - track.Seen);
                    closure = (track.Distance - distance) / elapsed;
                }

                Vector3 los = _reference.InverseTransformDirection(position - own);
                los = los.sqrMagnitude > 0.0001f ? los.normalized : Vector3.forward;
                float losRate = 999f;
                if (had && track != null && track.HasLos)
                {
                    float elapsed = Mathf.Max(0.02f, _now - track.LosAt);
                    losRate = Vector3.Angle(track.LosDir, los) / elapsed;
                }

                if (track == null)
                {
                    track = new MissileTrackState();
                    _missiles[id] = track;
                }

                float previousDistance = track.Distance;
                track.Distance = distance;
                track.LosDir = los;
                track.LosAt = _now;
                track.Seen = _now;
                track.HasLos = true;

                bool closing = had && distance < previousDistance - 2f;
                bool targetsUs = TargetsCraft(missile, craft);
                bool engaged = targetsUs || closing;

                SeekerType seeker = SeekerOf(missile);
                bool radarSeeker = seeker == SeekerType.SemiActiveRadar || seeker == SeekerType.ActiveRadar;

                // Is our aircraft inside the round's seeker gimbal? The game
                // measures this from the missile (TargetingTransform), so the
                // boresight is the missile nose, not our cockpit.
                bool seekerSeesUs = InSeekerFov(missile, own);

                // --- RWR: radar-guided weapons only ---------------------------
                // A semi-active round is illuminated by its launcher: it never
                // appears as MSL, but its launch is the launch warning itself.
                // An active-radar round only paints MSL once its own seeker has
                // gone active *and* is looking at us, i.e. inside ArhActiveRangeM.
                if (radarSeeker && engaged)
                {
                    if (seeker == SeekerType.SemiActiveRadar)
                    {
                        LaunchWarning = true;
                        CwIllumination = true;
                    }
                    else if (targetsUs && seekerSeesUs && distance <= ArhActiveRangeM && distance <= rangeM)
                    {
                        // The round's own radar is illuminating us: that is both the
                        // MSL label and the launch warning, regardless of what the
                        // launcher radar is doing by now.
                        LaunchWarning = true;

                        track.RadarSeenAt = _now;
                        RwrThreat known;
                        if (_missileThreats.TryGetValue(id, out known))
                        {
                            // The MLWS band may already be tracking this round; the
                            // same contact simply gains its MSL label.
                            known.Radar = true;
                            known.Blink = true;
                            known.Alpha = 1f;
                            known.Fading = false;
                        }
                        else
                        {
                            AddThreat(RwrThreatKind.Missile, SourceOf(owner, missile), id,
                                position - own, distance, radar: true, mlws: false, blink: true);
                        }
                    }
                    else if (seeker == SeekerType.ActiveRadar)
                    {
                        // Lost by the seeker: hold the label, fade it out.
                        float lostFor = _now - track.RadarSeenAt;
                        if (lostFor < FadeSeconds)
                        {
                            float alpha = 1f - Mathf.Clamp01(lostFor / FadeSeconds);
                            RwrThreat faded;
                            if (_missileThreats.TryGetValue(id, out faded))
                            {
                                faded.Radar = true;
                                faded.Blink = false;
                                faded.Fading = true;
                                faded.Alpha = alpha;
                            }
                            else
                            {
                                AddThreat(RwrThreatKind.Missile, SourceOf(owner, missile), id,
                                    position - own, distance, radar: true, mlws: false, blink: false,
                                    hasBearing: true, alpha: alpha, fading: true);
                            }
                        }
                    }
                }

                // --- MLWS: every seeker, including IR and laser ---------------
                // No range term: an IR warning receiver only sees a bright plume
                // and a closing rate, so the trigger is purely "in boost phase,
                // closing fast enough, and not sliding across our nose".
                bool mlws = !missile.OutOfFuel
                    && closure >= RequiredClosure(distance)
                    && losRate <= MaxLosRateDeg;

                if (mlws)
                {
                    MlwsActive = true;
                    RwrThreat existing;
                    if (_missileThreats.TryGetValue(id, out existing))
                    {
                        existing.Mlws = true;
                    }
                    else
                    {
                        AddThreat(RwrThreatKind.Missile, SourceOf(owner, missile), id,
                            position - own, distance, radar: false, mlws: true, blink: true);
                    }
                }
            }
        }

        private string PickRitaPhrase()
        {
            if (!Directional || !MlwsActive)
            {
                return null;
            }

            for (int i = 0; i < _threats.Count; i++)
            {
                RwrThreat t = _threats[i];
                if (t.Kind == RwrThreatKind.Missile && t.Mlws && t.HasBearing)
                {
                    return MissileKey(t.Clock, t.High);
                }
            }

            return null;
        }

        // ---- emitters --------------------------------------------------------

        private void ScanEmitters(AircraftScript craft, TargetingSystem.WarningState state)
        {
            if (state == TargetingSystem.WarningState.None)
            {
                return;
            }

            Target self = craft.Target;
            ushort team = craft.TeamId;
            Vector3 own = craft.Position;

            for (int i = 0; i < _aircraftCache.Length; i++)
            {
                AircraftScript other = _aircraftCache[i];
                if (other == null || other == craft || other.MainCockpit == null)
                {
                    continue;
                }

                if (SameTeam(team, other.TeamId))
                {
                    continue;
                }

                TargetingSystem targeting = other.TargetingSystem;
                if (targeting == null)
                {
                    continue;
                }

                TrackedTarget tracked = targeting.CurrentTrackedTarget;
                bool targeted = other.IsTargetingPlayer
                    || (self != null && tracked != null && tracked.Target == self);
                if (!targeted)
                {
                    continue;
                }

                bool locked = tracked != null && tracked.IsLocked;
                bool acquiring = tracked != null && tracked.IsAcquiring;
                if (!locked && !acquiring)
                {
                    continue;
                }

                Vector3 position = other.MainCockpit.transform.position;
                float distance = Vector3.Distance(position, own);
                if (distance > 50000f)
                {
                    continue;
                }



                AddThreat(locked ? RwrThreatKind.Lock : RwrThreatKind.Search,
                    other.name, other.GetInstanceID(), position - own, distance,
                    radar: true, mlws: false, blink: false);
            }
        }

        // ---- shared helpers --------------------------------------------------

        private void AddThreat(RwrThreatKind kind, string source, int id, Vector3 relative,
            float distance, bool radar, bool mlws, bool blink, bool hasBearing = true,
            float alpha = 1f, bool fading = false)
        {
            RwrThreat threat = new RwrThreat();
            threat.Kind = kind;
            threat.Source = source;
            threat.Id = id;
            threat.Distance = distance;
            threat.Radar = radar;
            threat.Mlws = mlws;
            threat.Blink = blink;
            threat.HasBearing = hasBearing;
            threat.Alpha = alpha;
            threat.Fading = fading;

            if (hasBearing && _reference != null)
            {
                Vector3 local = _reference.InverseTransformDirection(relative);
                threat.Relative = local;

                float flat = new Vector2(local.x, local.z).magnitude;
                float bearing = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                if (bearing < 0f)
                {
                    bearing += 360f;
                }

                threat.BearingDeg = bearing;
                threat.ElevationDeg = Mathf.Atan2(local.y, Mathf.Max(0.0001f, flat)) * Mathf.Rad2Deg;
                threat.High = threat.ElevationDeg >= 0f;

                int clock = Mathf.FloorToInt((bearing + 15f) / 30f);
                if (clock <= 0)
                {
                    clock = 12;
                }

                threat.Clock = Mathf.Clamp(clock, 1, 12);
            }
            else
            {
                threat.Relative = Vector3.forward;
                threat.BearingDeg = 0f;
                threat.ElevationDeg = 0f;
                threat.Clock = 12;
                threat.High = true;
            }

            _threats.Add(threat);
            if (kind == RwrThreatKind.Missile && id != 0)
            {
                _missileThreats[id] = threat;
            }
        }

        private void CleanupMissiles()
        {
            _stale.Clear();
            foreach (KeyValuePair<int, MissileTrackState> pair in _missiles)
            {
                if (_now - pair.Value.Seen > 2f)
                {
                    _stale.Add(pair.Key);
                }
            }

            for (int i = 0; i < _stale.Count; i++)
            {
                _missiles.Remove(_stale[i]);
            }
        }

        private static int CompareThreats(RwrThreat a, RwrThreat b)
        {
            int ka = Rank(a.Kind);
            int kb = Rank(b.Kind);
            if (ka != kb)
            {
                return ka.CompareTo(kb);
            }

            return a.Distance.CompareTo(b.Distance);
        }

        private static int Rank(RwrThreatKind kind)
        {
            if (kind == RwrThreatKind.Missile) return 0;
            return kind == RwrThreatKind.Lock ? 1 : 2;
        }

        private static bool SameTeam(ushort a, ushort b)
        {
            return a != 0 && b != 0 && a == b;
        }

        private static SeekerType SeekerOf(MissileScript missile)
        {
            MissileData data = missile.Modifier;
            return data != null ? data.Seeker : SeekerType.Unguided;
        }

        private static string SourceOf(AircraftScript owner, MissileScript missile)
        {
            if (owner != null)
            {
                return owner.name;
            }

            return missile != null ? missile.name : "MISSILE";
        }

        private static bool TargetsCraft(MissileScript missile, AircraftScript craft)
        {
            TrackedTarget tracked = missile.CurrentTarget;
            if (tracked == null)
            {
                return false;
            }

            Target target = tracked.Target;
            if (target == null)
            {
                return false;
            }

            if (craft.Target != null && target == craft.Target)
            {
                return true;
            }

            PlayerTarget playerTarget = target as PlayerTarget;
            return playerTarget != null && playerTarget.Player == craft.Player;
        }

        /// <summary>
        /// The airframe, not the cockpit part: a cockpit can be mounted mirrored,
        /// and its transform would then point at the tail (see the J-11A note in
        /// SKAVIIND's modding notes).
        /// </summary>
        private static Transform BodyReference(AircraftScript craft)
        {
            try
            {
                PartScript cockpit = craft.MainCockpit;
                if (cockpit != null && cockpit.Body != null
                    && cockpit.Body.RigidBody != null
                    && cockpit.Body.RigidBody.PhysxRigidBody != null)
                {
                    return cockpit.Body.RigidBody.PhysxRigidBody.transform;
                }
            }
            catch (System.Exception)
            {
                // Fall through to the derived transform below.
            }

            return craft.OrientedCenterOfMassRigidBodies;
        }

        private static string MissileKey(int clock, bool high)
        {
            return "rwr_missile_" + clock.ToString() + (high ? "_high" : "_low");
        }

        /// <summary>
        /// True when our aircraft sits inside the round's seeker gimbal: the
        /// angle between the missile boresight and the line of sight is within
        /// SeekerFovDeg. Only consulted together with "the round is locked on
        /// us", because the game's own MaintainLock() never checks the angle.
        /// </summary>
        private bool InSeekerFov(MissileScript missile, Vector3 own)
        {
            Transform bore = missile.TargetingTransform;
            if (bore == null)
            {
                bore = missile.transform;
            }

            if (bore == null)
            {
                return false;
            }

            Vector3 toUs = own - missile.transform.position;
            if (toUs.sqrMagnitude < 0.0001f)
            {
                return true;
            }

            return Vector3.Angle(bore.forward, toUs) <= Mathf.Max(1f, SeekerFovDeg);
        }

        // ---- audio selection -------------------------------------------------

        private void SelectAudio()
        {
            _key = null;
            Phrase = null;
            Level = 0;
            Repeat = 0f;

            bool missile = false;
            bool locked = false;
            bool search = false;
            for (int i = 0; i < _threats.Count; i++)
            {
                RwrThreat t = _threats[i];
                if (!t.Radar) continue;
                if (t.Fading) continue;     // de-locked: silent while it fades off screen
                if (t.Kind == RwrThreatKind.Missile) missile = true;
                else if (t.Kind == RwrThreatKind.Lock) locked = true;
                else search = true;
            }

            // Only the highest tier is active (1.4 in the spec): a launch masks a
            // lock, a lock masks a search. The repeat reproduces the cadence the
            // source recordings already have once the lead/tail silence is
            // trimmed: launch beeps every 0.21 s (gap 0.10), the lock tone is
            // continuous, the search beeps are 0.51-0.65 s apart.
            bool launch = missile || LaunchWarning;

            if (launch)
            {
                _key = "rwr_launch";
                Phrase = PhraseMissile;
                Level = 2;
                Repeat = 0.07f;
                return;
            }

            if (locked)
            {
                _key = "rwr_lock";
                Phrase = PhraseLock;
                Level = 2;
                Repeat = 0f;
                return;
            }

            if (search)
            {
                _key = "rwr_search";
                Phrase = PhraseSearch;
                Level = 1;
                Repeat = 0.54f;
            }
        }
    }
}

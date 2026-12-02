using System.Collections.Generic;
using UnityEngine;

namespace SP2RealAlerts
{
    public enum TrafficKind
    {
        Unknown = 0,
        Aircraft = 1,
        GroundVehicle = 2
    }

    /// <summary>One TCAS target, in scene-local coordinates.</summary>
    public struct TrafficTarget
    {
        public int Id;
        public string Callsign;
        public Vector3 Position;
        public Vector3 Velocity;
        public float AltitudeMsl;
        public bool OnGround;
        public TrafficKind Kind;
    }

    /// <summary>
    /// The only extension point in this mod.
    ///
    /// Everything else (GPWS modes, forward terrain, voice, panel) is fully
    /// self-contained. TCAS is the one feature that wants richer traffic than the
    /// local scene exposes, so an ATC bridge can register an implementation here
    /// later without touching the alert engine.
    ///
    /// The built-in <see cref="SceneTrafficSource"/> already enumerates remote
    /// aircraft in the current scene, so the interface is live from day one.
    /// </summary>
    public interface ITrafficSource
    {
        bool IsAvailable { get; }

        /// <summary>Called once per alert tick (about 20 Hz).</summary>
        void Update(float deltaTime);

        /// <summary>Append current targets. Must not allocate per call if avoidable.</summary>
        void GetTargets(List<TrafficTarget> into);
    }

    public static class Traffic
    {
        private static ITrafficSource _source;

        /// <summary>
        /// Register an ATC-backed traffic source. Pass null to fall back to the
        /// scene enumerator. This is the API the ATC mapping will call.
        /// </summary>
        public static void Register(ITrafficSource source)
        {
            _source = source;
        }

        internal static ITrafficSource Source
        {
            get
            {
                if (_source != null)
                {
                    return _source;
                }

                if (_scene == null)
                {
                    _scene = new SceneTrafficSource();
                }

                return _scene;
            }
        }

        private static SceneTrafficSource _scene;

        internal static void Tick(float dt)
        {
            var src = Source;
            if (src != null && src.IsAvailable)
            {
                src.Update(dt);
            }
        }
    }

    /// <summary>
    /// Default traffic source: every AircraftScript in the scene except ours.
    /// In SP2 multiplayer these already carry remote players' craft, so TCAS has
    /// something to work with before any ATC bridge exists.
    /// </summary>
    internal sealed class SceneTrafficSource : ITrafficSource
    {
        public bool IsAvailable
        {
            get
            {
                var scene = Assets.Scripts.Flight.FlightSceneScript.Instance;
                return scene != null && scene.AircraftContainer != null;
            }
        }

        public void Update(float deltaTime)
        {
        }

        public void GetTargets(List<TrafficTarget> into)
        {
            if (into == null)
            {
                return;
            }

            var scene = Assets.Scripts.Flight.FlightSceneScript.Instance;
            if (scene == null || scene.AircraftContainer == null)
            {
                return;
            }

            var local = scene.LocalPlayer != null ? scene.LocalPlayer.Aircraft : null;
            var all = scene.AircraftContainer.GetComponentsInChildren<Assets.Scripts.Craft.AircraftScript>(true);

            for (int i = 0; i < all.Length; i++)
            {
                var craft = all[i];
                if (craft == null || craft == local || craft.MainCockpit == null)
                {
                    continue;
                }

                Vector3 p = craft.MainCockpit.transform.position;
                into.Add(new TrafficTarget
                {
                    Id = craft.GetInstanceID(),
                    Callsign = craft.name,
                    Position = p,
                    Velocity = craft.Velocity,
                    AltitudeMsl = craft.Altitude,
                    OnGround = false,
                    Kind = TrafficKind.Aircraft
                });
            }
        }
    }
}

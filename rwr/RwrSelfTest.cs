using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Plays every recorded RWR cue once, in order, so the audio path (file
    /// loading, clip decoding, AudioSource) can be checked without waiting for
    /// a real engagement. Enable it with [RWR Audio] SelfTest = true.
    /// </summary>
    internal sealed class RwrSelfTest : MonoBehaviour
    {
        private static readonly string[] Keys =
        {
            "rwr_search",
            "rwr_search_repeat",
            "rwr_lock",
            "rwr_launch",
            "rwr_missile_nonar",
            "rwr_missile"
        };

        private RwrAudio _audio;
        private int _index;
        private float _nextAt;

        internal void Configure(RwrAudio audio)
        {
            _audio = audio;
            _nextAt = Time.unscaledTime + 2f;
        }

        private void Update()
        {
            if (_audio == null) return;

            float now = Time.unscaledTime;
            if (now < _nextAt) return;

            if (_index >= Keys.Length)
            {
                _audio = null;
                return;
            }

            string key = Keys[_index++];
            float len = _audio.Play(key, 2);
            Debug.Log("[RWR] selftest " + key + " len=" + len.ToString("0.00"));
            _nextAt = now + Mathf.Max(0.5f, len + 0.6f);

            if (_index >= Keys.Length)
            {
                Debug.Log("[RWR] selftest done");
            }
        }
    }
}

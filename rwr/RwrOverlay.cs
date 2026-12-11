using System;
using System.IO;
using Assets.Scripts.Craft;
using Assets.Scripts.Flight;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Draws the RWR / MLWS display.
    ///
    /// Layout, measured off a War Thunder scope at 1080p and kept as plain
    /// constants so the whole instrument scales with one number:
    ///
    ///   ring 1  r = 18 px   small circle, own aircraft
    ///   ring 2  r = 114 px  main scope edge: SRC / TRK / MSL labels live inside
    ///   ring 3  r = 152 px  outer edge; the band between 2 and 3 is the MLWS band
    ///   12 ticks of 11 px (outer) and 8 px (inner), 2 px stroke
    ///   LAUNCH  box 80 x 36 at (0, -174) from the centre
    ///   MISSILE box 90 x 36 at (+114, -174)
    ///
    /// Everything that flashes shares one 2 Hz clock (see <see cref="BlinkOn"/>),
    /// so labels and boxes never beat against each other.
    /// </summary>
    internal sealed class RwrOverlay : MonoBehaviour
    {
        private const float BaseOuterRadius = 152f;
        private const float BaseSecondRadius = 114f;
        private const float BaseCenterRadius = 18f;
        private const float BaseCross = 11f;
        private const float BaseStroke = 2f;
        private const float BaseTickMajor = 11f;
        private const float BaseTickMinor = 8f;
        private const float BaseDetailAlpha = 0.5f;
        private const float BackdropAlpha = 85f / 255f;

        private const float BaseLabelFont = 22f;
        private const float BaseLaunchWidth = 80f;
        private const float BaseMlwsWidth = 90f;
        private const float BaseAnnunciatorX = 114f;
        private const float BaseAnnunciatorY = 174f;
        private const float BaseAnnunciatorHeight = 36f;
        private const float BaseAnnunciatorBorder = 3f;
        private const float BaseAnnunciatorFont = 26f;
        private const float BaseIconSize = 26f;

        private Rwr _rwr;
        private float _scale = 1f;
        // Authored at 1080p. With auto-scale on, the effective multiplier follows
        // screen height, so a 4K panel renders the same apparent size as 1080p.
        private float _userScale = 1f;
        private bool _autoScale = true;
        private int _offsetX;
        private int _offsetY;
        private bool _cockpitOnly = true;
        private bool _enabled = true;
        private bool _sourceNames = true;
        private float _innerRingKm = 9.25f;
        private float _outerRingKm = 74f;
        private float _fontSize = BaseLabelFont;
        private float _fontCondense = 0.7f;
        private float _iconSize = BaseIconSize;
        private Color _color = new Color(0f, 1f, 0f, 1f);

        private string _contactLabel = "MSL";
        private string _mlwsLabel = "MISSILE";
        private string _launchLabel = "LAUNCH";
        private string _lockLabel = "TRK";
        private string _searchLabel = "SRCH";
        private string _unknownLabel = "?";

        private Texture2D _frame;
        private float _frameSize;
        private Texture2D _diamond;
        private Texture2D _icon;
        private string _iconPath;
        private GUIStyle _text;

        /// <summary>Single 2 Hz square wave shared by every flashing element.</summary>
        private static bool BlinkOn
        {
            get { return Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.5f; }
        }

        internal void Configure(Rwr rwr, float scale, bool autoScale, int offsetX, int offsetY,
            bool cockpitOnly,
            bool enabled, bool sourceNames, float innerRingKm, float outerRingKm,
            string colorHex, string contactLabel, string mlwsLabel, string launchLabel, string lockLabel,
            string searchLabel, string unknownLabel, float fontSize, float fontCondense,
            float iconSize, string iconPath)
        {
            _rwr = rwr;
            _userScale = Mathf.Clamp(scale, 0.2f, 3f);
            _autoScale = autoScale;
            _scale = _userScale;
            _offsetX = offsetX;
            _offsetY = offsetY;
            _cockpitOnly = cockpitOnly;
            _enabled = enabled;
            _sourceNames = sourceNames;
            _innerRingKm = Mathf.Max(0.1f, innerRingKm);
            _outerRingKm = Mathf.Max(_innerRingKm + 0.1f, outerRingKm);
            _contactLabel = contactLabel;
            _mlwsLabel = mlwsLabel;
            _launchLabel = launchLabel;
            _lockLabel = lockLabel;
            _searchLabel = searchLabel;
            _unknownLabel = unknownLabel;
            _fontSize = Mathf.Clamp(fontSize, 8f, 64f);
            _fontCondense = Mathf.Clamp(fontCondense, 0.3f, 1.5f);
            _iconSize = Mathf.Clamp(iconSize, 4f, 128f);
            _iconPath = iconPath;

            Color parsed;
            _color = TryParseColor(colorHex, out parsed) ? parsed : new Color(0f, 1f, 0f, 1f);

            if (_frame != null)
            {
                Destroy(_frame);
                _frame = null;
            }

            if (_diamond != null)
            {
                Destroy(_diamond);
                _diamond = null;
            }

            if (_icon != null)
            {
                Destroy(_icon);
                _icon = null;
            }

            LoadIcon();
        }

        private void OnDestroy()
        {
            if (_frame != null) Destroy(_frame);
            if (_diamond != null) Destroy(_diamond);
            if (_icon != null) Destroy(_icon);
        }

        private void OnGUI()
        {
            if (!_enabled || _rwr == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            // Nothing is drawn outside a flight with a player aircraft: the menu,
            // the designer and the load screens all fall through here.
            if (!InFlight()) return;
            if (!InCockpit()) return;
            if (Screen.width < 64 || Screen.height < 64) return;

            _scale = _userScale * (_autoScale
                ? Mathf.Clamp(Screen.height / 1080f, 0.5f, 4f)
                : 1f);
            float s = _scale;
            float outer = BaseOuterRadius * s;
            float second = BaseSecondRadius * s;
            Vector2 center = new Vector2(Screen.width * 0.5f + _offsetX * s,
                Screen.height * 0.5f + _offsetY * s);

            EnsureFrame(outer, second);
            if (_frame == null) return;

            Color old = GUI.color;
            GUI.color = _color;
            GUI.DrawTexture(new Rect(center.x - _frameSize * 0.5f, center.y - _frameSize * 0.5f,
                _frameSize, _frameSize), _frame, ScaleMode.StretchToFill, true);
            GUI.color = old;

            bool blink = BlinkOn;

            DrawContacts(center, outer, second, blink);
            DrawAnnunciators(center, s, blink);
        }

        private void EnsureFrame(float outer, float second)
        {
            float wanted = outer * 2f + 8f;
            if (_frame != null && Mathf.Abs(_frameSize - wanted) < 0.5f) return;

            if (_frame != null) Destroy(_frame);
            _frameSize = wanted;
            _frame = BuildFrame(outer, second);
        }

        // ---- contact labels and MLWS band ------------------------------------

        private void DrawContacts(Vector2 center, float outer, float second, bool blink)
        {
            float s = _scale;
            for (int i = 0; i < _rwr.Threats.Count; i++)
            {
                RwrThreat t = _rwr.Threats[i];
                Vector2 dir = Direction(t.HasBearing ? t.BearingDeg : 0f);

                // MLWS band: the receiver can measure direction only, never range,
                // so every threat sits in the middle of the ring 2..3 band.
                if (t.Mlws)
                {
                    float bandRadius = (second + outer) * 0.5f;
                    DrawIcon(center + dir * bandRadius, center, blink);
                }

                if (!t.Radar)
                {
                    continue;
                }

                // Main scope: labels stay inside ring 2, positioned by range.
                float radius = RadiusFor(t.Distance / 1000f, second);
                Vector2 pos = center + dir * radius;
                string label;
                if (!t.HasBearing)
                {
                    pos = center + new Vector2(0f, BaseCenterRadius * s + 26f * s);
                    label = _unknownLabel;
                }
                else if (t.Kind == RwrThreatKind.Missile)
                {
                    label = _contactLabel;
                }
                else if (t.Kind == RwrThreatKind.Lock)
                {
                    label = _sourceNames && !string.IsNullOrEmpty(t.Source) ? Short(t.Source) : _lockLabel;
                }
                else
                {
                    label = _sourceNames && !string.IsNullOrEmpty(t.Source) ? Short(t.Source) : _searchLabel;
                }

                // A de-locked contact keeps full opacity at the instant the seeker
                // drops it, then fades out over FadeSeconds; it never blinks.
                float alpha = t.Blink && !blink ? 0.25f : 1f;
                alpha *= Mathf.Clamp01(t.Alpha);
                Text(pos, label, alpha);
            }
        }

        private void DrawAnnunciators(Vector2 center, float s, bool blink)
        {
            if (_rwr.LaunchWarning)
            {
                Box(center, 0f, BaseLaunchWidth, s, _launchLabel, blink ? 1f : 0.25f);
            }

            if (_rwr.MlwsActive)
            {
                Box(center, BaseAnnunciatorX, BaseMlwsWidth, s, _mlwsLabel, blink ? 1f : 0.25f);
            }
        }

        private void Box(Vector2 center, float offsetX, float width, float s, string text, float alpha)
        {
            float w = width * s;
            float h = BaseAnnunciatorHeight * s;
            float cx = center.x + offsetX * s;
            float cy = center.y - BaseAnnunciatorY * s;
            Rect rect = new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h);

            float border = BaseAnnunciatorBorder * s;
            Color old = GUI.color;
            GUI.color = new Color(_color.r, _color.g, _color.b, _color.a * alpha);
            Fill(new Rect(rect.x, rect.y, rect.width, border));
            Fill(new Rect(rect.x, rect.yMax - border, rect.width, border));
            Fill(new Rect(rect.x, rect.y, border, rect.height));
            Fill(new Rect(rect.xMax - border, rect.y, border, rect.height));
            GUI.color = old;

            // Shrink the wording until it clears the border: the box is a fixed
            // 80/90 px frame, but the label can be any text the user typed.
            float fitted = FitFont(text, w - 2f * border - 6f * s, BaseAnnunciatorFont * s);
            Text(new Vector2(cx, cy), text, alpha, fitted / Mathf.Max(0.01f, s));
        }

        /// <summary>
        /// Largest font size (in scaled pixels) at which <paramref name="text"/>
        /// still fits <paramref name="maxWidth"/> after the horizontal squeeze.
        /// </summary>
        private float FitFont(string text, float maxWidth, float start)
        {
            if (_text == null)
            {
                MakeStyle();
            }

            float size = start;
            while (size > 6f)
            {
                _text.fontSize = Mathf.RoundToInt(size);
                float width = _text.CalcSize(new GUIContent(text)).x * _fontCondense;
                if (width <= maxWidth)
                {
                    break;
                }

                size -= 1f;
            }

            return Mathf.Max(6f, size);
        }

        /// <summary>
        /// Draws the MLWS icon at <paramref name="at"/>, rotated so its nose points at
        /// <paramref name="towards"/> (the scope centre) whatever the bearing is.
        /// </summary>
        private void DrawIcon(Vector2 at, Vector2 towards, bool blink)
        {
            float alpha = blink ? 1f : 0.25f;
            Color old = GUI.color;
            GUI.color = new Color(_color.r, _color.g, _color.b, _color.a * alpha);

            // The artwork points up (nose at -Y). Rotating by theta maps "up" to
            // (sin theta, -cos theta), so solve for the vector we want it to face.
            Vector2 toCentre = towards - at;
            float theta = Mathf.Atan2(toCentre.x, -toCentre.y) * Mathf.Rad2Deg;

            Matrix4x4 oldMatrix = GUI.matrix;
            if (toCentre.sqrMagnitude > 0.0001f)
            {
                GUIUtility.RotateAroundPivot(theta, at);
            }

            if (_icon != null)
            {
                float size = _iconSize * _scale;
                GUI.DrawTexture(new Rect(at.x - size * 0.5f, at.y - size * 0.5f, size, size),
                    _icon, ScaleMode.ScaleToFit, true);
            }
            else if (_diamond != null)
            {
                GUI.DrawTexture(new Rect(at.x - _diamond.width * 0.5f, at.y - _diamond.height * 0.5f,
                    _diamond.width, _diamond.height), _diamond);
            }
            else
            {
                // Built-in fallback: a square rotated 45 degrees is the diamond.
                float half = 5.5f * _scale;
                GUIUtility.RotateAroundPivot(45f, at);
                GUI.DrawTexture(new Rect(at.x - half, at.y - half, half * 2f, half * 2f),
                    Texture2D.whiteTexture);
            }

            GUI.matrix = oldMatrix;
            GUI.color = old;
        }

        private void MakeStyle()
        {
            if (_text != null)
            {
                return;
            }

            _text = new GUIStyle(GUI.skin.label);
            _text.alignment = TextAnchor.MiddleCenter;
            _text.fontStyle = FontStyle.Bold;
            _text.clipping = TextClipping.Overflow;
            _text.richText = false;
        }

        private void Text(Vector2 pos, string text, float alpha)
        {
            Text(pos, text, alpha, _fontSize);
        }

        /// <summary>
        /// One label, one size, squeezed horizontally about its own centre. The
        /// matrix is built right-to-left: move the origin to the label, squeeze,
        /// move back — squeezing about the screen origin would push the whole
        /// scope sideways.
        /// </summary>
        private void Text(Vector2 pos, string text, float alpha, float fontSize)
        {
            MakeStyle();

            _text.fontSize = Mathf.RoundToInt(fontSize * _scale);
            _text.normal.textColor = new Color(_color.r, _color.g, _color.b, _color.a * alpha);

            Matrix4x4 old = GUI.matrix;
            if (Mathf.Abs(_fontCondense - 1f) > 0.01f)
            {
                Matrix4x4 back = Matrix4x4.TRS(new Vector3(pos.x, 0f, 0f), Quaternion.identity, Vector3.one);
                Matrix4x4 squeeze = Matrix4x4.Scale(new Vector3(_fontCondense, 1f, 1f));
                Matrix4x4 toOrigin = Matrix4x4.TRS(new Vector3(-pos.x, 0f, 0f), Quaternion.identity, Vector3.one);
                GUI.matrix = old * back * squeeze * toOrigin;
            }

            GUI.Label(new Rect(pos.x - 160f, pos.y - 20f, 320f, 40f), text, _text);
            GUI.matrix = old;
        }

        private static void Fill(Rect rect)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }

        // ---- geometry --------------------------------------------------------

        /// <summary>Bearing to screen direction: 0 degrees is up, clockwise.</summary>
        private static Vector2 Direction(float bearingDeg)
        {
            float rad = bearingDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
        }

        /// <summary>
        /// Range to radius on the main scope: 0..inner km fills ring 1, inner..outer
        /// km fills the space up to ring 2, and nothing is ever drawn past ring 2.
        /// </summary>
        private float RadiusFor(float dKm, float second)
        {
            float r1 = BaseCenterRadius * 2f * _scale;
            float span = Mathf.Max(0.001f, _outerRingKm - _innerRingKm);
            float r = dKm <= _innerRingKm
                ? r1 * (dKm / Mathf.Max(0.001f, _innerRingKm))
                : r1 + (second - r1) * ((dKm - _innerRingKm) / span);

            // A contact never creeps into the centre: once it reaches the small
            // cross circle it stops there and only the bearing keeps moving.
            float min = BaseCenterRadius * _scale;
            return Mathf.Clamp(r, min, second);
        }

        /// <summary>True only inside a flight scene with a live player aircraft.</summary>
        private bool InFlight()
        {
            if (Assets.Scripts.Game.Instance == null || Assets.Scripts.Game.Instance.SceneManager == null)
            {
                return false;
            }

            if (!Assets.Scripts.Game.Instance.SceneManager.InFlightScene)
            {
                return false;
            }

            try
            {
                FlightSceneScript scene = FlightSceneScript.Instance;
                return scene != null && scene.LocalPlayer != null && scene.LocalPlayer.Aircraft != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool InCockpit()
        {
            if (!_cockpitOnly) return true;
            Camera camera = Camera.main;
            if (camera == null) return false;

            try
            {
                FlightSceneScript scene = FlightSceneScript.Instance;
                if (scene == null || scene.LocalPlayer == null) return false;
                AircraftScript craft = scene.LocalPlayer.Aircraft;
                if (craft == null) return false;
                return camera.transform.IsChildOf(craft.transform);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string Short(string source)
        {
            if (string.IsNullOrEmpty(source)) return "?";
            return source.Length <= 6 ? source : source.Substring(0, 6);
        }

        private static bool TryParseColor(string hex, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(hex)) return false;

            string value = hex.Trim();
            if (value.StartsWith("#", StringComparison.Ordinal)) value = value.Substring(1);
            if (value.Length != 6 && value.Length != 8) return false;

            int r, g, b, a = 255;
            if (!int.TryParse(value.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out r)) return false;
            if (!int.TryParse(value.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out g)) return false;
            if (!int.TryParse(value.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out b)) return false;
            if (value.Length == 8
                && !int.TryParse(value.Substring(6, 2), System.Globalization.NumberStyles.HexNumber, null, out a)) return false;

            color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
            return true;
        }

        private void LoadIcon()
        {
            string path = string.IsNullOrEmpty(_iconPath)
                ? Path.Combine(BepInEx.Paths.PluginPath, "SP2RealAlerts", "rwr", "approach.png")
                : _iconPath;
            if (!Path.IsPathRooted(path))
            {
                path = Path.Combine(BepInEx.Paths.PluginPath, path);
            }

            try
            {
                if (!File.Exists(path)) return;
                Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(File.ReadAllBytes(path))) return;
                texture.filterMode = FilterMode.Bilinear;
                _icon = texture;
            }
            catch (Exception)
            {
                _icon = null;
            }
        }

        // ---- frame rasterisation --------------------------------------------

        /// <summary>
        /// The rings, ticks, cross and dark disc never change, so they are baked
        /// once into one texture and blitted in a single call. Coverage is computed
        /// analytically per pixel, which is what makes the circles look round
        /// instead of stair-stepped.
        /// </summary>
        private Texture2D BuildFrame(float outer, float second)
        {
            float s = _scale;
            float pad = 4f;
            int size = Mathf.CeilToInt((outer + pad) * 2f);
            float c = size * 0.5f;

            float stroke = BaseStroke * s;
            // Ring()/Bar()/Tick() take a half-width: a 2 px line is +/- 1 px.
            float half = stroke * 0.5f;
            float thin = Mathf.Max(0.5f, stroke * 0.25f);
            float centerR = BaseCenterRadius * s;
            float cross = BaseCross * s;
            float major = BaseTickMajor * s;
            float minor = BaseTickMinor * s;
            float detailAlpha = BaseDetailAlpha;

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - c;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    float rings = Mathf.Max(Ring(d, outer, half), Mathf.Max(Ring(d, second, half), Ring(d, centerR, thin)));
                    float detail = Mathf.Max(Bar(dx, dy, cross, half), Bar(dy, dx, cross, half));

                    for (int k = 0; k < 12; k++)
                    {
                        float angle = k * 30f * Mathf.Deg2Rad;
                        float ux = Mathf.Sin(angle);
                        float uy = -Mathf.Cos(angle);
                        float along = dx * ux + dy * uy;
                        float perp = -dx * uy + dy * ux;
                        // Every outer tick is the same length; the inner ring's are shorter.
                        float outerTick = Tick(along, perp, outer, major, half);
                        float innerTick = Tick(along, perp, second, minor, half);
                        detail = Mathf.Max(detail, Mathf.Max(outerTick, innerTick));
                    }

                    float ink = Mathf.Max(rings, detail * detailAlpha);

                    // Dark disc behind the scope: alpha at the rim, solid ink for
                    // the drawn line work.
                    float edge = Mathf.Clamp01(outer + 0.5f - d);
                    float alpha = Mathf.Max(BackdropAlpha * edge, ink);
                    byte shade = (byte)(Mathf.Clamp01(ink) * 255f);
                    pixels[y * size + x] = new Color32(shade, shade, shade, (byte)(Mathf.Clamp01(alpha) * 255f));
                }
            }

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static float Ring(float d, float radius, float width)
        {
            return Mathf.Clamp01(width + 0.5f - Mathf.Abs(d - radius));
        }

        private static float Bar(float along, float perp, float halfLength, float width)
        {
            return Mathf.Clamp01(Mathf.Min(halfLength + 0.5f - Mathf.Abs(along), width + 0.5f - Mathf.Abs(perp)));
        }

        private static float Tick(float along, float perp, float radius, float length, float width)
        {
            float inner = radius - length;
            return Mathf.Clamp01(Mathf.Min(Mathf.Min(along - inner + 0.5f, radius + 0.5f - along), width + 0.5f - Mathf.Abs(perp)));
        }
    }
}

using System;
using System.Xml.Linq;
using Assets.Scripts.Craft.Parts;
using Assets.Scripts.Craft.Parts.Modifiers;
using Assets.Scripts.Design.PartProperties.Attributes;
using Assets.Scripts.Design.UI.PartProperties;
using UnityEngine;

namespace SP2RealAlerts
{
    [PartModifierDesignerHeader("Alert Unit")]
    public class AlertUnitData : PartModifierData
    {
        private static readonly string[] PresetLabels =
        {
            "Military US", "Military CN", "Military RU"
        };

        private static readonly string[] PresetIds =
        {
            "military-us", "military-cn", "military-ru"
        };

        private static readonly string[] GroupOptions =
        {
            "0", "1", "2", "3", "4", "5", "6", "7", "8"
        };

        [DesignerPropertyDropdown(new[]
        {
            "Military US", "Military CN", "Military RU"
        }, Label = "Preset", Order = 1)]
        private string _preset = "Military CN";

        [DesignerPropertyDropdown(new[]
        {
            "0", "1", "2", "3", "4", "5", "6", "7", "8"
        }, Label = "Activate Group", Order = 2, AllowFunkyInput = true)]
        private string _activateGroup = "8";

        [DesignerPropertyDropdown(new[]
        {
            "0", "1", "2", "3", "4", "5", "6", "7", "8"
        }, Label = "RWR Activate Group", Order = 3, AllowFunkyInput = true)]
        private string _rwrGroup = "8";

        [DesignerPropertyDropdown(new[]
        {
            "0", "1", "2", "3", "4", "5", "6", "7", "8"
        }, Label = "Test Activate Group", Order = 4, AllowFunkyInput = true)]
        private string _testGroup = "0";

        [DesignerPropertySlider(0f, 2500f, 50, Label = "Terrain Warn (ft, 0 = preset)", Order = 10)]
        private float _warnHeightFt;

        [DesignerPropertySlider(0f, 90f, 18, Label = "Look Ahead (s, 0 = preset)", Order = 11)]
        private float _lookAhead;

        [DesignerPropertySlider(0f, 60f, 12, Label = "Caution TTI (s, 0 = preset)", Order = 12)]
        private float _cautionTti;

        [DesignerPropertySlider(0f, 40f, 8, Label = "Warning TTI (s, 0 = preset)", Order = 13)]
        private float _warningTti;

        [DesignerPropertySlider(0f, 12f, 24, Label = "Gradient Floor (deg, 0 = preset)", Order = 14)]
        private float _thetaFloor;

        [DesignerPropertySlider(0f, 600f, 24, Label = "Corridor Width (m, 0 = preset)", Order = 15)]
        private float _corridor;

        [DesignerPropertySlider(0f, 500f, 40, Label = "Overspeed (kt, 0 = preset)", Order = 16)]
        private float _overspeed;

        [DesignerPropertySlider(0f, 1000f, 20, Label = "Minimums (ft, 0 = preset)", Order = 17)]
        private float _minimums;

        [DesignerPropertyDropdown(new[] { "No", "Yes" }, Label = "Altitude Callouts", Order = 18)]
        private string _callouts = "Yes";

        [DesignerPropertyDropdown(new[] { "No", "Yes" }, Label = "AP Disconnect", Order = 19)]
        private string _apDisconnect = "Yes";

        [DesignerPropertyDropdown(new[] { "No", "Yes" }, Label = "Directional RWR", Order = 20)]
        private string _directionalRwr = "Yes";

        [DesignerPropertySlider(0f, 10000f, 20, Label = "RWR Range (m, 0 = preset)", Order = 21)]
        private float _rwrRange;

        public bool IsMilitary =>
            !string.IsNullOrEmpty(PresetId) && PresetId.StartsWith("military", StringComparison.Ordinal);

        public string PresetLabel
        {
            get
            {
                for (int i = 0; i < PresetLabels.Length; i++)
                {
                    if (PresetLabels[i] == _preset)
                    {
                        return _preset;
                    }
                }

                return PresetLabels[0];
            }
        }

        public string PresetId
        {
            get
            {
                for (int i = 0; i < PresetLabels.Length; i++)
                {
                    if (PresetLabels[i] == _preset)
                    {
                        return PresetIds[i];
                    }
                }

                return PresetIds[0];
            }
        }

        public string ActivateGroup =>
            string.IsNullOrEmpty(_activateGroup) ? "0" : _activateGroup;

        public string RwrGroup =>
            string.IsNullOrEmpty(_rwrGroup) ? "0" : _rwrGroup;

        public string TestGroup =>
            string.IsNullOrEmpty(_testGroup) ? "0" : _testGroup;

        public bool Callouts => _callouts == "Yes";
        public bool ApDisconnect => _apDisconnect == "Yes";
        public bool DirectionalRwr => _directionalRwr == "Yes";
        public float RwrRangeM => _rwrRange > 0f ? _rwrRange : 2500f;

        internal AlertPreset BuildPreset()
        {
            AlertPreset p = PresetStore.Find(PresetId).Clone();

            if (!AlertProfileRegistry.Accepts(p.Id))
            {
                p = PresetStore.Find(AlertProfileRegistry.DefaultPresetId).Clone();
            }

            if (_warnHeightFt > 0f) p.WarnHeightFt = _warnHeightFt;
            if (_lookAhead > 0f) p.LookAheadSeconds = _lookAhead;
            if (_cautionTti > 0f) p.CautionTtiSeconds = _cautionTti;
            if (_warningTti > 0f) p.WarningTtiSeconds = _warningTti;
            if (_thetaFloor > 0f) p.ThetaFloorDeg = _thetaFloor;
            if (_corridor > 0f) p.CorridorHalfWidthM = _corridor;
            if (_overspeed > 0f) p.OverSpeedIasKt = _overspeed;
            if (_minimums > 0f) p.MinimumsFt = _minimums;

            if (IsMilitary)
            {
                p.OverSpeedIasKt = 0f;
            }

            p.CalloutsEnabled = !IsMilitary && Callouts;
            p.ApDisconnectEnabled = !IsMilitary && ApDisconnect;
            p.DirectionalRwr = IsMilitary && DirectionalRwr;
            return p;
        }

        public override Func<bool> GetGenericDesignerPropertyVisibilityCallback(IConfigurableProperty property)
        {
            string name = property != null && property.Member != null ? property.Member.Name : null;

            if (name == "_rwrGroup" || name == "_directionalRwr" || name == "_rwrRange")
            {
                return () => IsMilitary;
            }

            if (name == "_minimums" || name == "_callouts" || name == "_apDisconnect" || name == "_overspeed")
            {
                return () => !IsMilitary;
            }

            return null;
        }

        public AlertUnitData(XElement element) : base(element)
        {
        }

        public override PartModifierScript Initialize(
            GameObject parentGameObject,
            PartData.PartCreationInfo partCreationInfo,
            Assets.Scripts.Craft.AircraftScript aircraftScript)
        {
            AlertUnitScript script = parentGameObject.GetComponent<AlertUnitScript>();
            if (script == null)
            {
                script = parentGameObject.AddComponent<AlertUnitScript>();
            }

            script.Data = this;
            return script;
        }

        public override XElement GenerateStateXml()
        {
            XElement e = base.GenerateStateXml();
            e.SetAttributeValue("preset", PresetLabel);
            e.SetAttributeValue("activateGroup", ActivateGroup);
            e.SetAttributeValue("rwrGroup", RwrGroup);
            e.SetAttributeValue("testGroup", TestGroup);
            e.SetAttributeValue("warnHeightFt", _warnHeightFt);
            e.SetAttributeValue("lookAhead", _lookAhead);
            e.SetAttributeValue("cautionTti", _cautionTti);
            e.SetAttributeValue("warningTti", _warningTti);
            e.SetAttributeValue("thetaFloor", _thetaFloor);
            e.SetAttributeValue("corridor", _corridor);
            e.SetAttributeValue("overspeed", _overspeed);
            e.SetAttributeValue("minimums", _minimums);
            e.SetAttributeValue("callouts", _callouts);
            e.SetAttributeValue("apDisconnect", _apDisconnect);
            e.SetAttributeValue("directionalRwr", _directionalRwr);
            e.SetAttributeValue("rwrRange", _rwrRange);
            return e;
        }

        internal void LoadState(XElement stateElement)
        {
            if (stateElement == null)
            {
                return;
            }

            string preset = (string)stateElement.Attribute("preset");
            if (!string.IsNullOrEmpty(preset))
            {
                _preset = preset;
            }

            _activateGroup = (string)stateElement.Attribute("activateGroup") ?? _activateGroup;
            _rwrGroup = (string)stateElement.Attribute("rwrGroup") ?? _rwrGroup;
            _testGroup = (string)stateElement.Attribute("testGroup") ?? _testGroup;

            _warnHeightFt = ReadFloat(stateElement, "warnHeightFt", _warnHeightFt);
            _lookAhead = ReadFloat(stateElement, "lookAhead", _lookAhead);
            _cautionTti = ReadFloat(stateElement, "cautionTti", _cautionTti);
            _warningTti = ReadFloat(stateElement, "warningTti", _warningTti);
            _thetaFloor = ReadFloat(stateElement, "thetaFloor", _thetaFloor);
            _corridor = ReadFloat(stateElement, "corridor", _corridor);
            _overspeed = ReadFloat(stateElement, "overspeed", _overspeed);
            _minimums = ReadFloat(stateElement, "minimums", _minimums);
            _rwrRange = ReadFloat(stateElement, "rwrRange", _rwrRange);

            _callouts = (string)stateElement.Attribute("callouts") ?? _callouts;
            _apDisconnect = (string)stateElement.Attribute("apDisconnect") ?? _apDisconnect;
            _directionalRwr = (string)stateElement.Attribute("directionalRwr") ?? _directionalRwr;
        }

        private static float ReadFloat(XElement element, string name, float fallback)
        {
            XAttribute a = element.Attribute(name);
            if (a == null)
            {
                return fallback;
            }

            float v;
            return float.TryParse(a.Value, out v) ? v : fallback;
        }
    }

    public class AlertUnitScript : PartModifierScript
    {
        public AlertUnitData Data;

        private Func<bool> _alerts;
        private Func<bool> _rwr;
        private Func<bool> _test;
        private bool _resolved;

        private void Ensure()
        {
            if (_resolved || Data == null)
            {
                return;
            }

            _resolved = true;
            try
            {
                var aircraft = PartScript != null ? PartScript.Aircraft : null;
                if (aircraft != null && aircraft.Controls != null)
                {
                    _alerts = aircraft.Controls.GetActivatorGetter(Data.ActivateGroup, PartScript);
                    _rwr = aircraft.Controls.GetActivatorGetter(Data.RwrGroup, PartScript);
                    _test = aircraft.Controls.GetActivatorGetter(Data.TestGroup, PartScript);
                }
            }
            catch
            {
                _alerts = null;
                _rwr = null;
                _test = null;
            }
        }

        public bool AlertsActive
        {
            get
            {
                Ensure();
                return _alerts != null && _alerts();
            }
        }

        public bool RwrActive
        {
            get
            {
                Ensure();
                return _rwr != null && _rwr();
            }
        }

        public bool TestActive
        {
            get
            {
                Ensure();
                return _test != null && _test();
            }
        }
    }
}

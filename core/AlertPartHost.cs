using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Assets.Scripts.Craft;
using Assets.Scripts.Craft.Parts;
using Assets.Scripts.Craft.Parts.Modifiers;
using Assets.Scripts.Design;
using Assets.Scripts.Design.UI.PartProperties;
using Assets.Scripts.Flight;
using HarmonyLib;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Registers the Alert Unit part and feeds its preset / activation groups into
    /// <see cref="AlertGate"/>. Lives in the same DLL as the alert engine now.
    /// </summary>
    internal static class AlertPartHost
    {
        // The legacy custom part type is kept registered so old craft files still
        // load on modded clients. New units use a stock part as the carrier plus
        // an AlertUnit.State marker, so unmodded clients can load the craft too.
        internal const string LegacyPartTypeId = "AlertUnit-1";
        internal const string CarrierPartId = "Label-1";
        internal const string PartName = "Alert Unit";
        internal const string MarkerElement = "AlertUnit.State";
        private const string LegacySourcePartId = "Block-1";

        private static bool _init;
        private static bool _registerTried;
        private static bool _xmlRegistered;
        private static float _timer;
        private static float _designerNext;
        private static bool _lastTestActive;
        private static bool _legacyWarned;

        internal static void RegisterFromXml(PartTypeList list, string xml)
        {
            if (list == null || _xmlRegistered || string.IsNullOrEmpty(xml))
            {
                return;
            }

            try
            {
                XElement root = XDocument.Parse(xml).Root;
                if (root == null)
                {
                    return;
                }

                XElement src = root.Elements("PartType")
                    .FirstOrDefault(e => (string)e.Attribute("id") == LegacySourcePartId);
                if (src == null)
                {
                    return;
                }

                XElement clone = new XElement(src);
                clone.SetAttributeValue("id", LegacyPartTypeId);
                clone.SetAttributeValue("name", PartName);
                clone.SetAttributeValue("combineMeshes", false);

                XElement mods = clone.Element("Modifiers");
                if (mods != null)
                {
                    mods.Remove();
                }

                list.LoadModPart(clone, null);
                _xmlRegistered = true;
                Plugin.Log.LogInfo("Alert Unit legacy part registered (" + LegacyPartTypeId + ")");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("alert part XML registration: " + e.Message);
            }
        }

        internal static void Init()
        {
            if (_init)
            {
                return;
            }

            _init = true;

            try
            {
                GenericPartPropertiesScript.NeedsPartPropertiesScript(typeof(AlertUnitData));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("alert part property registration: " + e.Message);
            }

            Plugin.Log.LogInfo("Alert Unit carrier: " + CarrierPartId + " + " + MarkerElement);

            try
            {
                MethodInfo target = typeof(PartType).GetMethod("CreateModifiers",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo postfix = typeof(CreateModifiersPatch).GetMethod("Postfix",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

                if (target != null && postfix != null)
                {
                    new Harmony("com.sp2.realalerts.alertpart").Patch(
                        target, postfix: new HarmonyMethod(postfix));
                    Plugin.Log.LogInfo("Alert Unit CreateModifiers patched");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("alert part harmony: " + e.Message);
            }
        }

        internal static void Tick()
        {
            if (Time.unscaledTime >= _designerNext)
            {
                _designerNext = Time.unscaledTime + 1f;
                EnsureDesignerEntry();
            }

            if (!_registerTried && !_xmlRegistered)
            {
                TryRegisterPart();
            }

            _timer -= Time.deltaTime;
            if (_timer > 0f)
            {
                return;
            }

            _timer = 0.2f;

            try
            {
                Scan();
            }
            catch (Exception e)
            {
                AlertGate.Clear();
                Plugin.Log.LogWarning("alert part scan: " + e.Message);
            }
        }

        private static void EnsureDesignerEntry()
        {
            Assets.Scripts.Game game = Assets.Scripts.Game.Instance;
            if (game == null || game.CachedDesignerParts == null)
            {
                return;
            }

            List<DesignerPart> cached = game.CachedDesignerParts.Parts;
            for (int i = 0; i < cached.Count; i++)
            {
                if (IsAlertEntry(cached[i]))
                {
                    AddToOpenDesigner(cached[i]);
                    return;
                }
            }

            DesignerPart source = null;
            for (int i = 0; i < cached.Count; i++)
            {
                DesignerPart p = cached[i];
                if (p == null || p.AssemblyElement == null)
                {
                    continue;
                }

                foreach (XElement e in p.AssemblyElement.Descendants("Part"))
                {
                    if ((string)e.Attribute("partType") == CarrierPartId)
                    {
                        source = p;
                        break;
                    }
                }

                if (source != null)
                {
                    break;
                }
            }

            if (source == null)
            {
                Plugin.Log.LogWarning("Alert Unit: no " + CarrierPartId + " designer part found");
                return;
            }

            XElement assembly = new XElement(source.AssemblyElement);
            bool replaced = false;

            foreach (XElement e in assembly.Descendants("Part"))
            {
                if ((string)e.Attribute("partType") != CarrierPartId)
                {
                    continue;
                }

                // Keep the vanilla part type. Unmodded clients load this as a
                // normal block; the AlertUnit.State marker is simply ignored.
                e.SetAttributeValue("name", PartName);
                e.SetAttributeValue("id",
                    (2000000000 + UnityEngine.Random.Range(1, 1000000)).ToString());
                e.SetAttributeValue("massScale", "0");
                e.SetAttributeValue("dragScale", "0");
                e.SetAttributeValue("disableAircraftCollisions", "true");
                e.Elements(MarkerElement).Remove();

                // Label is a massless, drag-free stock part with
                // combineMeshes=false, so StylePart can hide its renderer
                // without touching a combined aircraft mesh.
                XElement label = e.Element("Label.State");
                if (label == null)
                {
                    label = new XElement("Label.State");
                    e.Add(label);
                }

                label.SetAttributeValue("designText", "ALERT");
                label.SetAttributeValue("fontSize", "0.4");
                label.SetAttributeValue("width", "0.8");
                label.SetAttributeValue("height", "0.25");
                label.SetAttributeValue("outlineWidth", "0");
                label.SetAttributeValue("emissionDay", "0");
                label.SetAttributeValue("emissionNight", "0");

                e.Add(BuildMarkerState());
                replaced = true;
                break;
            }

            if (!replaced)
            {
                return;
            }

            DesignerPart entry = new DesignerPart
            {
                Name = PartName,
                Category = string.IsNullOrEmpty(Plugin.DesignerCategory.Value)
                    ? source.Category
                    : Plugin.DesignerCategory.Value,
                Description = "GPWS / TAWS alert unit",
                Icon = string.IsNullOrEmpty(source.Icon) ? "PartIconBlock1x1" : source.Icon,
                AssemblyElement = assembly,
                Header = source.Header,
                StudioScale = source.StudioScale > 0f ? source.StudioScale : 2.5f,
                StudioOffset = source.StudioOffset,
                StudioRotation = source.StudioRotation
            };

            cached.Add(entry);
            AddToOpenDesigner(entry);
            Plugin.Log.LogInfo("Alert Unit added to designer parts (" + entry.Category + ")");
        }

        private static bool IsAlertEntry(DesignerPart part)
        {
            if (part == null)
            {
                return false;
            }

            if (part.Name == PartName)
            {
                return true;
            }

            if (part.AssemblyElement == null)
            {
                return false;
            }

            foreach (XElement e in part.AssemblyElement.Descendants("Part"))
            {
                if (e.Element(MarkerElement) != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static XElement BuildMarkerState()
        {
            AlertUnitData data = new AlertUnitData(new XElement("AlertUnit"));
            return data.GenerateStateXml();
        }

        private static void AddToOpenDesigner(DesignerPart entry)
        {
            Designer designer = Designer.Instance;
            if (designer == null || designer.PartList == null || designer.PartList.Parts == null)
            {
                return;
            }

            List<DesignerPart> parts = designer.PartList.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] != null && parts[i].Name == PartName)
                {
                    return;
                }
            }

            parts.Add(entry);
        }

        private static void TryRegisterPart()
        {
            Assets.Scripts.Game game = Assets.Scripts.Game.Instance;
            if (game == null || game.PartTypes == null)
            {
                return;
            }

            _registerTried = true;

            if (_xmlRegistered)
            {
                return;
            }

            try
            {
                XElement root = XDocument.Parse(game.ResourceLoader.LoadText("Data/Parts/PartTypes")).Root;
                XElement src = root.Elements("PartType")
                    .FirstOrDefault(e => (string)e.Attribute("id") == LegacySourcePartId);

                if (src == null)
                {
                    Plugin.Log.LogWarning("alert part source not found: " + LegacySourcePartId);
                    return;
                }

                XElement clone = new XElement(src);
                clone.SetAttributeValue("id", LegacyPartTypeId);
                clone.SetAttributeValue("name", PartName);
                clone.SetAttributeValue("combineMeshes", false);

                XElement mods = clone.Element("Modifiers");
                if (mods != null)
                {
                    mods.Remove();
                }

                game.PartTypes.LoadModPart(clone, null);
                Plugin.Log.LogInfo("Alert Unit legacy part registered (" + LegacyPartTypeId + ")");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("alert part register: " + e.Message);
            }
        }

        private static void Scan()
        {
            AircraftScript local = null;
            if (FlightSceneScript.Instance != null && FlightSceneScript.Instance.LocalPlayer != null)
            {
                local = FlightSceneScript.Instance.LocalPlayer.Aircraft;
            }

            if (local == null || local.Parts == null)
            {
                _lastTestActive = false;
                AlertGate.NoPart();
                return;
            }

            AlertUnitData unit = null;
            AlertUnitScript script = null;
            int activeCount = 0;
            int partCount = 0;

            for (int p = 0; p < local.Parts.Count; p++)
            {
                PartData part = local.Parts[p];
                if (part == null || part.PartScript == null || part.PartType == null)
                {
                    continue;
                }

                bool legacy = part.PartType.PartTypeId == LegacyPartTypeId;
                if (legacy && !_legacyWarned)
                {
                    _legacyWarned = true;
                    Plugin.Log.LogWarning("Alert Unit: legacy AlertUnit-1 part found; "
                        + "remove and re-place it for unmodded compatibility.");
                }

                AlertUnitData data = null;
                bool hasUnit = part.TryGetModifier<AlertUnitData>(out data) && data != null;

                if (!hasUnit)
                {
                    // Legacy custom part, or a carrier saved by an unmodded
                    // client (which drops the marker but keeps the name).
                    bool carrier = part.PartType.PartTypeId == CarrierPartId
                        && string.Equals(part.Name, PartName, StringComparison.Ordinal);

                    if (!legacy && !carrier)
                    {
                        continue;
                    }

                    data = EnsureModifier(part, local);
                    if (data == null)
                    {
                        continue;
                    }
                }

                partCount++;
                StylePart(part, true);

                AlertUnitScript s = part.PartScript.GetComponent<AlertUnitScript>();
                if (s == null)
                {
                    s = part.PartScript.gameObject.AddComponent<AlertUnitScript>();
                    s.Data = data;
                }

                if (s.AlertsActive)
                {
                    activeCount++;
                    unit = data;
                    script = s;
                }
            }

            if (partCount == 0)
            {
                _lastTestActive = false;
                AlertGate.NoPart();
                return;
            }

            if (activeCount != 1 || unit == null)
            {
                _lastTestActive = false;
                AlertGate.Inactive();
                return;
            }

            AlertGate.Submit(unit.BuildPreset(), true, script.RwrActive, unit.RwrRangeM);

            bool test = script.TestActive;
            if (test && !_lastTestActive)
            {
                Plugin.VoiceInstance.PlayTest(unit.BuildPreset());
            }

            _lastTestActive = test;
        }

        private static AlertUnitData EnsureModifier(PartData part, AircraftScript craft)
        {
            AlertUnitData data;
            bool exists = part.TryGetModifier<AlertUnitData>(out data) && data != null;

            if (!exists)
            {
                data = new AlertUnitData(new XElement("AlertUnit"));
                data.Part = part;
                part.RegisterModifier(data);
            }

            if (part.PartScript == null || part.PartScript.GetComponent<AlertUnitScript>() != null)
            {
                return data;
            }

            // The game only initialises modifiers it created itself. A modifier
            // appended by the CreateModifiers postfix (or registered at runtime)
            // must also get its script registered, or the craft fails to load.
            try
            {
                PartModifierScript script = data.Initialize(
                    part.PartScript.gameObject,
                    part.PartCreationInfoUsedForInitialization,
                    craft);

                if (script != null)
                {
                    data.InitVariables(script);
                    part.PartScript.RegisterModifier(script, scriptOnly: true);
                    script.Initialize(data, part.PartScript);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("alert part attach: " + e.Message);
            }

            return data;
        }

        private static void StylePart(PartData part, bool inFlight)
        {
            // Only toggle visibility/collision. Do NOT scale or repaint the part:
            // changing its transform can move the cockpit camera on some crafts.
            Transform t = part.PartScript.transform;

            Renderer[] renderers = t.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].enabled = !inFlight;
                }
            }

            Collider[] colliders = t.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    colliders[i].enabled = !inFlight;
                }
            }
        }
    }

    /// <summary>
    /// The carrier is a stock Label. LabelScript destroys its whole part in
    /// flight when DesignText is empty, so make sure an Alert Unit never loads
    /// with a blank label, even if the craft XML was edited elsewhere.
    /// </summary>
    [HarmonyPatch(typeof(PartData), nameof(PartData.Initialize))]
    internal static class PartDataInitializePatch
    {
        private static void Prefix(XElement element)
        {
            if (element == null)
            {
                return;
            }

            XElement marker = element.Element(AlertPartHost.MarkerElement);
            bool carrier = (string)element.Attribute("partType") == AlertPartHost.CarrierPartId
                && string.Equals((string)element.Attribute("name"), AlertPartHost.PartName,
                    StringComparison.Ordinal);

            if (marker == null && !carrier)
            {
                return;
            }

            XElement label = element.Element("Label.State");
            if (label == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace((string)label.Attribute("designText")))
            {
                label.SetAttributeValue("designText", "ALERT");
            }
        }
    }

    [HarmonyPatch(typeof(PartTypeList), nameof(PartTypeList.LoadXml))]
    internal static class LoadXmlPatch
    {
        private static void Postfix(PartTypeList __instance, string xml)
        {
            AlertPartHost.RegisterFromXml(__instance, xml);
        }
    }



    internal static class CreateModifiersPatch
    {
        internal static void Postfix(PartType __instance, object[] __args)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }

                XElement partElement = null;
                PartData part = null;
                List<PartModifierData> mods = null;

                if (__args != null)
                {
                    for (int i = 0; i < __args.Length; i++)
                    {
                        XElement e = __args[i] as XElement;
                        if (e != null)
                        {
                            partElement = e;
                        }

                        PartData p = __args[i] as PartData;
                        if (p != null)
                        {
                            part = p;
                        }

                        List<PartModifierData> l = __args[i] as List<PartModifierData>;
                        if (l != null)
                        {
                            mods = l;
                        }
                    }
                }

                if (mods == null || part == null)
                {
                    return;
                }

                XElement st = partElement != null
                    ? partElement.Element(AlertPartHost.MarkerElement)
                    : null;
                if (st == null && partElement != null)
                {
                    st = partElement.Element("AlertUnit");
                }

                bool legacy = __instance.PartTypeId == AlertPartHost.LegacyPartTypeId;
                bool carrier = __instance.PartTypeId == AlertPartHost.CarrierPartId
                    && string.Equals(part.Name, AlertPartHost.PartName, StringComparison.Ordinal);

                // A marker upgrades any part. The legacy custom type and the
                // name-only carrier keep old / unmodded-resaved crafts working.
                if (!legacy && !carrier && st == null)
                {
                    return;
                }

                for (int i = 0; i < mods.Count; i++)
                {
                    if (mods[i] is AlertUnitData)
                    {
                        return;
                    }
                }

                // The stock Label would destroy itself in flight when its text
                // is blank. Hide its designer section so the Alert Unit UI
                // cannot accidentally clear the marker text.
                for (int i = 0; i < mods.Count; i++)
                {
                    LabelData label = mods[i] as LabelData;
                    if (label != null)
                    {
                        label.IsGenericDesignerPropertiesVisible = false;
                    }
                }

                AlertUnitData d = new AlertUnitData(new XElement("AlertUnit"));
                d.Part = part;

                if (st != null)
                {
                    try
                    {
                        d.LoadState(st);
                    }
                    catch
                    {
                    }
                }

                mods.Add(d);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("alert part CreateModifiers: " + e.Message);
            }
        }
    }
}

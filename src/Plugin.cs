using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.UI;

namespace RaftControllerSupport
{
    public enum GlyphStyle { Auto, Xbox, PlayStation }

    [BepInPlugin("tuyauetanche.raft.controllersupport", "Raft Controller Support", "1.0.1")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static ConfigEntry<GlyphStyle> Style;
        internal static ConfigEntry<bool> Verbose;

        private float nextScan;
        private float nextDump;
        private string lastScheme;
        private bool lastPs;

        private void Awake()
        {
            Log = Logger;
            LogFlush.Enable();
            Style = Config.Bind("Glyphs", "Style", GlyphStyle.Auto,
                "Which button icons to show when a controller is in use. Auto picks PlayStation icons for DualShock/DualSense pads and Xbox icons for everything else.");
            Verbose = Config.Bind("Debug", "VerboseLogging", false, "Log input devices and control-scheme changes to BepInEx\\LogOutput.log.");

            new Harmony("tuyauetanche.raft.controllersupport").PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo("Raft Controller Support loaded");
        }

        private bool devicesRegistered;
        private int registerAttempts;

        // Input System 1.7 (shipped with Raft) only knows the original DualSense (054C:0CE6).
        // Newer Sony pads fall through to an unusable generic HID device, so teach it about them.
        // BepInEx can load us before the Input System has registered its own layouts, so retry until it has.
        private void TryRegisterExtraDevices()
        {
            if (devicesRegistered || registerAttempts > 600) return;
            registerAttempts++;
            try
            {
                if (InputSystem.LoadLayout("DualSenseGamepadHID") == null) return;
            }
            catch { return; }

            try
            {
                const int sony = 0x054C;
                foreach (var pid in new[] { 0x0DF2 /* DualSense Edge */ })
                {
                    InputSystem.RegisterLayoutMatcher("DualSenseGamepadHID", new InputDeviceMatcher()
                        .WithInterface("HID")
                        .WithCapability("vendorId", sony)
                        .WithCapability("productId", pid));
                }
                devicesRegistered = true;
                InputSystem.onDeviceChange += (d, c) =>
                {
                    if (Verbose.Value) Log.LogInfo($"Device {c}: {Describe(d)}");
                };
                Log.LogInfo($"Registered DualSense Edge layout (attempt {registerAttempts})");
                DumpDevices();
            }
            catch (Exception e)
            {
                devicesRegistered = true; // don't spam
                Log.LogError("Could not register extra controller layouts: " + e);
            }
        }

        internal static string Describe(InputDevice d)
        {
            var desc = d.description;
            return $"{d.name} layout={d.layout} iface={desc.interfaceName} product='{desc.product}' mfr='{desc.manufacturer}'";
        }

        private static void DumpDevices()
        {
            if (!Verbose.Value) return;
            Log.LogInfo($"InputSystem {InputSystem.version}; {InputSystem.devices.Count} devices; Gamepad.current={(Gamepad.current == null ? "none" : Gamepad.current.name)}");
            foreach (var d in InputSystem.devices) Log.LogInfo("  " + Describe(d));
        }

        internal static bool UsePlayStationGlyphs
        {
            get
            {
                switch (Style.Value)
                {
                    case GlyphStyle.Xbox: return false;
                    case GlyphStyle.PlayStation: return true;
                    default: return Gamepad.current is DualShockGamepad;
                }
            }
        }

        internal static bool GamepadActive
        {
            get
            {
                var cfg = SimpleMonoBehaviourSingleton<CustomInputConfig>.Instance;
                return cfg != null && cfg.PlayerInput != null && cfg.Gamepad;
            }
        }

        private void Update()
        {
            TryRegisterExtraDevices();
            var cfg = SimpleMonoBehaviourSingleton<CustomInputConfig>.Instance;
            var pi = cfg != null ? cfg.PlayerInput : null;
            if (pi == null) return;

            // The game checks for the "Gamepad" scheme everywhere, but PlayerInput's own auto-switching
            // picks "Joystick" or never leaves "Keyboard&Mouse" on PC. Do the switching ourselves.
            SchemeSwitcher.Tick(pi);

            if (pi.currentControlScheme != lastScheme)
            {
                lastScheme = pi.currentControlScheme;
                if (Verbose.Value)
                    Log.LogInfo($"Control scheme -> {lastScheme} (map={pi.currentActionMap?.name}, devices=[{string.Join(", ", pi.devices.Select(x => x.name))}])");
                nextScan = 0f;
            }

            bool ps = GamepadActive && UsePlayStationGlyphs;
            if (ps != lastPs) { lastPs = ps; nextScan = 0f; }

            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.5f;
                GlyphSwapper.Apply(ps);
            }

            if (Verbose.Value && Time.unscaledTime >= nextDump)
            {
                nextDump = Time.unscaledTime + 30f;
                Log.LogInfo($"Schemes: {string.Join(" ", pi.actions.controlSchemes.Select(s => s.name))}; current={pi.currentControlScheme}; focused={Application.isFocused}; pads=[{string.Join(", ", Gamepad.all.Select(g => $"{g.name} enabled={g.enabled} lastUpdate={g.lastUpdateTime:F1}"))}]");
            }
        }
    }

    internal static class SchemeSwitcher
    {
        private const string GamepadScheme = "Gamepad";
        private const string KbmScheme = "Keyboard&Mouse";
        private static bool loggedSchemes;

        private static bool GamepadActuated(Gamepad g)
        {
            if (g == null || !g.enabled) return false;
            foreach (var c in g.allControls)
            {
                if (c is UnityEngine.InputSystem.Controls.ButtonControl b && !b.synthetic && b.wasPressedThisFrame) return true;
            }
            return g.leftStick.ReadValue().sqrMagnitude > 0.25f || g.rightStick.ReadValue().sqrMagnitude > 0.25f;
        }

        private static IEnumerable<Mouse> RealMice() =>
            InputSystem.devices.OfType<Mouse>().Where(m => m.layout != "VirtualMouse" && m.enabled);

        private static bool KbmActuated()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.anyKey.wasPressedThisFrame) return true;
            foreach (var m in RealMice())
            {
                if (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame || m.middleButton.wasPressedThisFrame) return true;
                if (m.delta.ReadValue().sqrMagnitude > 16f) return true;
                if (Mathf.Abs(m.scroll.ReadValue().y) > 0.01f) return true;
            }
            return false;
        }

        internal static void Tick(PlayerInput pi)
        {
            if (!pi.neverAutoSwitchControlSchemes) pi.neverAutoSwitchControlSchemes = true;
            if (!loggedSchemes && Plugin.Verbose.Value)
            {
                loggedSchemes = true;
                foreach (var s in pi.actions.controlSchemes)
                    Plugin.Log.LogInfo($"Scheme {s.name}: {string.Join(", ", s.deviceRequirements.Select(r => r.controlPath + (r.isOptional ? "?" : "")))}");
            }

            // Unity disables non-background devices when the window loses focus and should re-enable them
            // when it regains it. If that is missed, a pad can stay disabled for the whole session and send
            // nothing, so re-enable any disabled pad while the game window has focus.
            if (Application.isFocused)
            {
                foreach (var g in Gamepad.all)
                {
                    if (g.enabled) continue;
                    Plugin.Log.LogInfo($"Re-enabling disabled controller: {g.name}");
                    InputSystem.EnableDevice(g);
                }
            }

            var current = pi.currentControlScheme;
            Gamepad pad = null;
            foreach (var g in Gamepad.all)
                if (GamepadActuated(g)) { pad = g; break; }
            if (current != GamepadScheme && pad != null)
            {
                var devices = new List<InputDevice> { pad };
                var vm = InputSystem.devices.FirstOrDefault(d => d.layout == "VirtualMouse");
                if (vm != null) devices.Add(vm);
                Switch(pi, GamepadScheme, devices.ToArray());
            }
            else if (current != KbmScheme && KbmActuated())
            {
                var devices = new List<InputDevice>();
                if (Keyboard.current != null) devices.Add(Keyboard.current);
                devices.AddRange(RealMice());
                Switch(pi, KbmScheme, devices.ToArray());
            }
        }

        private static void Switch(PlayerInput pi, string scheme, InputDevice[] devices)
        {
            try
            {
                pi.SwitchCurrentControlScheme(scheme, devices);
                Plugin.Log.LogInfo($"Switch to {scheme} [{string.Join(", ", devices.Select(d => d.name))}], now {pi.currentControlScheme}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Switch to {scheme} failed: {e}");
            }
        }
    }

    /// <summary>
    /// Learns which Xbox button sprite matches which PlayStation sprite, from the game's own data
    /// (the two SO_ControllerActions sets and ConsoleButtonImage.ps5Sprite), and swaps visible icons.
    /// </summary>
    internal static class GlyphSwapper
    {
        private static readonly AccessTools.FieldRef<SO_ControllerActions, SO_ControllerActions.Action[]> ActionSprites =
            AccessTools.FieldRefAccess<SO_ControllerActions, SO_ControllerActions.Action[]>("ActionSprites");

        private static readonly Dictionary<Sprite, Sprite> toPs = new Dictionary<Sprite, Sprite>();
        private static readonly Dictionary<Sprite, Sprite> toXbox = new Dictionary<Sprite, Sprite>();
        private static readonly Dictionary<int, Sprite> cbiOriginal = new Dictionary<int, Sprite>();
        private static readonly HashSet<string> reportedUnmapped = new HashSet<string>();
        internal static SO_ControllerActions XboxSet, PsSet;
        private static bool setsPaired;

        private static void AddPair(Sprite xbox, Sprite ps, string source)
        {
            if (xbox == null || ps == null || xbox == ps) return;
            if (toPs.TryGetValue(xbox, out var existing) && existing == ps) return;
            toPs[xbox] = ps;
            toXbox[ps] = xbox;
            if (Plugin.Verbose.Value) Plugin.Log.LogInfo($"Glyph pair ({source}): {xbox.name} -> {ps.name}");
        }

        internal static void EnsureMaps(SO_ControllerActions xbox = null, SO_ControllerActions ps = null)
        {
            if (setsPaired) return;
            if (xbox != null) XboxSet = xbox;
            if (ps != null) PsSet = ps;
            if (XboxSet == null || PsSet == null)
            {
                foreach (var so in Resources.FindObjectsOfTypeAll<SO_ControllerActions>())
                {
                    if (so.name.IndexOf("PS", StringComparison.OrdinalIgnoreCase) >= 0) { if (PsSet == null) PsSet = so; }
                    else if (XboxSet == null) XboxSet = so;
                }
            }
            if (XboxSet == null || PsSet == null) return;
            setsPaired = true;

            if (Plugin.Verbose.Value)
            {
                Plugin.Log.LogInfo("Xbox set: " + string.Join(", ", Entries(XboxSet).Select(a => $"{a.bindingString}={a.sprite?.name}")));
                Plugin.Log.LogInfo("PS set: " + string.Join(", ", Entries(PsSet).Select(a => $"{a.bindingString}={a.sprite?.name}")));
            }
            // Pair by button position: the PS set names face buttons "Cross"/"Square"... and the Xbox set "A"/"X"...
            var psByKey = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in Entries(PsSet))
                if (a.sprite != null && a.bindingString != null) psByKey[Normalize(a.bindingString)] = a.sprite;
            foreach (var a in Entries(XboxSet))
            {
                if (a.sprite == null || a.bindingString == null) continue;
                if (psByKey.TryGetValue(Normalize(a.bindingString), out var p)) AddPair(a.sprite, p, "set:" + a.bindingString);
            }
            Plugin.Log.LogInfo($"Glyph sets found: xbox='{XboxSet.name}' ps='{PsSet.name}', {toPs.Count} pairs known");
        }

        internal static IEnumerable<SO_ControllerActions.Action> Entries(SO_ControllerActions set) =>
            (set != null ? ActionSprites(set) : null) ?? new SO_ControllerActions.Action[0];

        // Same renaming SO_ControllerActions.GetSprite does, extended to the other PS names.
        internal static string Normalize(string name)
        {
            switch (name)
            {
                case "Cross": return "A";
                case "Circle": return "B";
                case "Square": return "X";
                case "Triangle": return "Y";
                case "L1": return "LB";
                case "R1": return "RB";
                case "L2": return "LT";
                case "R2": return "RT";
                case "L3": return "Left Stick Press";
                case "R3": return "Right Stick Press";
                default: return name;
            }
        }

        // The game's GetSprite renames "Square" to "X" before looking it up, which is right for the Xbox set
        // but makes every PS face-button lookup miss. Try the exact name first, then the position name.
        internal static bool Lookup(SO_ControllerActions set, string key, out Sprite sprite)
        {
            sprite = null;
            if (set == null || string.IsNullOrEmpty(key)) return false;
            var norm = Normalize(key);
            foreach (var a in Entries(set))
                if (a.sprite != null && string.Equals(a.bindingString, key, StringComparison.OrdinalIgnoreCase)) { sprite = a.sprite; return true; }
            foreach (var a in Entries(set))
                if (a.sprite != null && a.bindingString != null && string.Equals(Normalize(a.bindingString), norm, StringComparison.OrdinalIgnoreCase)) { sprite = a.sprite; return true; }
            return set.GetSprite(key, out sprite);
        }

        internal static Sprite Convert(Sprite s, bool ps)
        {
            if (s == null) return null;
            var map = ps ? toPs : toXbox;
            return map.TryGetValue(s, out var r) ? r : s;
        }

        private static Image ImageOf(Component c) => c.GetComponent<Image>() ?? c.GetComponentInChildren<Image>(true);

        internal static void Apply(bool ps)
        {
            EnsureMaps();

            // Menu buttons that the console build gave a dedicated PS5 sprite.
            foreach (var cbi in UnityEngine.Object.FindObjectsOfType<ConsoleButtonImage>())
            {
                if (cbi.ps5Sprite == null) continue;
                var img = ImageOf(cbi);
                if (img == null) continue;
                int id = cbi.GetInstanceID();
                if (!cbiOriginal.TryGetValue(id, out var orig))
                {
                    orig = img.sprite == cbi.ps5Sprite ? null : img.sprite;
                    cbiOriginal[id] = orig;
                    AddPair(orig, cbi.ps5Sprite, "button:" + cbi.name);
                }
                var want = ps ? cbi.ps5Sprite : orig;
                if (want != null && img.sprite != want) img.sprite = want;
            }

            if (toPs.Count == 0) return;
            foreach (var img in UnityEngine.Object.FindObjectsOfType<Image>())
            {
                var s = img.sprite;
                if (s == null) continue;
                var c = Convert(s, ps);
                if (c != s) { img.sprite = c; continue; }
                if (ps && Plugin.Verbose.Value && !toXbox.ContainsKey(s) && LooksLikePrompt(img) && reportedUnmapped.Add(s.name))
                    Plugin.Log.LogInfo($"Unmapped prompt icon: sprite '{s.name}' on {Path(img.transform)}");
            }
        }

        private static bool LooksLikePrompt(Image img)
        {
            var r = img.rectTransform.rect;
            if (r.width > 96 || r.height > 96) return false;
            for (var t = img.transform; t != null; t = t.parent)
            {
                var n = t.name.ToLowerInvariant();
                if (n.Contains("gamepad") || n.Contains("console") || n.Contains("controller") || n.Contains("hint") || n.Contains("prompt") || n.Contains("button"))
                    return true;
            }
            return false;
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 6; t = t.parent, i++) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
    // In-world interaction prompts ("Open", "Sleep", "Pick up"...). The game always reads from the Xbox set,
    // and when a lookup misses it leaves the icon showing whatever sprite it had before.
    [HarmonyPatch(typeof(DisplayText))]
    internal static class DisplayTextPatches
    {
        private static readonly AccessTools.FieldRef<DisplayText, Image> Img0 = AccessTools.FieldRefAccess<DisplayText, Image>("controllerImage");
        private static readonly AccessTools.FieldRef<DisplayText, Image> Img1 = AccessTools.FieldRefAccess<DisplayText, Image>("controllerImage1");
        private static readonly AccessTools.FieldRef<DisplayText, Image> Img2 = AccessTools.FieldRefAccess<DisplayText, Image>("controllerImage2");
        private static readonly AccessTools.FieldRef<DisplayText, SO_ControllerActions> Xbox = AccessTools.FieldRefAccess<DisplayText, SO_ControllerActions>("xboxControllerActions");
        private static readonly AccessTools.FieldRef<DisplayText, SO_ControllerActions> Ps = AccessTools.FieldRefAccess<DisplayText, SO_ControllerActions>("ps5ControllerActions");
        private static readonly HashSet<string> reported = new HashSet<string>();

        private static SO_ControllerActions SetFor(DisplayText t)
        {
            GlyphSwapper.EnsureMaps(Xbox(t), Ps(t));
            if (Plugin.UsePlayStationGlyphs) return Ps(t) ?? GlyphSwapper.PsSet ?? Xbox(t);
            return Xbox(t);
        }

        internal static bool Resolve(SO_ControllerActions set, string key, out Sprite sprite)
        {
            sprite = null;
            if (set == null || string.IsNullOrEmpty(key)) return false;
            if (GlyphSwapper.Lookup(set, key, out sprite)) return true;
            if (reported.Add(key)) Plugin.Log.LogWarning($"No controller icon for binding '{key}'");
            return false;
        }

        private static void Set(Image img, SO_ControllerActions set, string key)
        {
            if (img != null && Resolve(set, key, out var s)) img.sprite = s;
        }

        [HarmonyPostfix, HarmonyPatch(nameof(DisplayText.ShowConsoleBinding))]
        private static void One(DisplayText __instance, string key)
        {
            Set(Img0(__instance), SetFor(__instance), key);
        }

        [HarmonyPostfix, HarmonyPatch(nameof(DisplayText.ShowConsoleBinding2))]
        private static void Two(DisplayText __instance, string action1, string action2)
        {
            var set = SetFor(__instance);
            Set(Img1(__instance), set, action1);
            Set(Img2(__instance), set, action2);
        }
    }

    internal static class LogFlush
    {
        // BepInEx buffers its disk log and Raft exits without flushing it, so the tail of a session was lost.
        internal static void Enable()
        {
            try
            {
                foreach (var l in BepInEx.Logging.Logger.Listeners)
                {
                    if (l.GetType().Name != "DiskLogListener") continue;
                    var w = Traverse.Create(l).Property("LogWriter").GetValue() as System.IO.StreamWriter;
                    if (w != null) w.AutoFlush = true;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Could not enable log flushing: " + e.Message); }
        }
    }
}
using System.Collections.Generic;

namespace OmenCore.Utils
{
    /// <summary>
    /// Compatibility for ScheduleRule dropdown values persisted before the display/value split.
    /// The schedule-rule ComboBoxes used to bind their localized display names straight into
    /// FanPreset/PerformanceMode (SelectedValue on ComboBoxItem.Content), so a zh/ru/tr session
    /// persisted the localized label ("静音"/"Тихий"/…) where upstream en persisted the key
    /// ("Silent"). The dropdowns now carry the key on ComboBoxItem.Tag, and this migrator
    /// re-normalizes legacy display-name values back to their keys on load. Values that match
    /// no known alias are kept verbatim (forward compatibility with future upstream keys);
    /// the empty string means "no change" and always passes through untouched.
    /// </summary>
    public static class ScheduleRuleCompat
    {
        /// <summary>
        /// Names that are already canonical in config.json and must pass through untouched
        /// (the shipped presets; the empty "no change" value is handled before this table).
        /// </summary>
        public static readonly string[] FanPresetKeys = { "Quiet", "Balanced", "Performance", "Max" };

        /// <summary>Canonical performance mode names as shipped in config.json.</summary>
        public static readonly string[] PerformanceModeKeys = { "Quiet", "Balanced", "Performance", "Turbo" };

        // Legacy UI labels (and their zh/ru/tr translations) mapped to the canonical names above.
        // Fan presets and performance modes share the quiet label ("静音"), which resolves to
        // "Quiet" in both namespaces - the config never contains "Silent", so it is an alias
        // here, not a key. Unknown values still pass through, so user-renamed presets survive.
        private static readonly Dictionary<string, string> FanPresetAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["auto"] = "Auto", ["silent"] = "Quiet", ["gaming"] = "Performance", ["extreme"] = "Max",
            ["自动"] = "Auto", ["静音"] = "Quiet", ["游戏"] = "Performance", ["极致"] = "Max",
            ["最大"] = "Max", ["平衡"] = "Balanced", ["狂暴"] = "Performance",
            ["авто"] = "Auto", ["тихий"] = "Quiet", ["игровой"] = "Performance", ["экстремальный"] = "Max",
            ["макс"] = "Max", ["сбалансированный"] = "Balanced", ["производительность"] = "Performance",
            ["otomatik"] = "Auto", ["sessiz"] = "Quiet", ["oyun"] = "Performance", ["uç"] = "Max",
            ["maks"] = "Max", ["dengeli"] = "Balanced", ["performans"] = "Performance",
        };

        private static readonly Dictionary<string, string> PerformanceModeAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["silent"] = "Quiet",
            ["静音"] = "Quiet", ["平衡"] = "Balanced", ["狂暴"] = "Performance", ["极速"] = "Turbo",
            ["тихий"] = "Quiet", ["сбалансированный"] = "Balanced",
            ["производительность"] = "Performance", ["турбо"] = "Turbo",
            ["sessiz"] = "Quiet", ["dengeli"] = "Balanced", ["performans"] = "Performance",
        };

        /// <summary>
        /// Re-normalizes legacy display-name values of one rule to canonical keys, in place.
        /// Empty string ("no change") and unknown values pass through unchanged.
        /// </summary>
        public static void NormalizeLegacyDisplayValues(OmenCore.Models.ScheduleRule rule)
        {
            rule.FanPreset = Normalize(rule.FanPreset, FanPresetKeys, FanPresetAliases);
            rule.PerformanceMode = Normalize(rule.PerformanceMode, PerformanceModeKeys, PerformanceModeAliases);
        }

        private static string Normalize(string value, string[] keys, Dictionary<string, string> aliases)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            foreach (var key in keys)
            {
                if (string.Equals(value, key, System.StringComparison.OrdinalIgnoreCase))
                {
                    return key;
                }
            }

            return aliases.TryGetValue(value, out var mapped) ? mapped : value;
        }
    }
}

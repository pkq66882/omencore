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
        /// <summary>Canonical fan preset keys (upstream default "Auto").</summary>
        public static readonly string[] FanPresetKeys = { "Auto", "Silent", "Gaming", "Extreme", "Max" };

        /// <summary>Canonical performance mode keys (upstream en display names).</summary>
        public static readonly string[] PerformanceModeKeys = { "Balanced", "Performance", "Silent" };

        // Display-name aliases per language as shipped in Strings.zh/.ru/.tr.resx; en display
        // names equal the keys themselves and are covered by the case-insensitive key match.
        private static readonly Dictionary<string, string> FanPresetAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["auto"] = "Auto", ["silent"] = "Silent", ["gaming"] = "Gaming", ["extreme"] = "Extreme", ["max"] = "Max",
            ["自动"] = "Auto", ["静音"] = "Silent", ["游戏"] = "Gaming", ["极致"] = "Extreme", ["最大"] = "Max",
            ["авто"] = "Auto", ["тихий"] = "Silent", ["игровой"] = "Gaming", ["экстремальный"] = "Extreme", ["макс"] = "Max",
            ["otomatik"] = "Auto", ["sessiz"] = "Silent", ["oyun"] = "Gaming", ["uç"] = "Extreme", ["maks"] = "Max",
        };

        private static readonly Dictionary<string, string> PerformanceModeAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["balanced"] = "Balanced", ["performance"] = "Performance", ["silent"] = "Silent",
            ["平衡"] = "Balanced", ["狂暴"] = "Performance", ["静音"] = "Silent",
            ["сбалансированный"] = "Balanced", ["производительность"] = "Performance", ["тихий"] = "Silent",
            ["dengeli"] = "Balanced", ["performans"] = "Performance", ["sessiz"] = "Silent",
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

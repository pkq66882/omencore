using System.Globalization;
using FluentAssertions;
using OmenCore.Models;
using OmenCore.Utils;
using OmenCore.ViewModels;
using Xunit;

namespace OmenCoreApp.Tests.Utils
{
    /// <summary>
    /// R48 regression tests for the two schedule modules.
    ///
    /// 1) <see cref="ScheduleRuleCompat"/>: the schedule-rule dropdowns used to persist the
    ///    localized display name (zh/ru/tr) where upstream en persisted the key. Loading such a
    ///    config must re-normalize the value to the canonical key so the rule keeps working and
    ///    the diagnostics export never receives a localized mode name.
    /// 2) Default rule names: the stock name shown in the editor is localized, while the value
    ///    persisted into config.json stays canonical English ("New automation rule" / "New Rule").
    /// </summary>
    public class R48ScheduleRuleTests : IDisposable
    {
        private readonly CultureInfo _originalUICulture = CultureInfo.CurrentUICulture;

        public R48ScheduleRuleTests()
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh");
        }

        public void Dispose()
        {
            CultureInfo.CurrentUICulture = _originalUICulture;
        }

        [Theory]
        [InlineData("静音", "Silent")]
        [InlineData("自动", "Auto")]
        [InlineData("游戏", "Gaming")]
        [InlineData("极致", "Extreme")]
        [InlineData("最大", "Max")]
        [InlineData("Тихий", "Silent")]
        [InlineData("Авто", "Auto")]
        [InlineData("Экстремальный", "Extreme")]
        [InlineData("Sessiz", "Silent")]
        [InlineData("Otomatik", "Auto")]
        [InlineData("Uç", "Extreme")]
        [InlineData("silent", "Silent")]        // legacy en casing
        [InlineData("SILENT", "Silent")]
        public void LegacyFanPresetDisplayNames_NormalizeToCanonicalKeys(string stored, string expected)
        {
            var rule = new ScheduleRule { FanPreset = stored };

            ScheduleRuleCompat.NormalizeLegacyDisplayValues(rule);

            rule.FanPreset.Should().Be(expected);
        }

        [Theory]
        [InlineData("平衡", "Balanced")]
        [InlineData("狂暴", "Performance")]
        [InlineData("静音", "Silent")]
        [InlineData("Сбалансированный", "Balanced")]
        [InlineData("Производительность", "Performance")]
        [InlineData("Dengeli", "Balanced")]
        [InlineData("Performans", "Performance")]
        [InlineData("balanced", "Balanced")]     // legacy en casing
        public void LegacyPerformanceModeDisplayNames_NormalizeToCanonicalKeys(string stored, string expected)
        {
            var rule = new ScheduleRule { PerformanceMode = stored };

            ScheduleRuleCompat.NormalizeLegacyDisplayValues(rule);

            rule.PerformanceMode.Should().Be(expected);
        }

        [Fact]
        public void EmptyNoChangeState_IsNeverTouched()
        {
            var rule = new ScheduleRule { FanPreset = "", PerformanceMode = "" };

            ScheduleRuleCompat.NormalizeLegacyDisplayValues(rule);

            rule.FanPreset.Should().BeEmpty();
            rule.PerformanceMode.Should().BeEmpty();
        }

        [Fact]
        public void CanonicalKeysAndUnknownValues_PassThroughUnchanged()
        {
            var canonical = new ScheduleRule { FanPreset = "Silent", PerformanceMode = "Balanced" };
            ScheduleRuleCompat.NormalizeLegacyDisplayValues(canonical);
            canonical.FanPreset.Should().Be("Silent");
            canonical.PerformanceMode.Should().Be("Balanced");

            // A future upstream key must not be rewritten by an older alias table.
            var future = new ScheduleRule { FanPreset = "Whisper", PerformanceMode = "Eco" };
            ScheduleRuleCompat.NormalizeLegacyDisplayValues(future);
            future.FanPreset.Should().Be("Whisper");
            future.PerformanceMode.Should().Be("Eco");
        }

        [Fact]
        public void DefaultScheduleRuleName_ShowsChineseButPersistsCanonicalEnglish()
        {
            DisplayNames.DefaultRuleName("New Rule", "ScheduleRule").Should().Be("新建定时方案");
            DisplayNames.DefaultRuleNameToCanonical("新建定时方案", "ScheduleRule").Should().Be("New Rule");

            // Untouched data stays canonical: the model default is still upstream English.
            new ScheduleRule().RuleName.Should().Be("New Rule");
        }

        [Fact]
        public void DefaultAutomationRuleName_ShowsChineseButPersistsCanonicalEnglish()
        {
            DisplayNames.DefaultRuleName("New automation rule", "AutomationRule").Should().Be("新建自动化规则");
            DisplayNames.DefaultRuleNameToCanonical("新建自动化规则", "AutomationRule").Should().Be("New automation rule");

            new SettingsViewModel.AutomationRuleEditorItem().Name.Should().Be("New automation rule");
        }

        [Fact]
        public void UserTypedRuleNames_PassThroughBothWays()
        {
            DisplayNames.DefaultRuleName("夜间静音", "ScheduleRule").Should().Be("夜间静音");
            DisplayNames.DefaultRuleNameToCanonical("夜间静音", "ScheduleRule").Should().Be("夜间静音");
        }

        [Fact]
        public void DefaultRuleName_WithoutKind_IsIdentity()
        {
            DisplayNames.DefaultRuleName("New Rule", null).Should().Be("New Rule");
            DisplayNames.DefaultRuleNameToCanonical("New Rule", null).Should().Be("New Rule");
        }

        [Fact]
        public void IsRuleValid_IsCanonicalBoolean_NotLocalizedText()
        {
            var item = new SettingsViewModel.AutomationRuleEditorItem();

            // A fresh rule has no action yet, so it must be invalid under zh as well; the old
            // XAML trigger compared the localized message against English "Ready" and never
            // matched, leaving valid rules painted as errors.
            item.IsRuleValid.Should().BeFalse();
            item.ValidationMessage.Should().Be("至少需要设置一个动作。");

            item.FanPreset = "Auto";

            item.IsRuleValid.Should().BeTrue();
            item.ValidationMessage.Should().Be("就绪");
        }

        [Fact]
        public void UnderEnglishCulture_DefaultNamesAreCanonical()
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            DisplayNames.DefaultRuleName("New Rule", "ScheduleRule").Should().Be("New Rule");
            DisplayNames.DefaultRuleNameToCanonical("New Rule", "ScheduleRule").Should().Be("New Rule");
        }
    }
}

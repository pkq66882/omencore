using System.Globalization;
using FluentAssertions;
using OmenCore.Localization;
using OmenCore.Models;
using OmenCore.Utils;
using Xunit;

namespace OmenCoreApp.Tests.Utils
{
    /// <summary>
    /// Fan speed text in the UI. A board without a tachometer (8F1C) answers with the commanded
    /// level times 100, and every surface that shows a speed has to say when the figure is an
    /// estimate: fan page rows, the dashboard summary, the tray tooltip and the unit line under
    /// the General tab's fan figures. The Core sentence ("~2000 RPM (estimated)") is English and
    /// is mapped here instead of being shown.
    /// </summary>
    public class DisplayNamesFanRpmTests
    {
        private static FanTelemetry Fan(int rpm, RpmSource source, TelemetryDataState state = TelemetryDataState.Valid) =>
            new() { SpeedRpm = rpm, RpmSource = source, RpmState = state };

        [Fact]
        public void FanRpmText_LabelsAnEstimate_AndLeavesAMeasurementPlain()
        {
            WithCulture("en", () =>
            {
                DisplayNames.FanRpmText(Fan(2000, RpmSource.Estimated)).Should().Be("~2000 RPM (estimated)");
                DisplayNames.FanRpmText(Fan(2000, RpmSource.HardwareMonitor)).Should().Be("2000 RPM");
                DisplayNames.FanRpmText(Fan(0, RpmSource.WmiBios)).Should().Be("0 RPM");
                DisplayNames.FanRpmText(Fan(0, RpmSource.Unknown, TelemetryDataState.Unavailable))
                    .Should().Be(Strings.DB2_RpmUnavailable);
                DisplayNames.FanRpmText(null).Should().BeEmpty();
            });
        }

        [Fact]
        public void FanRpmText_IsLocalized()
        {
            WithCulture("zh", () =>
            {
                DisplayNames.FanRpmText(Fan(2000, RpmSource.Estimated)).Should().Be("约 2000 RPM（估算）");
                DisplayNames.FanRpmText(Fan(2000, RpmSource.HardwareMonitor)).Should().Be("2000 RPM");
                DisplayNames.FanRpmText(Fan(0, RpmSource.Unknown, TelemetryDataState.Unavailable))
                    .Should().Be("转速不可读（风扇有响应）");
            });
        }

        [Fact]
        public void FanRpmCaption_FollowsTheSource()
        {
            WithCulture("en", () =>
            {
                DisplayNames.FanRpmCaption(false).Should().Be("RPM");
                DisplayNames.FanRpmCaption(true).Should().Be("RPM (estimated)");
            });
            WithCulture("zh", () =>
            {
                DisplayNames.FanRpmCaption(false).Should().Be("RPM");
                DisplayNames.FanRpmCaption(true).Should().Be("RPM（估算）");
            });
        }

        [Fact]
        public void TrayFanLine_UsesTheEstimateWording_WhenEitherSpeedIsAnEstimate()
        {
            WithCulture("en", () =>
            {
                DisplayNames.TrayFanLine(2000, 0, false).Should().Be("Fan: 2000 RPM");
                DisplayNames.TrayFanLine(2000, 0, true).Should().Be("Fan: 2000 RPM (estimated)");
                DisplayNames.TrayFanLine(2000, 3000, false).Should().Be("CPU Fan: 2000 · GPU Fan: 3000 RPM");
                DisplayNames.TrayFanLine(2000, 3000, true).Should().Be("CPU Fan: 2000 · GPU Fan: 3000 RPM (estimated)");
                DisplayNames.TrayFanLine(0, 0, true).Should().Be(Strings.TrayIcon_FanNone, "no speed, nothing to label");
            });
            WithCulture("zh", () =>
            {
                DisplayNames.TrayFanLine(2000, 3000, true).Should().Be("CPU 风扇：2000 · GPU 风扇：3000 RPM（估算）");
            });
        }

        [Fact]
        public void FanRpmTextDisplayConverter_MapsAFanTelemetryRow()
        {
            var converter = new FanRpmTextDisplayConverter();
            WithCulture("en", () =>
            {
                // The XAML binding passes neither a parameter nor (for an empty row) a value.
                object?[] noArguments = { null, null };
                converter.Convert(Fan(5000, RpmSource.Estimated), typeof(string), noArguments[0]!, CultureInfo.InvariantCulture)
                    .Should().Be("~5000 RPM (estimated)");
                converter.Convert(noArguments[1]!, typeof(string), noArguments[0]!, CultureInfo.InvariantCulture)
                    .Should().Be(string.Empty);
            });
        }

        private static void WithCulture(string name, Action body)
        {
            var original = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
            try
            {
                body();
            }
            finally
            {
                CultureInfo.CurrentUICulture = original;
            }
        }
    }
}

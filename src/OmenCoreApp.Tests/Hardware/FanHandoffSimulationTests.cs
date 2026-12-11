using System.Collections.Generic;
using FluentAssertions;
using OmenCore.Hardware;
using OmenCore.Models;
using Xunit;

namespace OmenCoreApp.Tests.Hardware
{
    /// <summary>
    /// Simulation of the 8F1C (OMEN 16-am2xxx, BIOS F.06) firmware, driving the REAL
    /// WmiFanController through the Max -> Auto/Quiet handoff.
    ///
    /// Modelled from the 5.0.3 field log and the real EC dumps:
    ///  - the firmware Max flag (WMI 0x26) can survive even after SetFanMax(false) returns
    ///    success; a second clear with a Default write (and, if needed, a Performance round
    ///    trip) is what finally clears it;
    ///  - while that flag is set, mode and level writes are overridden, which is why the fans
    ///    stayed at maximum and the UI still said Auto;
    ///  - EC[0x62] reads 0x07 on this board in auto, so no legacy EC hand-off is modelled.
    /// </summary>
    public class FanHandoffSimulationTests
    {
        private const byte BiosAutoLevel = 20;
        private const byte ClampedMaxLevel = 40;

        private static WmiFanController CreateController(SimulatedOmen16Am2 ec)
        {
            return new WmiFanController(
                null,
                null,
                injectedWmiBios: ec,
                strictFanModeReadback: false,
                allowV1AutoModeFloorClear: true);
        }

        [Fact]
        public void StickyMaxLatch_IsClearedByEscalation()
        {
            var ec = new SimulatedOmen16Am2 { StickyFirstClear = true };
            using var controller = CreateController(ec);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);
            ec.GetFanMax().Should().BeTrue();

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeTrue();
            ec.GetFanMax().Should().BeFalse("the escalation must clear a latch that ignored the first clear");
            ec.MaxDisableCalls.Should().BeGreaterThan(1);
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Default);
        }

        [Fact]
        public void UnclearableMaxLatch_ReportsFailureAndKeepsMax()
        {
            var ec = new SimulatedOmen16Am2 { NeverClears = true };
            using var controller = CreateController(ec);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeFalse("an uncorrected latch would make Auto a label change only");
            ec.GetFanMax().Should().BeTrue();
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);
        }

        [Fact]
        public void StaleLatchFromPreviousProcess_IsClearedOnAuto()
        {
            // Max set by process A, then a fresh process B (crash/force-kill/upgrade): the
            // controller's in-memory _isMaxModeActive is false but the firmware latch is not.
            var ec = new SimulatedOmen16Am2 { StickyFirstClear = true };
            using (var first = CreateController(ec))
            {
                first.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            }

            using var second = CreateController(ec);
            second.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();

            ec.GetFanMax().Should().BeFalse();
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
        }

        [Fact]
        public void MaxToQuiet_ClearsLatchBeforeCoolMode()
        {
            var ec = new SimulatedOmen16Am2 { StickyFirstClear = true };
            using var controller = CreateController(ec);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Quiet", Mode = FanMode.Quiet }).Should().BeTrue();

            ec.GetFanMax().Should().BeFalse();
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Cool);
        }

        [Fact]
        public void SetPerformanceModeAfterMax_ClearsLatch()
        {
            // Tray / ApplyQuietMode path: SetPerformanceMode directly, no ApplyPreset.
            var ec = new SimulatedOmen16Am2 { StickyFirstClear = true };
            using var controller = CreateController(ec);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.SetPerformanceMode("Cool").Should().BeTrue();

            ec.GetFanMax().Should().BeFalse();
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Cool);
        }

        [Fact]
        public void MaxVerificationFallback_MatchesTheRealBoardThenAutoRecovers()
        {
            // Real 8F1C: SetFanMax(true) is accepted but ineffective -> 5 x 1 s verification,
            // then the level ceiling fallback.
            var ec = new SimulatedOmen16Am2 { MaxIneffective = true };
            using var controller = CreateController(ec);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();

            ec.MaxEnableCalls.Should().BeGreaterThan(0);
            ec.LevelCalls.Should().Contain(((byte)100, (byte)100));
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);

            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.GetFanMax().Should().BeFalse();
        }

        [Fact]
        public void RapidSwitching_EndsOnTheLastSelection()
        {
            var ec = new SimulatedOmen16Am2();
            using var controller = CreateController(ec);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Quiet", Mode = FanMode.Quiet }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();

            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Default);
            ec.GetFanMax().Should().BeFalse();
        }

        /// <summary>
        /// 8F1C firmware model. The Max flag is authoritative and can stick across
        /// SetFanMax(false); while set, mode/level writes do not change the level.
        /// </summary>
        private sealed class SimulatedOmen16Am2 : IHpWmiBios
        {
            private byte? _manualLevel;
            private bool _maxFlag;
            private int _clearAttempts;

            /// <summary>Real 8F1C: SetFanMax(true) returns success but the fans do not move.</summary>
            public bool MaxIneffective { get; set; } = true;

            /// <summary>The first SetFanMax(false) is accepted but leaves the flag set.</summary>
            public bool StickyFirstClear { get; set; }

            /// <summary>No clear sequence ever succeeds (a genuinely stuck firmware latch).</summary>
            public bool NeverClears { get; set; }

            public List<(byte fan1, byte fan2)> LevelCalls { get; } = new();
            public List<HpWmiBios.FanMode> ModeCalls { get; } = new();
            public int MaxEnableCalls { get; private set; }
            public int MaxDisableCalls { get; private set; }

            public byte CurrentLevel => _manualLevel ?? BiosAutoLevel;
            public HpWmiBios.FanMode CurrentMode { get; private set; } = HpWmiBios.FanMode.Default;

            public bool IsAvailable => true;
            public string Status => "simulated 8F1C";
            public HpWmiBios.ThermalPolicyVersion ThermalPolicy => HpWmiBios.ThermalPolicyVersion.V1;
            public int FanCount => 2;
            public int MaxFanLevel => 55;

            public (int fan1Rpm, int fan2Rpm)? GetFanRpmDirect() => null;

            public (byte fan1, byte fan2)? GetFanLevel() => (CurrentLevel, CurrentLevel);

            public bool? GetFanMax() => _maxFlag;

            public bool SetFanMax(bool enabled)
            {
                if (enabled)
                {
                    MaxEnableCalls++;
                    _maxFlag = true;
                    if (!MaxIneffective)
                    {
                        _manualLevel = ClampedMaxLevel;
                    }
                }
                else
                {
                    MaxDisableCalls++;
                    _clearAttempts++;

                    if (NeverClears || (StickyFirstClear && _clearAttempts == 1))
                    {
                        // Accepted, but the latch remains.
                        return true;
                    }

                    _maxFlag = false;
                    // The firmware keeps the manual level until the mode/level hand-off.
                }

                return true;
            }

            public bool SetFanLevel(byte fan1, byte fan2)
            {
                LevelCalls.Add((fan1, fan2));

                // While the Max latch is set the firmware ignores lower level writes; a
                // higher write (the Max ceiling fallback) still applies, which is what the
                // 5.0.3 log shows (100 -> level 40 verified, 20 -> ignored while latched).
                if (_maxFlag && fan1 <= BiosAutoLevel && (_manualLevel ?? ClampedMaxLevel) > fan1)
                {
                    return true;
                }

                if (fan1 == 0 && fan2 == 0)
                {
                    _manualLevel = null;
                    return true;
                }

                _manualLevel = (byte)System.Math.Min(fan1, ClampedMaxLevel);
                return true;
            }

            public bool SetFanMode(HpWmiBios.FanMode mode)
            {
                ModeCalls.Add(mode);
                CurrentMode = mode;
                // SetFanMode changes the thermal policy; it does not clear the Max flag.
                return true;
            }

            public double? GetTemperature() => 45.0;
            public double? GetGpuTemperature() => 50.0;
            public void ExtendFanCountdown() { }
            public (bool customTgp, bool ppab, int dState)? GetGpuPower() => null;
            public bool SetGpuPower(HpWmiBios.GpuPowerLevel level) => true;
            public HpWmiBios.GpuMode? GetGpuMode() => null;
            public void Dispose() { }
        }
    }
}

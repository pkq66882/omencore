using System.Collections.Generic;
using FluentAssertions;
using OmenCore.Hardware;
using OmenCore.Models;
using Xunit;

namespace OmenCoreApp.Tests.Hardware
{
    /// <summary>
    /// R49 P0 simulation: a deterministic model of the 8F1C (OMEN 16-am2xxx, BIOS F.06)
    /// firmware/EC, driving the REAL WmiFanController through the Max -> Auto/Quiet handoff.
    ///
    /// The simulated firmware reproduces what the real 5.0.3 logs show:
    ///  - SetFanMax(true) is accepted but does NOT raise the fans (verification falls back to
    ///    SetFanLevel(100,100), which the EC clamps to level 40);
    ///  - SetFanMode(Default) does not clear the manual level;
    ///  - SetFanLevel(20,20) is accepted but ignored while a higher manual level is latched;
    ///  - only SetFanLevel(0,0) clears the latch and returns the fans to the BIOS level (20).
    ///
    /// These tests are the "simulation loop" for the fix: no HP hardware is required, and every
    /// WMI call the controller makes is recorded.
    /// </summary>
    public class FanHandoffSimulationTests
    {
        private const byte BiosAutoLevel = 20;
        private const byte ClampedMaxLevel = 40;

        private static WmiFanController CreateController(SimulatedOmen16Am2 ec, bool floorClearEnabled)
        {
            return new WmiFanController(
                null,
                null,
                injectedWmiBios: ec,
                strictFanModeReadback: false,
                allowV1AutoModeFloorClear: floorClearEnabled);
        }

        [Fact]
        public void ConservativeProfile_ReproducesTheStuckLevel40()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: false);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeTrue("the old conservative path reported success without confirming the handoff");
            ec.CurrentLevel.Should().Be(ClampedMaxLevel, "SetFanLevel(0,0) was skipped, so the manual level stayed latched");
            ec.LevelCalls.Should().NotContain(((byte)0, (byte)0));
        }

        [Fact]
        public void R49Profile_ClearsTheFloorAndReturnsToBiosAutoLevel()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeTrue();
            ec.LevelCalls.Should().Contain(((byte)0, (byte)0), "the V1 floor clear is the command that releases the manual level");
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Default);
        }

        [Fact]
        public void MaxToQuiet_AlsoClearsTheFloorBeforeApplyingCoolMode()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Quiet", Mode = FanMode.Quiet }).Should().BeTrue();

            ec.LevelCalls.Should().Contain(((byte)0, (byte)0));
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Cool);
        }

        [Fact]
        public void FloorClearRejected_ReportsFailureAndKeepsTheLevelLatched()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false, FloorClearWorks = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeFalse("an unconfirmed floor clear must not be reported as a successful Auto handoff");
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);
        }

        [Fact]
        public void MaxVerificationFallback_MatchesTheRealBoardThenAutoStillClears()
        {
            // This is the real 8F1C path: SetFanMax(true) is accepted but ineffective, so the
            // controller waits 5 x 1 s and then applies the level ceiling fallback.
            var ec = new SimulatedOmen16Am2 { MaxIneffective = true };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();

            ec.MaxEnableCalls.Should().BeGreaterThan(0);
            ec.LevelCalls.Should().Contain(((byte)100, (byte)100));
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);

            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
        }

        [Fact]
        public void RapidSwitching_EndsOnTheLastSelection()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Quiet", Mode = FanMode.Quiet }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();

            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Default);
        }

        /// <summary>
        /// 8F1C firmware/EC model. Every call is recorded; the level is either a latched manual
        /// value or the BIOS auto level (20).
        /// </summary>
        private sealed class SimulatedOmen16Am2 : IHpWmiBios
        {
            private byte? _manualLevel;            private HpWmiBios.FanMode _mode = HpWmiBios.FanMode.Default;

            /// <summary>Real 8F1C: SetFanMax(true) returns success but the fans do not move.</summary>
            public bool MaxIneffective { get; set; } = true;

            /// <summary>Real 8F1C: SetFanLevel(0,0) clears the manual latch. 8BD4-like boards set false.</summary>
            public bool FloorClearWorks { get; set; } = true;

            public List<(byte fan1, byte fan2)> LevelCalls { get; } = new();
            public List<HpWmiBios.FanMode> ModeCalls { get; } = new();
            public int MaxEnableCalls { get; private set; }
            public int MaxDisableCalls { get; private set; }

            public byte CurrentLevel => _manualLevel ?? BiosAutoLevel;
            public HpWmiBios.FanMode CurrentMode => _mode;

            public bool IsAvailable => true;
            public string Status => "simulated 8F1C";
            public HpWmiBios.ThermalPolicyVersion ThermalPolicy => HpWmiBios.ThermalPolicyVersion.V1;
            public int FanCount => 2;
            public int MaxFanLevel => 55;

            public (int fan1Rpm, int fan2Rpm)? GetFanRpmDirect() => null;

            public (byte fan1, byte fan2)? GetFanLevel() => (CurrentLevel, CurrentLevel);

            public bool SetFanMax(bool enabled)
            {
                if (enabled)
                {
                    MaxEnableCalls++;
                    if (!MaxIneffective)
                    {
                        _manualLevel = ClampedMaxLevel;
                    }
                }
                else
                {
                    MaxDisableCalls++;
                    // Clearing the max latch does NOT clear the manual level on this firmware.
                }

                return true;
            }

            public bool SetFanLevel(byte fan1, byte fan2)
            {
                LevelCalls.Add((fan1, fan2));

                if (fan1 == 0 && fan2 == 0)
                {
                    if (!FloorClearWorks)
                    {
                        return false;
                    }

                    _manualLevel = null;
                    return true;
                }

                // The hint is accepted but ignored while a higher manual level is latched.
                if (_manualLevel.HasValue && fan1 < _manualLevel.Value && fan1 <= BiosAutoLevel)
                {
                    return true;
                }

                _manualLevel = (byte)System.Math.Min(fan1, ClampedMaxLevel);
                return true;
            }

            public bool SetFanMode(HpWmiBios.FanMode mode)
            {
                ModeCalls.Add(mode);
                _mode = mode;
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

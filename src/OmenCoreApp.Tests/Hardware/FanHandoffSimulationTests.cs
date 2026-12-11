using System.Collections.Generic;
using FluentAssertions;
using OmenCore.Hardware;
using OmenCore.Models;
using Xunit;

namespace OmenCoreApp.Tests.Hardware
{
    /// <summary>
    /// Simulation of the 8F1C (OMEN 16-am2xxx, BIOS F.06) firmware/EC, driving the REAL
    /// WmiFanController through the Max -> Auto/Quiet handoff.
    ///
    /// Register semantics come from omen-fan and OmenMon:
    ///  - EC[0x62] "BIOS control": 0x06 = manual, 0x00 = BIOS auto.
    ///  - EC[0x63] timer: the EC reverts to BIOS control when it expires (up to 120 s).
    ///  - WMI SetFanMax/SetFanLevel arm 0x62=0x06; SetFanMode does not clear it.
    ///  - SetFanLevel(0,0) is a level, not the toggle; on this firmware it can be ignored
    ///    while manual mode is latched.
    ///  - The hand-back is EC[0x62]=0x00 (then levels 0x34/0x35=0), which is what
    ///    EcBiosControlRelease writes.
    /// </summary>
    public class FanHandoffSimulationTests
    {
        private const byte BiosAutoLevel = 20;
        private const byte ClampedMaxLevel = 40;

        private static WmiFanController CreateController(SimulatedOmen16Am2 ec, bool floorClearEnabled, bool withEcAccess = true)
        {
            return new WmiFanController(
                null,
                null,
                injectedWmiBios: ec,
                ecAccess: withEcAccess ? ec.Access : null,
                strictFanModeReadback: false,
                allowV1AutoModeFloorClear: floorClearEnabled);
        }

        [Fact]
        public void WmiOnlyWithoutEcAccess_StillReproducesTheStuckLevel()
        {
            // This is the pre-fix architecture: WMI commands only. The EC never gets 0x62=0,
            // so the manual level stays latched even though every command "succeeded".
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: false, withEcAccess: false);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeTrue("the old conservative path trusted the WMI return value");
            ec.CurrentLevel.Should().Be(ClampedMaxLevel, "0x62 stayed 0x06, so the manual level remained");
            ec.BiosControl.Should().Be(0x06);
            ec.LevelCalls.Should().NotContain(((byte)0, (byte)0));
        }

        [Fact]
        public void EcBiosControlRelease_ReturnsToBiosAutoLevel()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);
            ec.BiosControl.Should().Be(0x06);

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeTrue();
            ec.BiosControl.Should().Be(0x00, "0x62 is the BIOS-control toggle that WMI never clears");
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.LastFan1LevelWrite.Should().Be(0, "omen-fan clears the level registers after re-enabling BIOS control");
            ec.LastFan2LevelWrite.Should().Be(0);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Default);
        }

        [Fact]
        public void MaxToQuiet_ReleasesEcManualControlBeforeCoolMode()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Quiet", Mode = FanMode.Quiet }).Should().BeTrue();

            ec.BiosControl.Should().Be(0x00);
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Cool);
        }

        [Fact]
        public void SetPerformanceModeAfterMax_ReleasesEcManualControl()
        {
            // This is the ApplyQuietMode()/tray path, which calls SetPerformanceMode directly
            // instead of going through ApplyPreset.
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            ec.BiosControl.Should().Be(0x06);

            controller.SetPerformanceMode("Cool").Should().BeTrue();

            ec.BiosControl.Should().Be(0x00);
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.CurrentMode.Should().Be(HpWmiBios.FanMode.Cool);
        }

        [Fact]
        public void FloorClearRejectedWithoutEcAccess_ReportsFailure()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false, FloorClearWorks = false };
            using var controller = CreateController(ec, floorClearEnabled: true, withEcAccess: false);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();

            var autoApplied = controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            autoApplied.Should().BeFalse("an unconfirmed handoff must not be reported as a successful Auto");
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);
        }

        [Fact]
        public void MaxVerificationFallback_MatchesTheRealBoardThenEcReleaseClears()
        {
            // Real 8F1C: SetFanMax(true) is accepted but ineffective -> 5 x 1 s verification,
            // then the level ceiling fallback. Auto must still recover through 0x62.
            var ec = new SimulatedOmen16Am2 { MaxIneffective = true };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();

            ec.MaxEnableCalls.Should().BeGreaterThan(0);
            ec.LevelCalls.Should().Contain(((byte)100, (byte)100));
            ec.CurrentLevel.Should().Be(ClampedMaxLevel);

            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto }).Should().BeTrue();
            ec.CurrentLevel.Should().Be(BiosAutoLevel);
            ec.BiosControl.Should().Be(0x00);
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

        [Fact]
        public void UnexpectedEcLayout_IsNeverWrittenBlindly()
        {
            var ec = new SimulatedOmen16Am2 { MaxIneffective = false, BiosControlInitial = 0x33 };
            using var controller = CreateController(ec, floorClearEnabled: true);

            controller.ApplyPreset(new FanPreset { Name = "Max" }).Should().BeTrue();
            controller.ApplyPreset(new FanPreset { Name = "Auto", Mode = FanMode.Auto });

            ec.BiosControlWrites.Should().Be(0, "0x62=0x33 is not the known layout; a blind write can panic the EC");
        }

        /// <summary>
        /// 8F1C firmware/EC model. Every WMI/EC call is recorded; the level is either a latched
        /// manual value or the BIOS auto level (20).
        /// </summary>
        private sealed class SimulatedOmen16Am2 : IHpWmiBios
        {
            private byte? _manualLevel;
            private byte? _biosControl;
            private HpWmiBios.FanMode _mode = HpWmiBios.FanMode.Default;

            public SimulatedOmen16Am2()
            {
                Access = new SimulatedEcAccess(this);
            }

            /// <summary>Real 8F1C: SetFanMax(true) returns success but the fans do not move.</summary>
            public bool MaxIneffective { get; set; } = true;

            /// <summary>Real 8F1C: SetFanLevel(0,0) clears the manual latch. 8BD4-like boards set false.</summary>
            public bool FloorClearWorks { get; set; } = true;

            public byte BiosControlInitial { get; set; } = 0x00;
            public byte BiosControl => _biosControl ?? BiosControlInitial;
            public int BiosControlWrites { get; private set; }
            public byte LastFan1LevelWrite { get; private set; } = 0xFF;
            public byte LastFan2LevelWrite { get; private set; } = 0xFF;

            public IEcAccess Access { get; }
            public List<(byte fan1, byte fan2)> LevelCalls { get; } = new();
            public List<HpWmiBios.FanMode> ModeCalls { get; } = new();
            public int MaxEnableCalls { get; private set; }
            public int MaxDisableCalls { get; private set; }

            public byte CurrentLevel => BiosControl == 0x00 && !_manualLevel.HasValue ? BiosAutoLevel : (_manualLevel ?? BiosAutoLevel);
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
                    ArmManualControl();
                    if (!MaxIneffective)
                    {
                        _manualLevel = ClampedMaxLevel;
                    }
                }
                else
                {
                    MaxDisableCalls++;
                    // Clearing the Max latch does NOT clear 0x62 or the manual level.
                }

                return true;
            }

            public bool SetFanLevel(byte fan1, byte fan2)
            {
                LevelCalls.Add((fan1, fan2));

                if (fan1 == 0 && fan2 == 0)
                {
                    // A level write, not the control toggle. On this firmware it is ignored
                    // while manual mode is latched.
                    if (!FloorClearWorks)
                    {
                        return false;
                    }

                    if (BiosControl == 0x00)
                    {
                        _manualLevel = null;
                    }

                    return true;
                }

                ArmManualControl();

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
                // SetFanMode changes the thermal policy; it does not clear 0x62.
                return true;
            }

            public double? GetTemperature() => 45.0;
            public double? GetGpuTemperature() => 50.0;
            public void ExtendFanCountdown() { }
            public (bool customTgp, bool ppab, int dState)? GetGpuPower() => null;
            public bool SetGpuPower(HpWmiBios.GpuPowerLevel level) => true;
            public HpWmiBios.GpuMode? GetGpuMode() => null;
            public void Dispose() { }

            private void ArmManualControl()
            {
                if (BiosControl == 0x00)
                {
                    _biosControl = 0x06;
                }
            }

            internal byte ReadEc(ushort address) => address switch
            {
                0x62 => BiosControl,
                0x63 => 0x78,
                _ => 0x00
            };

            internal void WriteEc(ushort address, byte value)
            {
                switch (address)
                {
                    case 0x62:
                        BiosControlWrites++;
                        _biosControl = value;
                        if (value == 0x00)
                        {
                            _manualLevel = null;
                        }
                        break;
                    case 0x34:
                        LastFan1LevelWrite = value;
                        break;
                    case 0x35:
                        LastFan2LevelWrite = value;
                        break;
                }
            }
        }

        private sealed class SimulatedEcAccess : IEcAccess
        {
            private readonly SimulatedOmen16Am2 _ec;

            public SimulatedEcAccess(SimulatedOmen16Am2 ec) => _ec = ec;

            public bool IsAvailable => true;
            public bool Initialize(string devicePath) => true;
            public byte ReadByte(ushort address) => _ec.ReadEc(address);
            public void WriteByte(ushort address, byte value) => _ec.WriteEc(address, value);
            public void Dispose() { }
        }
    }
}

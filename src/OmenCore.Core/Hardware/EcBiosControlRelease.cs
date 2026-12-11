using System;
using System.Threading;
using OmenCore.Services;

namespace OmenCore.Hardware
{
    /// <summary>
    /// Hands fan control back to the EC/BIOS by clearing the EC "BIOS control" toggle.
    ///
    /// Why this exists: on V1 OMEN boards the WMI fan commands (SetFanMax / SetFanLevel) put the
    /// EC into manual fan control by writing EC[0x62] = 0x06 and arming the auto-revert timer
    /// (EC[0x63], 120 s). No WMI command clears 0x62 again: SetFanMode(Default) only changes the
    /// thermal policy, and SetFanLevel(0,0) is a fan *level*, not the control toggle - it can
    /// even keep manual mode armed. The firmware only returns control when 0x62 is written 0x00
    /// (or the 120 s timer expires), which is why "Auto" appeared stuck for minutes and then
    /// "eventually worked".
    ///
    /// The EC fan controller (FanController.cs) has always done this on boards with direct EC
    /// fan writes; the WMI controller used on boards like 8F1C never did. omen-fan
    /// (bios_control(True)) and OmenMon (FanArray.SetManual(false)) use the same register, and
    /// PawnIOEcAccess already allowlists 0x62/0x63/0x34/0x35 for writes.
    /// </summary>
    public static class EcBiosControlRelease
    {
        public const ushort BiosControlRegister = 0x62;
        public const ushort Fan1LevelRegister = 0x34;
        public const ushort Fan2LevelRegister = 0x35;

        public const byte BiosControlAuto = 0x00;    // BIOS/EC controls the fans
        public const byte BiosControlManual = 0x06;  // manual fan level in effect

        /// <summary>
        /// Releases EC manual fan control when the register layout matches. Returns true only
        /// when 0x62 read back as "auto" after the write; an unexpected value is left untouched
        /// (some 2025 boards use a different EC layout and blind writes panic the EC).
        /// </summary>
        public static bool TryRelease(IEcAccess? ec, LoggingService? logging, string context)
        {
            if (ec?.IsAvailable != true)
            {
                logging?.Debug($"EC BIOS-control release skipped during {context}: EC access unavailable");
                return false;
            }

            try
            {
                var before = ec.ReadByte(BiosControlRegister);
                if (before == BiosControlAuto)
                {
                    logging?.Info($"EC BIOS-control release ({context}): already in BIOS auto control (0x62=0x00)");
                    return true;
                }

                if (before != BiosControlManual)
                {
                    // A different layout (e.g. OMEN MAX 16-ah). Do not write blindly.
                    logging?.Warn($"EC BIOS-control release skipped during {context}: EC[0x62]=0x{before:X2} is not the known manual value 0x06");
                    return false;
                }

                ec.WriteByte(BiosControlRegister, BiosControlAuto);
                Thread.Sleep(30);

                // omen-fan clears the level registers after re-enabling BIOS control; the BIOS
                // owns the fans from here, so these writes cannot pin a speed.
                ec.WriteByte(Fan1LevelRegister, 0x00);
                ec.WriteByte(Fan2LevelRegister, 0x00);
                Thread.Sleep(30);

                var after = ec.ReadByte(BiosControlRegister);
                if (after == BiosControlAuto)
                {
                    logging?.Info($"✓ EC BIOS-control release ({context}): 0x62 0x06 -> 0x00, levels cleared");
                    return true;
                }

                logging?.Warn($"EC BIOS-control release ({context}) did not stick: 0x62 reads 0x{after:X2}");
                return false;
            }
            catch (Exception ex)
            {
                logging?.Warn($"EC BIOS-control release failed during {context}: {ex.Message}");
                return false;
            }
        }
    }
}

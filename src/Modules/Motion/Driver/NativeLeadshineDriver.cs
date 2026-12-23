using System.Runtime.InteropServices;

namespace AgingTool.Modules.Motion;

internal sealed class NativeLeadshineDriverFactory : ILeadshineDriverFactory
{
    public bool CanLoad(LeadshineCardKind kind, out string error)
    {
        if (!OperatingSystem.IsWindows())
        {
            error = "当前运行环境不是 Windows，无法加载雷赛驱动。";
            return false;
        }

        var fileName = kind == LeadshineCardKind.Dmc ? "LTDMC.dll" : "LTSMC.dll";
        foreach (var candidate in CandidatePaths(fileName))
        {
            if (NativeLibrary.TryLoad(candidate, out var handle))
            {
                NativeLibrary.Free(handle);
                error = "";
                return true;
            }
        }

        error = $"无法加载 {fileName}。";
        return false;
    }

    public ILeadshineDriver Create(LeadshineCardKind kind) => new NativeLeadshineDriver(kind);

    internal static IEnumerable<string> CandidatePaths(string fileName)
    {
        yield return Path.Combine(AppContext.BaseDirectory, fileName);
        yield return fileName;
        var repoLib = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "lib", fileName));
        yield return repoLib;
    }
}

internal sealed class NativeLeadshineDriver : ILeadshineDriver
{
    public NativeLeadshineDriver(LeadshineCardKind kind)
    {
        Kind = kind;
    }

    public LeadshineCardKind Kind { get; }

    public bool TryLoad(out string error) => new NativeLeadshineDriverFactory().CanLoad(Kind, out error);

    public short BoardInit(ushort cardNo, string ip)
    {
        if (Kind == LeadshineCardKind.Dmc)
        {
            var count = LeadshineNative.dmc_board_init();
            return count < 1 ? (short)(count == 0 ? 1 : count) : (short)0;
        }

        var address = string.IsNullOrWhiteSpace(ip) ? "192.168.5.11" : ip;
        return LeadshineNative.smc_board_init(cardNo, 2, address, 115200);
    }

    public short BoardClose(ushort cardNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_board_close()
            : LeadshineNative.smc_board_close(cardNo);

    public short BoardReset(ushort cardNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_board_reset()
            : LeadshineNative.smc_board_reset(cardNo);

    public bool ProbeLink(ushort cardNo)
    {
        try
        {
            if (Kind == LeadshineCardKind.Dmc)
            {
                ushort state = 0;
                var result = LeadshineNative.dmc_LinkState(cardNo, ref state);
                return result == 0 && state != 0;
            }

            var status = LeadshineNative.smc_get_connect_status(cardNo);
            if (status is 0 or 1)
            {
                // 厂商实现里 1 表示已连接；若返回 0 再读轴数确认链路。
                if (status == 1)
                {
                    return true;
                }
            }
            else
            {
                return false;
            }

            uint axes = 0;
            return LeadshineNative.smc_get_total_axes(cardNo, ref axes) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    public short SetEquiv(ushort cardNo, ushort axis, double equiv) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_equiv(cardNo, axis, equiv)
            : LeadshineNative.smc_set_equiv(cardNo, axis, equiv);

    public short SetProfileUnit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_profile_unit(cardNo, axis, minVel, maxVel, tacc, tdec, stopVel)
            : LeadshineNative.smc_set_profile_unit(cardNo, axis, minVel, maxVel, tacc, tdec, stopVel);

    public short PmoveUnit(ushort cardNo, ushort axis, double dist, ushort posiMode) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_pmove_unit(cardNo, axis, dist, posiMode)
            : LeadshineNative.smc_pmove_unit(cardNo, axis, dist, posiMode);

    public short Vmove(ushort cardNo, ushort axis, ushort dir) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_vmove(cardNo, axis, dir)
            : LeadshineNative.smc_vmove(cardNo, axis, dir);

    public short Stop(ushort cardNo, ushort axis, ushort stopMode) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_stop(cardNo, axis, stopMode)
            : LeadshineNative.smc_stop(cardNo, axis, stopMode);

    public short EmergencyStop(ushort cardNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_emg_stop(cardNo)
            : LeadshineNative.smc_emg_stop(cardNo);

    public short CheckDone(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_check_done(cardNo, axis)
            : LeadshineNative.smc_check_done(cardNo, axis);

    public short GetPositionUnit(ushort cardNo, ushort axis, out double position)
    {
        position = 0;
        return Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_get_position_unit(cardNo, axis, ref position)
            : LeadshineNative.smc_get_position_unit(cardNo, axis, ref position);
    }

    public short GetEncoderUnit(ushort cardNo, ushort axis, out double position)
    {
        position = 0;
        return Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_get_encoder_unit(cardNo, axis, ref position)
            : LeadshineNative.smc_get_encoder_unit(cardNo, axis, ref position);
    }

    public short SetPositionUnit(ushort cardNo, ushort axis, double position) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_position_unit(cardNo, axis, position)
            : LeadshineNative.smc_set_position_unit(cardNo, axis, position);

    public short SetEncoderUnit(ushort cardNo, ushort axis, double position) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_encoder_unit(cardNo, axis, position)
            : LeadshineNative.smc_set_encoder_unit(cardNo, axis, position);

    public uint AxisIoStatus(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_axis_io_status(cardNo, axis)
            : LeadshineNative.smc_axis_io_status(cardNo, axis);

    public short WriteServo(ushort cardNo, ushort axis, ushort onOff) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_write_sevon_pin(cardNo, axis, onOff)
            : LeadshineNative.smc_write_sevon_pin(cardNo, axis, onOff);

    public short ReadServo(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_read_sevon_pin(cardNo, axis)
            : LeadshineNative.smc_read_sevon_pin(cardNo, axis);

    public short SetHomeProfileUnit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_home_profile_unit(cardNo, axis, lowVel, highVel, tacc, tdec)
            : LeadshineNative.smc_set_home_profile_unit(cardNo, axis, lowVel, highVel, tacc, tdec);

    public short SetHomeMode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_homemode(cardNo, axis, homeDir, velMode, mode, posSource)
            : LeadshineNative.smc_set_homemode(cardNo, axis, homeDir, velMode, mode, posSource);

    public short HomeMove(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_home_move(cardNo, axis)
            : LeadshineNative.smc_home_move(cardNo, axis);

    public short GetHomeResult(ushort cardNo, ushort axis, out ushort state)
    {
        state = 0;
        return Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_get_home_result(cardNo, axis, ref state)
            : LeadshineNative.smc_get_home_result(cardNo, axis, ref state);
    }

    public short SetBusHomeProfile(ushort cardNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_set_home_profile(cardNo, axis, homeMode, lowVel, highVel, tacc, tdec, offset)
            : LeadshineNative.nmcs_set_home_profile(cardNo, axis, homeMode, lowVel, highVel, tacc, tdec, offset);

    public short BusHomeMove(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_home_move(cardNo, axis)
            : LeadshineNative.nmcs_home_move(cardNo, axis);

    public short ReadInBit(ushort cardNo, ushort bitNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_read_inbit(cardNo, bitNo)
            : LeadshineNative.smc_read_inbit(cardNo, bitNo);

    public short ReadOutBit(ushort cardNo, ushort bitNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_read_outbit(cardNo, bitNo)
            : LeadshineNative.smc_read_outbit(cardNo, bitNo);

    public short WriteOutBit(ushort cardNo, ushort bitNo, ushort onOff) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_write_outbit(cardNo, bitNo, onOff)
            : LeadshineNative.smc_write_outbit(cardNo, bitNo, onOff);

    public uint ReadOutPort(ushort cardNo, ushort portNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_read_outport(cardNo, portNo)
            : LeadshineNative.smc_read_outport(cardNo, portNo);

    public short WriteOutPort(ushort cardNo, ushort portNo, uint value) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_write_outport(cardNo, portNo, value)
            : LeadshineNative.smc_write_outport(cardNo, portNo, value);

    public short WriteOutPortMasked(ushort cardNo, ushort portNo, uint mask, uint value)
    {
        var current = ReadOutPort(cardNo, portNo);
        var next = (current & ~mask) | (value & mask);
        return WriteOutPort(cardNo, portNo, next);
    }
}

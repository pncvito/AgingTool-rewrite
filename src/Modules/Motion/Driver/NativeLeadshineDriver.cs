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

    public short BoardInit(ushort cardNo, string ip, uint baud)
    {
        var address = string.IsNullOrWhiteSpace(ip) ? "192.168.5.11" : ip;
        if (Kind == LeadshineCardKind.Dmc)
        {
            return LeadshineNative.dmc_board_init_eth(cardNo, address);
        }

        return LeadshineNative.smc_board_init(cardNo, 2, address, baud == 0 ? 115200u : baud);
    }

    public short BoardClose(ushort cardNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_board_close()
            : LeadshineNative.smc_board_close(cardNo);

    public short SoftReset(ushort cardNo) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_soft_reset(cardNo)
            : LeadshineNative.smc_soft_reset(cardNo);

    public short ClearBusError(ushort cardNo, ushort channel) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_clear_errcode(cardNo, channel)
            : LeadshineNative.nmcs_clear_errcode(cardNo, channel);

    public short GetNodeOd(ushort cardNo, ushort portNum, ushort nodeNum, ushort index, ushort subIndex, ushort valueLength, out int value)
    {
        if (Kind == LeadshineCardKind.Dmc)
        {
            value = 0;
            return LeadshineNative.nmc_get_node_od(cardNo, portNum, nodeNum, index, subIndex, valueLength, ref value);
        }

        uint raw = 0;
        var result = LeadshineNative.nmcs_get_node_od(cardNo, portNum, nodeNum, index, subIndex, valueLength, ref raw);
        value = unchecked((int)raw);
        return result;
    }

    public short GetBusError(ushort cardNo, ushort channel, out ushort code)
    {
        code = 0;
        return Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_get_errcode(cardNo, channel, ref code)
            : LeadshineNative.nmcs_get_errcode(cardNo, channel, ref code);
    }

    public short GetCardVersion(ushort cardNo, out uint version)
    {
        version = 0;
        return Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_get_card_version(cardNo, ref version)
            : LeadshineNative.smc_get_card_version(cardNo, ref version);
    }

    public short DownloadConfigFile(ushort cardNo, string fileName) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_download_configfile(cardNo, fileName)
            : (short)0;

    public short SetEquiv(ushort cardNo, ushort axis, double equiv) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_equiv(cardNo, axis, equiv)
            : LeadshineNative.smc_set_equiv(cardNo, axis, equiv);

    public short SetOffsetPos(ushort cardNo, ushort axis, double offset) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_set_offset_pos(cardNo, axis, offset)
            : LeadshineNative.nmcs_set_offset_pos(cardNo, axis, offset);

    public short SetSProfile(ushort cardNo, ushort axis, ushort mode, double para) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_s_profile(cardNo, axis, mode, para)
            : LeadshineNative.smc_set_s_profile(cardNo, axis, mode, para);

    public short SetProfileUnit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_profile_unit(cardNo, axis, minVel, maxVel, tacc, tdec, stopVel)
            : LeadshineNative.smc_set_profile_unit(cardNo, axis, minVel, maxVel, tacc, tdec, stopVel);

    public short SetDecStopTime(ushort cardNo, ushort axis, double stopTime) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_dec_stop_time(cardNo, axis, stopTime)
            : LeadshineNative.smc_set_dec_stop_time(cardNo, axis, stopTime);

    public short ReadCurrentSpeedUnit(ushort cardNo, ushort axis, out double speed)
    {
        speed = 0;
        return Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_read_current_speed_unit(cardNo, axis, ref speed)
            : LeadshineNative.smc_read_current_speed_unit(cardNo, axis, ref speed);
    }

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

    public short EnableAxis(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_set_axis_enable(cardNo, axis)
            : LeadshineNative.nmcs_set_axis_enable(cardNo, axis);

    public short DisableAxis(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_set_axis_disable(cardNo, axis)
            : LeadshineNative.nmcs_set_axis_disable(cardNo, axis);

    public short ClearAxisError(ushort cardNo, ushort axis) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.nmc_clear_axis_errcode(cardNo, axis)
            : LeadshineNative.nmcs_clear_axis_errcode(cardNo, axis);

    public bool IsServoOn(ushort cardNo, ushort axis)
    {
        if (Kind == LeadshineCardKind.Dmc)
        {
            ushort state = 0;
            return LeadshineNative.nmc_get_axis_state_machine(cardNo, axis, ref state) == 0 && state == 4;
        }

        return LeadshineNative.smc_read_sevon_pin(cardNo, axis) == 0;
    }

    public short SetHomeProfileUnit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_home_profile_unit(cardNo, axis, lowVel, highVel, tacc, tdec)
            : LeadshineNative.smc_set_home_profile_unit(cardNo, axis, lowVel, highVel, tacc, tdec);

    public short SetHomeMode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_homemode(cardNo, axis, homeDir, velMode, mode, posSource)
            : LeadshineNative.smc_set_homemode(cardNo, axis, homeDir, velMode, mode, posSource);

    public short SetHomePositionUnit(ushort cardNo, ushort axis, ushort enable, double position) =>
        Kind == LeadshineCardKind.Dmc
            ? LeadshineNative.dmc_set_home_position_unit(cardNo, axis, enable, position)
            : LeadshineNative.smc_set_home_position_unit(cardNo, axis, enable, position);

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

    public short BusHomeMove(ushort cardNo, ushort axis, bool etherCat)
    {
        if (Kind == LeadshineCardKind.Dmc)
        {
            return etherCat
                ? LeadshineNative.dmc_home_move(cardNo, axis)
                : LeadshineNative.nmc_home_move(cardNo, axis);
        }

        return LeadshineNative.smc_home_move(cardNo, axis);
    }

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
}

using System.Runtime.InteropServices;

namespace AgingTool.Modules.Motion;

/// <summary>LTSMC / LTDMC 的 P/Invoke。签名按现场插件与厂商 C# 头文件。</summary>
internal static class LeadshineNative
{
    private const string Smc = "LTSMC.dll";
    private const string Dmc = "LTDMC.dll";

    [DllImport(Smc, EntryPoint = "smc_board_init", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_board_init(ushort connectNo, ushort connectType, string connectString, uint baud);

    [DllImport(Smc, EntryPoint = "smc_board_close", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_board_close(ushort connectNo);

    [DllImport(Smc, EntryPoint = "smc_board_reset", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_board_reset(ushort connectNo);

    [DllImport(Smc, EntryPoint = "smc_get_connect_status", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_get_connect_status(ushort connectNo);

    [DllImport(Smc, EntryPoint = "smc_get_total_axes", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_get_total_axes(ushort connectNo, ref uint totalAxis);

    [DllImport(Smc, EntryPoint = "smc_set_equiv", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_equiv(ushort connectNo, ushort axis, double equiv);

    [DllImport(Smc, EntryPoint = "smc_set_profile_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_profile_unit(ushort connectNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel);

    [DllImport(Smc, EntryPoint = "smc_pmove_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_pmove_unit(ushort connectNo, ushort axis, double dist, ushort posiMode);

    [DllImport(Smc, EntryPoint = "smc_vmove", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_vmove(ushort connectNo, ushort axis, ushort dir);

    [DllImport(Smc, EntryPoint = "smc_stop", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_stop(ushort connectNo, ushort axis, ushort stopMode);

    [DllImport(Smc, EntryPoint = "smc_emg_stop", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_emg_stop(ushort connectNo);

    [DllImport(Smc, EntryPoint = "smc_check_done", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_check_done(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "smc_get_position_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_get_position_unit(ushort connectNo, ushort axis, ref double pos);

    [DllImport(Smc, EntryPoint = "smc_get_encoder_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_get_encoder_unit(ushort connectNo, ushort axis, ref double pos);

    [DllImport(Smc, EntryPoint = "smc_set_position_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_position_unit(ushort connectNo, ushort axis, double pos);

    [DllImport(Smc, EntryPoint = "smc_set_encoder_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_encoder_unit(ushort connectNo, ushort axis, double pos);

    [DllImport(Smc, EntryPoint = "smc_axis_io_status", CallingConvention = CallingConvention.StdCall)]
    public static extern uint smc_axis_io_status(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "smc_write_sevon_pin", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_write_sevon_pin(ushort connectNo, ushort axis, ushort onOff);

    [DllImport(Smc, EntryPoint = "smc_read_sevon_pin", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_read_sevon_pin(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "smc_set_home_profile_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_home_profile_unit(ushort connectNo, ushort axis, double lowVel, double highVel, double tacc, double tdec);

    [DllImport(Smc, EntryPoint = "smc_set_homemode", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_homemode(ushort connectNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource);

    [DllImport(Smc, EntryPoint = "smc_home_move", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_home_move(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "smc_get_home_result", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_get_home_result(ushort connectNo, ushort axis, ref ushort state);

    [DllImport(Smc, EntryPoint = "nmcs_set_home_profile", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_set_home_profile(ushort connectNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset);

    [DllImport(Smc, EntryPoint = "nmcs_home_move", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_home_move(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "smc_read_inbit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_read_inbit(ushort connectNo, ushort bitNo);

    [DllImport(Smc, EntryPoint = "smc_read_outbit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_read_outbit(ushort connectNo, ushort bitNo);

    [DllImport(Smc, EntryPoint = "smc_write_outbit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_write_outbit(ushort connectNo, ushort bitNo, ushort onOff);

    [DllImport(Smc, EntryPoint = "smc_read_outport", CallingConvention = CallingConvention.StdCall)]
    public static extern uint smc_read_outport(ushort connectNo, ushort portNo);

    [DllImport(Smc, EntryPoint = "smc_write_outport", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_write_outport(ushort connectNo, ushort portNo, uint value);

    [DllImport(Dmc, EntryPoint = "dmc_board_init", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_board_init();

    [DllImport(Dmc, EntryPoint = "dmc_board_close", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_board_close();

    [DllImport(Dmc, EntryPoint = "dmc_board_reset", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_board_reset();

    [DllImport(Dmc, EntryPoint = "dmc_LinkState", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_LinkState(ushort cardNo, ref ushort state);

    [DllImport(Dmc, EntryPoint = "dmc_set_equiv", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_equiv(ushort cardNo, ushort axis, double equiv);

    [DllImport(Dmc, EntryPoint = "dmc_set_profile_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_profile_unit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel);

    [DllImport(Dmc, EntryPoint = "dmc_pmove_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_pmove_unit(ushort cardNo, ushort axis, double dist, ushort posiMode);

    [DllImport(Dmc, EntryPoint = "dmc_vmove", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_vmove(ushort cardNo, ushort axis, ushort dir);

    [DllImport(Dmc, EntryPoint = "dmc_stop", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_stop(ushort cardNo, ushort axis, ushort stopMode);

    [DllImport(Dmc, EntryPoint = "dmc_emg_stop", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_emg_stop(ushort cardNo);

    [DllImport(Dmc, EntryPoint = "dmc_check_done", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_check_done(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "dmc_get_position_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_get_position_unit(ushort cardNo, ushort axis, ref double pos);

    [DllImport(Dmc, EntryPoint = "dmc_get_encoder_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_get_encoder_unit(ushort cardNo, ushort axis, ref double pos);

    [DllImport(Dmc, EntryPoint = "dmc_set_position_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_position_unit(ushort cardNo, ushort axis, double pos);

    [DllImport(Dmc, EntryPoint = "dmc_set_encoder_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_encoder_unit(ushort cardNo, ushort axis, double pos);

    [DllImport(Dmc, EntryPoint = "dmc_axis_io_status", CallingConvention = CallingConvention.StdCall)]
    public static extern uint dmc_axis_io_status(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "dmc_write_sevon_pin", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_write_sevon_pin(ushort cardNo, ushort axis, ushort onOff);

    [DllImport(Dmc, EntryPoint = "dmc_read_sevon_pin", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_read_sevon_pin(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "dmc_set_home_profile_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_home_profile_unit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec);

    [DllImport(Dmc, EntryPoint = "dmc_set_homemode", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_homemode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort ezCount);

    [DllImport(Dmc, EntryPoint = "dmc_home_move", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_home_move(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "dmc_get_home_result", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_get_home_result(ushort cardNo, ushort axis, ref ushort state);

    [DllImport(Dmc, EntryPoint = "nmc_set_home_profile", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_set_home_profile(ushort cardNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset);

    [DllImport(Dmc, EntryPoint = "nmc_home_move", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_home_move(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "dmc_read_inbit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_read_inbit(ushort cardNo, ushort bitNo);

    [DllImport(Dmc, EntryPoint = "dmc_read_outbit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_read_outbit(ushort cardNo, ushort bitNo);

    [DllImport(Dmc, EntryPoint = "dmc_write_outbit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_write_outbit(ushort cardNo, ushort bitNo, ushort onOff);

    [DllImport(Dmc, EntryPoint = "dmc_read_outport", CallingConvention = CallingConvention.StdCall)]
    public static extern uint dmc_read_outport(ushort cardNo, ushort portNo);

    [DllImport(Dmc, EntryPoint = "dmc_write_outport", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_write_outport(ushort cardNo, ushort portNo, uint value);
}

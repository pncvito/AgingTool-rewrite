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

    [DllImport(Smc, EntryPoint = "smc_soft_reset", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_soft_reset(ushort connectNo);

    [DllImport(Smc, EntryPoint = "smc_get_card_version", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_get_card_version(ushort connectNo, ref uint cardVersion);

    [DllImport(Smc, EntryPoint = "nmcs_clear_errcode", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_clear_errcode(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "nmcs_get_node_od", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_get_node_od(ushort connectNo, ushort portNum, ushort nodeNum, ushort index, ushort subIndex, ushort valueLength, ref uint value);

    [DllImport(Smc, EntryPoint = "nmcs_get_errcode", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_get_errcode(ushort connectNo, ushort channel, ref ushort errcode);

    [DllImport(Smc, EntryPoint = "nmcs_set_axis_enable", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_set_axis_enable(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "nmcs_set_axis_disable", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_set_axis_disable(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "nmcs_clear_axis_errcode", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_clear_axis_errcode(ushort connectNo, ushort axis);

    [DllImport(Smc, EntryPoint = "nmcs_set_offset_pos", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmcs_set_offset_pos(ushort connectNo, ushort axis, double offset);

    [DllImport(Smc, EntryPoint = "smc_set_s_profile", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_s_profile(ushort connectNo, ushort axis, ushort mode, double para);

    [DllImport(Smc, EntryPoint = "smc_set_dec_stop_time", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_dec_stop_time(ushort connectNo, ushort axis, double stopTime);

    [DllImport(Smc, EntryPoint = "smc_read_current_speed_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_read_current_speed_unit(ushort connectNo, ushort axis, ref double speed);

    [DllImport(Smc, EntryPoint = "smc_set_home_position_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short smc_set_home_position_unit(ushort connectNo, ushort axis, ushort enable, double position);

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

    [DllImport(Dmc, EntryPoint = "dmc_board_init_eth", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_board_init_eth(ushort cardNo, string ipaddr);

    [DllImport(Dmc, EntryPoint = "dmc_board_close", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_board_close();

    [DllImport(Dmc, EntryPoint = "dmc_soft_reset", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_soft_reset(ushort cardNo);

    [DllImport(Dmc, EntryPoint = "dmc_get_card_version", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_get_card_version(ushort cardNo, ref uint cardVersion);

    [DllImport(Dmc, EntryPoint = "dmc_download_configfile", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_download_configfile(ushort cardNo, string fileName);

    [DllImport(Dmc, EntryPoint = "nmc_clear_errcode", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_clear_errcode(ushort cardNo, ushort channel);

    [DllImport(Dmc, EntryPoint = "nmc_get_node_od", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_get_node_od(ushort cardNo, ushort portNum, ushort nodeNum, ushort index, ushort subIndex, ushort valueLength, ref int value);

    [DllImport(Dmc, EntryPoint = "nmc_get_errcode", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_get_errcode(ushort cardNo, ushort channel, ref ushort errcode);

    [DllImport(Dmc, EntryPoint = "nmc_set_axis_enable", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_set_axis_enable(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "nmc_set_axis_disable", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_set_axis_disable(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "nmc_clear_axis_errcode", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_clear_axis_errcode(ushort cardNo, ushort axis);

    [DllImport(Dmc, EntryPoint = "nmc_set_offset_pos", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_set_offset_pos(ushort cardNo, ushort axis, double offset);

    [DllImport(Dmc, EntryPoint = "nmc_get_axis_state_machine", CallingConvention = CallingConvention.StdCall)]
    public static extern short nmc_get_axis_state_machine(ushort cardNo, ushort axis, ref ushort state);

    [DllImport(Dmc, EntryPoint = "dmc_set_s_profile", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_s_profile(ushort cardNo, ushort axis, ushort mode, double para);

    [DllImport(Dmc, EntryPoint = "dmc_set_dec_stop_time", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_dec_stop_time(ushort cardNo, ushort axis, double stopTime);

    [DllImport(Dmc, EntryPoint = "dmc_read_current_speed_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_read_current_speed_unit(ushort cardNo, ushort axis, ref double speed);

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

    [DllImport(Dmc, EntryPoint = "dmc_set_home_position_unit", CallingConvention = CallingConvention.StdCall)]
    public static extern short dmc_set_home_position_unit(ushort cardNo, ushort axis, ushort enable, double position);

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

namespace AgingTool.Modules.Motion;

/// <summary>
/// 雷赛驱动的可替换入口。生产实现走 LTSMC / LTDMC；测试注入替身，不加载原生 DLL。
/// 所有方法都假定调用方已经把驱动调用串行化。
/// </summary>
internal interface ILeadshineDriver
{
    LeadshineCardKind Kind { get; }

    bool TryLoad(out string error);

    short BoardInit(ushort cardNo, string ip);

    short BoardClose(ushort cardNo);

    short BoardReset(ushort cardNo);

    /// <summary>通讯探测。返回 false 表示本次心跳失败。</summary>
    bool ProbeLink(ushort cardNo);

    short SetEquiv(ushort cardNo, ushort axis, double equiv);

    short SetProfileUnit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel);

    short PmoveUnit(ushort cardNo, ushort axis, double dist, ushort posiMode);

    short Vmove(ushort cardNo, ushort axis, ushort dir);

    short Stop(ushort cardNo, ushort axis, ushort stopMode);

    short EmergencyStop(ushort cardNo);

    /// <summary>1 空闲，0 运动中，负值表示读失败。</summary>
    short CheckDone(ushort cardNo, ushort axis);

    short GetPositionUnit(ushort cardNo, ushort axis, out double position);

    short GetEncoderUnit(ushort cardNo, ushort axis, out double position);

    short SetPositionUnit(ushort cardNo, ushort axis, double position);

    short SetEncoderUnit(ushort cardNo, ushort axis, double position);

    uint AxisIoStatus(ushort cardNo, ushort axis);

    short WriteServo(ushort cardNo, ushort axis, ushort onOff);

    short ReadServo(ushort cardNo, ushort axis);

    short SetHomeProfileUnit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec);

    short SetHomeMode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource);

    short HomeMove(ushort cardNo, ushort axis);

    short GetHomeResult(ushort cardNo, ushort axis, out ushort state);

    short SetBusHomeProfile(ushort cardNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset);

    short BusHomeMove(ushort cardNo, ushort axis);

    short ReadInBit(ushort cardNo, ushort bitNo);

    short ReadOutBit(ushort cardNo, ushort bitNo);

    short WriteOutBit(ushort cardNo, ushort bitNo, ushort onOff);

    uint ReadOutPort(ushort cardNo, ushort portNo);

    short WriteOutPort(ushort cardNo, ushort portNo, uint value);

    /// <summary>按掩码改输出。没有硬件掩码指令时由实现做读改写。</summary>
    short WriteOutPortMasked(ushort cardNo, ushort portNo, uint mask, uint value);
}

internal interface ILeadshineDriverFactory
{
    bool CanLoad(LeadshineCardKind kind, out string error);

    ILeadshineDriver Create(LeadshineCardKind kind);
}

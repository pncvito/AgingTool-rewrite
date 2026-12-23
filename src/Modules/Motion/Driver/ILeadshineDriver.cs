namespace AgingTool.Modules.Motion;

/// <summary>
/// 雷赛驱动的可替换入口。生产实现走 LTSMC / LTDMC；测试注入替身，不加载原生 DLL。
/// 调用方通过 <see cref="SynchronizedLeadshineCard"/> 把单次调用串行化。
/// </summary>
internal interface ILeadshineDriver
{
    LeadshineCardKind Kind { get; }

    bool TryLoad(out string error);

    short BoardInit(ushort cardNo, string ip, uint baud);

    short BoardClose(ushort cardNo);

    short SoftReset(ushort cardNo);

    short ClearBusError(ushort cardNo, ushort channel);

    short GetNodeOd(ushort cardNo, ushort portNum, ushort nodeNum, ushort index, ushort subIndex, ushort valueLength, out int value);

    short GetBusError(ushort cardNo, ushort channel, out ushort code);

    short GetCardVersion(ushort cardNo, out uint version);

    short DownloadConfigFile(ushort cardNo, string fileName);

    short SetEquiv(ushort cardNo, ushort axis, double equiv);

    short SetOffsetPos(ushort cardNo, ushort axis, double offset);

    short SetSProfile(ushort cardNo, ushort axis, ushort mode, double para);

    short SetProfileUnit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel);

    short SetDecStopTime(ushort cardNo, ushort axis, double stopTime);

    short ReadCurrentSpeedUnit(ushort cardNo, ushort axis, out double speed);

    short PmoveUnit(ushort cardNo, ushort axis, double dist, ushort posiMode);

    short Vmove(ushort cardNo, ushort axis, ushort dir);

    short Stop(ushort cardNo, ushort axis, ushort stopMode);

    short EmergencyStop(ushort cardNo);

    short CheckDone(ushort cardNo, ushort axis);

    short GetPositionUnit(ushort cardNo, ushort axis, out double position);

    short GetEncoderUnit(ushort cardNo, ushort axis, out double position);

    short SetPositionUnit(ushort cardNo, ushort axis, double position);

    short SetEncoderUnit(ushort cardNo, ushort axis, double position);

    uint AxisIoStatus(ushort cardNo, ushort axis);

    short EnableAxis(ushort cardNo, ushort axis);

    short DisableAxis(ushort cardNo, ushort axis);

    short ClearAxisError(ushort cardNo, ushort axis);

    bool IsServoOn(ushort cardNo, ushort axis);

    short SetHomeProfileUnit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec);

    short SetHomeMode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource);

    short SetHomePositionUnit(ushort cardNo, ushort axis, ushort enable, double position);

    short HomeMove(ushort cardNo, ushort axis);

    short GetHomeResult(ushort cardNo, ushort axis, out ushort state);

    short SetBusHomeProfile(ushort cardNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset);

    short BusHomeMove(ushort cardNo, ushort axis, bool etherCat);

    short ReadInBit(ushort cardNo, ushort bitNo);

    short ReadOutBit(ushort cardNo, ushort bitNo);

    short WriteOutBit(ushort cardNo, ushort bitNo, ushort onOff);
}

internal interface ILeadshineDriverFactory
{
    bool CanLoad(LeadshineCardKind kind, out string error);

    ILeadshineDriver Create(LeadshineCardKind kind);
}

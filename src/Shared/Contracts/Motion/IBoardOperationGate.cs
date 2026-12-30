namespace AgingTool.Shared.Contracts.Motion;

/// <summary>板卡连接、复位、启动老化、回零、寻限位共用的占用种类。</summary>
public enum BoardOperation
{
    Idle = 0,
    Connecting = 1,
    Resetting = 2,
    StartingAging = 3,
    Homing = 4,
    LimitSearch = 5,
}

/// <summary>
/// 连接 / 复位与启动老化、回零、寻限位互斥。占用失败时调用方必须拒绝本次操作。
/// </summary>
public interface IBoardOperationGate
{
    BoardOperation Current { get; }

    bool IsBusy { get; }

    bool TryEnter(BoardOperation operation);

    void Exit(BoardOperation operation);
}

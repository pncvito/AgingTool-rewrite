namespace AgingTool.Shared.Contracts.Motion;

/// <summary>进程内单例占用门。空闲时才能进入下一项板卡相关长操作。</summary>
public sealed class BoardOperationGate : IBoardOperationGate
{
    public const string BusyMessage = "板卡正在连接、复位、回零、寻限位或启动老化，请稍候。";

    private int _current;

    public BoardOperation Current => (BoardOperation)Volatile.Read(ref _current);

    public bool IsBusy => Current != BoardOperation.Idle;

    public bool TryEnter(BoardOperation operation)
    {
        if (operation == BoardOperation.Idle)
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        return Interlocked.CompareExchange(ref _current, (int)operation, (int)BoardOperation.Idle)
            == (int)BoardOperation.Idle;
    }

    public void Exit(BoardOperation operation)
    {
        Interlocked.CompareExchange(ref _current, (int)BoardOperation.Idle, (int)operation);
    }
}

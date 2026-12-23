namespace AgingTool.App.Services;

public sealed class ToastItem
{
    public ToastItem(Guid id, string message, ToastKind kind, DateTimeOffset expiresAt)
    {
        Id = id;
        Message = message;
        Kind = kind;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; }

    public string Message { get; }

    public ToastKind Kind { get; }

    public DateTimeOffset ExpiresAt { get; }
}

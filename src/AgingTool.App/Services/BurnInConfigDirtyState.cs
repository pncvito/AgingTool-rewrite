namespace AgingTool.App.Services;

/// <summary>Process-wide dirty flag. Defaults to clean until T21 marks unsaved recipe edits.</summary>
public sealed class BurnInConfigDirtyState : IBurnInConfigDirtyState
{
    private bool _isDirty;

    public bool IsDirty => _isDirty;

    public event Action? Changed;

    public void SetDirty(bool isDirty)
    {
        if (_isDirty == isDirty)
        {
            return;
        }

        _isDirty = isDirty;
        Changed?.Invoke();
    }
}

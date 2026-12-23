namespace AgingTool.App.Services;

/// <summary>Detects other visible dialogs besides App-layer Dialogs (SPEC FR-07).</summary>
public interface IVisibleDialogProbe
{
    bool HasVisibleDialog();
}

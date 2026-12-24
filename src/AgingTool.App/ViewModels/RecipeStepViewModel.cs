using System.Collections.ObjectModel;
using System.Text.Json;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Commands;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>老化步骤卡片。支持命名、启用、折叠，以及增删轴/气缸/信号行。</summary>
public sealed class RecipeStepViewModel : BindableBase
{
    private readonly Action _changed;
    private readonly Func<bool> _canEdit;
    private string _taskName = "";
    private bool _enabled = true;
    private bool _isExpanded = true;
    private string _errorText = "";
    private bool _hasError;

    public RecipeStepViewModel(Action changed, Func<bool> canEdit)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _canEdit = canEdit ?? throw new ArgumentNullException(nameof(canEdit));

        AddAxisCommand = new DelegateCommand(AddAxis, CanEditNow);
        AddSafeAxisCommand = new DelegateCommand(AddSafeAxis, CanEditNow);
        AddCylinderCommand = new DelegateCommand(AddCylinder, CanEditNow);
        AddDoCommand = new DelegateCommand(AddDo, CanEditNow);
        AddDiCommand = new DelegateCommand(AddDi, CanEditNow);
        DeleteAxisCommand = new DelegateCommand<RecipeAxisRowViewModel>(DeleteAxis, _ => CanEditNow());
        DeleteSafeAxisCommand = new DelegateCommand<RecipeAxisRowViewModel>(DeleteSafeAxis, _ => CanEditNow());
        DeleteCylinderCommand = new DelegateCommand<RecipeCylinderRowViewModel>(DeleteCylinder, _ => CanEditNow());
        DeleteDoCommand = new DelegateCommand<RecipeDoRowViewModel>(DeleteDo, _ => CanEditNow());
        DeleteDiCommand = new DelegateCommand<RecipeDiRowViewModel>(DeleteDi, _ => CanEditNow());
        ToggleExpandCommand = new DelegateCommand(ToggleExpand);
    }

    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public ObservableCollection<RecipeAxisRowViewModel> Axes { get; } = [];

    public ObservableCollection<RecipeAxisRowViewModel> SafeAxes { get; } = [];

    public ObservableCollection<RecipeCylinderRowViewModel> Cylinders { get; } = [];

    public ObservableCollection<RecipeDoRowViewModel> DoSignals { get; } = [];

    public ObservableCollection<RecipeDiRowViewModel> DiSignals { get; } = [];

    public DelegateCommand AddAxisCommand { get; }

    public DelegateCommand AddSafeAxisCommand { get; }

    public DelegateCommand AddCylinderCommand { get; }

    public DelegateCommand AddDoCommand { get; }

    public DelegateCommand AddDiCommand { get; }

    public DelegateCommand<RecipeAxisRowViewModel> DeleteAxisCommand { get; }

    public DelegateCommand<RecipeAxisRowViewModel> DeleteSafeAxisCommand { get; }

    public DelegateCommand<RecipeCylinderRowViewModel> DeleteCylinderCommand { get; }

    public DelegateCommand<RecipeDoRowViewModel> DeleteDoCommand { get; }

    public DelegateCommand<RecipeDiRowViewModel> DeleteDiCommand { get; }

    public DelegateCommand ToggleExpandCommand { get; }

    public string TaskName
    {
        get => _taskName;
        set
        {
            if (SetProperty(ref _taskName, value ?? ""))
            {
                _changed();
            }
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                _changed();
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                RaisePropertyChanged(nameof(ExpandButtonText));
            }
        }
    }

    public string ExpandButtonText => IsExpanded ? "折叠" : "展开";

    public string ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public static RecipeStepViewModel FromTask(BurnInTask task, Action changed, Func<bool> canEdit)
    {
        ArgumentNullException.ThrowIfNull(task);
        var step = new RecipeStepViewModel(changed, canEdit)
        {
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(task.ExtensionData),
        };
        step._taskName = task.TaskName ?? "";
        step._enabled = task.Enabled;
        foreach (var axis in task.Axes ?? [])
        {
            if (axis is not null)
            {
                step.Axes.Add(RecipeAxisRowViewModel.FromAxis(axis, changed, isSafeAxis: false));
            }
        }

        foreach (var axis in task.SafeAxes ?? [])
        {
            if (axis is not null)
            {
                step.SafeAxes.Add(RecipeAxisRowViewModel.FromAxis(axis, changed, isSafeAxis: true));
            }
        }

        foreach (var cylinder in task.Cylinders ?? [])
        {
            if (cylinder is not null)
            {
                step.Cylinders.Add(RecipeCylinderRowViewModel.FromCylinder(cylinder, changed));
            }
        }

        foreach (var signal in task.DoSignals ?? [])
        {
            if (signal is not null)
            {
                step.DoSignals.Add(RecipeDoRowViewModel.FromSignal(signal, changed));
            }
        }

        foreach (var signal in task.DiSignals ?? [])
        {
            if (signal is not null)
            {
                step.DiSignals.Add(RecipeDiRowViewModel.FromSignal(signal, changed));
            }
        }

        return step;
    }

    public BurnInTask ToTask() =>
        new()
        {
            TaskName = TaskName,
            Enabled = Enabled,
            Axes = Axes.Select(row => row.ToAxis()).ToList(),
            SafeAxes = SafeAxes.Select(row => row.ToAxis()).ToList(),
            Cylinders = Cylinders.Select(row => row.ToCylinder()).ToList(),
            DoSignals = DoSignals.Select(row => row.ToSignal()).ToList(),
            DiSignals = DiSignals.Select(row => row.ToSignal()).ToList(),
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(ExtensionData),
        };

    public void SetErrors(IReadOnlyList<string> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        HasError = messages.Count > 0;
        ErrorText = string.Join(Environment.NewLine, messages);
        if (HasError)
        {
            IsExpanded = true;
        }
    }

    public void RaiseEditCommands()
    {
        AddAxisCommand.RaiseCanExecuteChanged();
        AddSafeAxisCommand.RaiseCanExecuteChanged();
        AddCylinderCommand.RaiseCanExecuteChanged();
        AddDoCommand.RaiseCanExecuteChanged();
        AddDiCommand.RaiseCanExecuteChanged();
        DeleteAxisCommand.RaiseCanExecuteChanged();
        DeleteSafeAxisCommand.RaiseCanExecuteChanged();
        DeleteCylinderCommand.RaiseCanExecuteChanged();
        DeleteDoCommand.RaiseCanExecuteChanged();
        DeleteDiCommand.RaiseCanExecuteChanged();
    }

    public void AddAxis()
    {
        if (!CanEditNow())
        {
            return;
        }

        Axes.Add(new RecipeAxisRowViewModel(_changed, isSafeAxis: false));
        _changed();
    }

    public void AddSafeAxis()
    {
        if (!CanEditNow())
        {
            return;
        }

        SafeAxes.Add(new RecipeAxisRowViewModel(_changed, isSafeAxis: true));
        _changed();
    }

    public void AddCylinder()
    {
        if (!CanEditNow())
        {
            return;
        }

        Cylinders.Add(new RecipeCylinderRowViewModel(_changed));
        _changed();
    }

    public void AddDo()
    {
        if (!CanEditNow())
        {
            return;
        }

        DoSignals.Add(new RecipeDoRowViewModel(_changed));
        _changed();
    }

    public void AddDi()
    {
        if (!CanEditNow())
        {
            return;
        }

        DiSignals.Add(new RecipeDiRowViewModel(_changed));
        _changed();
    }

    private void DeleteAxis(RecipeAxisRowViewModel? row)
    {
        if (row is null || !CanEditNow() || !Axes.Remove(row))
        {
            return;
        }

        _changed();
    }

    private void DeleteSafeAxis(RecipeAxisRowViewModel? row)
    {
        if (row is null || !CanEditNow() || !SafeAxes.Remove(row))
        {
            return;
        }

        _changed();
    }

    private void DeleteCylinder(RecipeCylinderRowViewModel? row)
    {
        if (row is null || !CanEditNow() || !Cylinders.Remove(row))
        {
            return;
        }

        _changed();
    }

    private void DeleteDo(RecipeDoRowViewModel? row)
    {
        if (row is null || !CanEditNow() || !DoSignals.Remove(row))
        {
            return;
        }

        _changed();
    }

    private void DeleteDi(RecipeDiRowViewModel? row)
    {
        if (row is null || !CanEditNow() || !DiSignals.Remove(row))
        {
            return;
        }

        _changed();
    }

    private void ToggleExpand() => IsExpanded = !IsExpanded;

    private bool CanEditNow() => _canEdit();
}

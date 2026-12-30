using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Events;
using Prism.Regions;

namespace AgingTool.Tests.Wpf;

public class RecipeViewModelTests
{
    [Fact]
    public void Load_populates_run_settings_and_steps_without_marking_dirty()
    {
        using var harness = Harness.Create();
        Assert.False(harness.ViewModel.IsDirty);
        Assert.False(harness.Dirty.IsDirty);
        Assert.Equal(3, harness.ViewModel.RepeatTimes);
        Assert.Equal(RunMode.Cycle, harness.ViewModel.RunMode);
        var step = Assert.Single(harness.ViewModel.Steps);
        Assert.Equal("往复", step.TaskName);
        Assert.Equal("X", Assert.Single(step.Axes).AxisName);
        Assert.Equal("Mutex-A", Assert.Single(step.Axes).MutexGroup);
        Assert.True(harness.Store.Config.DryRun);
    }

    [Fact]
    public void Editing_steps_add_delete_reorder_and_fold_marks_dirty()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);

        harness.ViewModel.AddStep();
        Assert.Equal(2, harness.ViewModel.Steps.Count);
        Assert.True(harness.ViewModel.IsDirty);
        Assert.True(harness.Dirty.IsDirty);

        var second = harness.ViewModel.Steps[1];
        second.AddAxis();
        second.AddSafeAxis();
        second.AddCylinder();
        second.AddDo();
        second.AddDi();
        Assert.Single(second.Axes);
        Assert.Single(second.SafeAxes);
        Assert.Single(second.Cylinders);
        Assert.Single(second.DoSignals);
        Assert.Single(second.DiSignals);

        second.Axes[0].AxisName = "Y";
        Assert.Equal("Y", second.Axes[0].AxisName);

        second.IsExpanded = true;
        second.ToggleExpandCommand.Execute();
        Assert.False(second.IsExpanded);
        second.ToggleExpandCommand.Execute();
        Assert.True(second.IsExpanded);

        harness.ViewModel.MoveStepUp(second);
        Assert.Same(second, harness.ViewModel.Steps[0]);
        harness.ViewModel.MoveStepDown(second);
        Assert.Same(second, harness.ViewModel.Steps[1]);

        second.DeleteAxisCommand.Execute(second.Axes[0]);
        Assert.Empty(second.Axes);

        harness.ViewModel.DeleteStep(second);
        Assert.Single(harness.ViewModel.Steps);
        Assert.True(harness.Dirty.IsDirty);
        Assert.Contains(RecipeViewModel.UnsavedHintText, harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_rejects_invalid_config_expands_error_steps_and_does_not_write()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        var step = harness.ViewModel.Steps[0];
        step.IsExpanded = false;
        step.Axes[0].AxisGroup = "";
        step.Axes[0].SpeedName = "";

        await harness.ViewModel.SaveAsync();

        Assert.Equal(0, harness.Store.SaveCalls);
        Assert.True(step.HasError);
        Assert.True(step.IsExpanded);
        Assert.Contains("轴组", step.ErrorText, StringComparison.Ordinal);
        Assert.Contains(harness.Dialogs.Informs, message => message.Contains("校验失败", StringComparison.Ordinal));
        Assert.True(harness.Dirty.IsDirty);
        Assert.Contains(harness.Log.Recorded, entry => entry.Action == "保存配置" && !entry.Success);
    }

    [Fact]
    public async Task Save_writes_ui_fields_preserves_file_only_fields_and_clears_dirty()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.RepeatTimes = 9;
        Assert.True(harness.Dirty.IsDirty);

        await harness.ViewModel.SaveAsync();

        Assert.Equal(1, harness.Store.SaveCalls);
        Assert.NotNull(harness.Store.LastSaved);
        Assert.Equal(9, harness.Store.LastSaved!.RepeatTimes);
        Assert.True(harness.Store.LastSaved.DryRun);
        Assert.Equal(4, harness.Store.LastSaved.MaxConsecutiveFailures);
        Assert.False(harness.Store.LastSaved.StopOnDiAssertFail);
        Assert.False(harness.Store.LastSaved.StopOnAxisAlarm);
        Assert.Equal("Keep-Group", Assert.Single(harness.Store.LastSaved.MutexGroups).GroupName);
        Assert.Equal("Mutex-A", Assert.Single(Assert.Single(harness.Store.LastSaved.Tasks).Axes).MutexGroup);
        Assert.False(harness.ViewModel.IsDirty);
        Assert.False(harness.Dirty.IsDirty);
        Assert.Contains(harness.Toasts.Shown, item => item.Message.Contains("已保存", StringComparison.Ordinal));
        Assert.Contains(harness.Log.Recorded, entry => entry.Action == "保存配置" && entry.Success);
    }

    [Fact]
    public void Load_asks_to_discard_unsaved_changes_and_defaults_to_no()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.RepeatTimes = 12;
        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;
        var loadsBefore = harness.Store.LoadCalls;

        harness.ViewModel.Load();

        Assert.Equal(loadsBefore, harness.Store.LoadCalls);
        Assert.Equal(12, harness.ViewModel.RepeatTimes);
        Assert.True(harness.ViewModel.IsDirty);
        Assert.Contains(RecipeViewModel.DiscardUnsavedConfirmMessage, harness.Dialogs.Confirms);
        Assert.False(ConfirmDialogPolicy.DefaultResult);
    }

    [Fact]
    public void Load_discards_unsaved_changes_only_after_explicit_yes()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.RepeatTimes = 12;
        harness.Store.Config.RepeatTimes = 5;
        harness.Dialogs.NextConfirmResult = true;

        harness.ViewModel.Load();

        Assert.Equal(5, harness.ViewModel.RepeatTimes);
        Assert.False(harness.ViewModel.IsDirty);
        Assert.False(harness.Dirty.IsDirty);
        Assert.Contains(RecipeViewModel.DiscardUnsavedConfirmMessage, harness.Dialogs.Confirms);
        Assert.Contains(harness.Log.Recorded, entry => entry.Action == "加载配置" && entry.Success);
    }

    [Theory]
    [InlineData(AgingEngineState.Prechecking)]
    [InlineData(AgingEngineState.Running)]
    [InlineData(AgingEngineState.Paused)]
    [InlineData(AgingEngineState.Stopping)]
    public async Task Aging_active_locks_the_page_read_only_and_refuses_save(AgingEngineState state)
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Engine.SetState(state);

        Assert.True(harness.ViewModel.IsReadOnly);
        Assert.True(harness.ViewModel.ShowReadOnlyBanner);
        Assert.False(harness.ViewModel.CanEditControls);
        Assert.False(harness.ViewModel.SaveCommand.CanExecute());
        Assert.False(harness.ViewModel.AddStepCommand.CanExecute());
        Assert.False(harness.ViewModel.LoadCommand.CanExecute());
        Assert.False(harness.ViewModel.FindAllTravelCommand.CanExecute());

        var original = harness.ViewModel.RepeatTimes;
        harness.ViewModel.RepeatTimes = original + 3;
        Assert.Equal(original, harness.ViewModel.RepeatTimes);

        await harness.ViewModel.SaveAsync();
        Assert.Equal(0, harness.Store.SaveCalls);
        Assert.Contains(harness.Dialogs.Informs, message => message.Contains("不能保存配置", StringComparison.Ordinal));
    }

    [Fact]
    public void Leaving_running_unlocks_the_page()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Engine.SetState(AgingEngineState.Running);
        Assert.True(harness.ViewModel.IsReadOnly);

        harness.Engine.SetState(AgingEngineState.Stopped);
        Assert.False(harness.ViewModel.IsReadOnly);
        Assert.True(harness.ViewModel.SaveCommand.CanExecute());
    }

    [Fact]
    public async Task Find_travel_updates_start_end_and_marks_unsaved()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.FindTravelSafetyDistance = 3;
        harness.ViewModel.FindTravelMaxDistance = 400;
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.NextFindTravelResult = FindTravelResult.Ok(-12.5, 40.0);

        var axis = harness.ViewModel.Steps[0].Axes[0];
        await harness.ViewModel.FindTravelAsync(axis);

        var call = Assert.Single(harness.Debug.FindTravelRequests);
        Assert.Equal("X", call.AxisName);
        Assert.Equal(3, call.SafetyDistance);
        Assert.Equal(400, call.MaxTravel);
        Assert.Equal(-12.5, axis.StartPos);
        Assert.Equal(40.0, axis.EndPos);

        harness.Debug.NextFindTravelResult = FindTravelResult.Ok(-12.1234, 40.5678, -12.1234, 40.5678);
        await harness.ViewModel.FindTravelAsync(axis);
        Assert.Equal(-12.123, axis.StartPos);
        Assert.Equal(40.568, axis.EndPos);
        Assert.True(harness.ViewModel.IsDirty);
        Assert.True(harness.Dirty.IsDirty);
        Assert.Contains("尚未保存", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains(RecipeViewModel.FindTravelConfirmMessage, harness.Dialogs.Confirms);
    }

    [Fact]
    public async Task Find_travel_confirm_defaults_to_no_and_does_not_move()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;

        await harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].Axes[0]);

        Assert.Empty(harness.Debug.FindTravelCalls);
        Assert.Contains(RecipeViewModel.FindTravelConfirmMessage, harness.Dialogs.Confirms);
        Assert.False(harness.ViewModel.IsDirty);
    }

    [Fact]
    public async Task Find_travel_rejects_unhomed_axis_with_a_prompt()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = false });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Dialogs.NextConfirmResult = true;

        harness.Debug.PrecheckFailure = "轴 X 未回零，请先回零。";
        await harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].Axes[0]);

        Assert.Empty(harness.Debug.FindTravelCalls);
        Assert.Contains(harness.Dialogs.Informs, message => message.Contains("未回零", StringComparison.Ordinal));
        Assert.Contains("未回零", harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_travel_skips_safety_axes_and_surfaces_debug_failures()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(
            new AxisStatus { Name = "X", IsHomed = true },
            new AxisStatus { Name = "Z", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.Steps[0].AddSafeAxis();
        harness.ViewModel.Steps[0].SafeAxes[0].AxisName = "Z";
        harness.Dialogs.NextConfirmResult = true;

        Assert.False(harness.ViewModel.FindTravelCommand.CanExecute(harness.ViewModel.Steps[0].SafeAxes[0]));
        await harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].SafeAxes[0]);
        Assert.Empty(harness.Debug.FindTravelCalls);
        Assert.Contains(harness.Dialogs.Informs, message => message.Contains("安全轴", StringComparison.Ordinal));

        harness.Debug.NextFindTravelResult = FindTravelResult.Fail("轴 X 正在运动。");
        await harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].Axes[0]);
        Assert.Single(harness.Debug.FindTravelCalls);
        Assert.Contains("正在运动", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.False(harness.ViewModel.IsFindingTravel);
    }

    [Fact]
    public async Task Find_all_travel_visits_each_reciprocating_axis_once()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(
            new AxisStatus { Name = "X", IsHomed = true },
            new AxisStatus { Name = "Y", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.Steps[0].AddAxis();
        harness.ViewModel.Steps[0].Axes[1].AxisName = "Y";
        harness.ViewModel.Steps[0].Axes[1].AxisGroup = "G";
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelResults["X"] = FindTravelResult.Ok(0, 10);
        harness.Debug.FindTravelResults["Y"] = FindTravelResult.Ok(1, 20);

        await harness.ViewModel.FindAllTravelAsync();

        Assert.Equal(["X", "Y"], harness.Debug.FindTravelCalls.ToArray());
        Assert.Equal(0, harness.ViewModel.Steps[0].Axes[0].StartPos);
        Assert.Equal(10, harness.ViewModel.Steps[0].Axes[0].EndPos);
        Assert.Equal(1, harness.ViewModel.Steps[0].Axes[1].StartPos);
        Assert.Equal(20, harness.ViewModel.Steps[0].Axes[1].EndPos);
        Assert.True(harness.Dirty.IsDirty);
    }

    [Fact]
    public async Task Stop_find_travel_calls_debug_stop_all()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var find = harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].Axes[0]);
        await WaitUntilAsync(() => harness.ViewModel.IsFindingTravel);
        Assert.True(harness.ViewModel.StopFindTravelCommand.CanExecute());
        Assert.False(harness.ViewModel.SaveCommand.CanExecute());

        await harness.ViewModel.StopFindTravelAsync();
        Assert.Equal(1, harness.Debug.StopAllCalls);

        harness.Debug.FindTravelGate.TrySetResult();
        await find;
        Assert.False(harness.ViewModel.IsFindingTravel);
    }

    [Fact]
    public async Task Find_all_travel_stops_the_batch_when_stop_is_requested()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(
            new AxisStatus { Name = "X", IsHomed = true },
            new AxisStatus { Name = "Y", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.Steps[0].AddAxis();
        harness.ViewModel.Steps[0].Axes[1].AxisName = "Y";
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelResults["X"] = FindTravelResult.Ok(0, 10);
        harness.Debug.FindTravelResults["Y"] = FindTravelResult.Ok(1, 20);
        harness.Debug.FindTravelGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var find = harness.ViewModel.FindAllTravelAsync();
        await WaitUntilAsync(() => harness.Debug.FindTravelCalls.Count == 1);
        await harness.ViewModel.StopFindTravelAsync();
        harness.Debug.FindTravelGate.TrySetResult();
        await find;

        Assert.Equal(["X"], harness.Debug.FindTravelCalls.ToArray());
        Assert.DoesNotContain("寻限位完成", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("已停止", harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_all_travel_stops_the_batch_after_an_axis_fails()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(
            new AxisStatus { Name = "X", IsHomed = true },
            new AxisStatus { Name = "Y", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.Steps[0].AddAxis();
        harness.ViewModel.Steps[0].Axes[1].AxisName = "Y";
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelResults["X"] = FindTravelResult.Fail("轴 X 寻限位失败。");
        harness.Debug.FindTravelResults["Y"] = FindTravelResult.Ok(1, 20);

        await harness.ViewModel.FindAllTravelAsync();

        Assert.Equal(["X"], harness.Debug.FindTravelCalls.ToArray());
        Assert.DoesNotContain("寻限位完成", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("失败", harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_all_travel_skips_disabled_steps_and_disabled_axes()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(
            new AxisStatus { Name = "X", IsHomed = true },
            new AxisStatus { Name = "Y", IsHomed = true },
            new AxisStatus { Name = "Z", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.Steps[0].AddAxis();
        harness.ViewModel.Steps[0].Axes[1].AxisName = "Y";
        harness.ViewModel.Steps[0].Axes[1].Enabled = false;
        harness.ViewModel.AddStep();
        harness.ViewModel.Steps[1].AddAxis();
        harness.ViewModel.Steps[1].Axes[0].AxisName = "Z";
        harness.ViewModel.Steps[1].Enabled = false;
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelResults["X"] = FindTravelResult.Ok(0, 10);

        await harness.ViewModel.FindAllTravelAsync();

        Assert.Equal(["X"], harness.Debug.FindTravelCalls.ToArray());
    }

    [Fact]
    public async Task Find_travel_moves_enabled_safety_axes_to_the_safe_position_first()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(
            new AxisStatus { Name = "X", IsHomed = true },
            new AxisStatus { Name = "Z", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.Steps[0].AddSafeAxis();
        harness.ViewModel.Steps[0].SafeAxes[0].AxisName = "Z";
        harness.ViewModel.Steps[0].SafeAxes[0].SafePos = 6;
        harness.ViewModel.Steps[0].SafeAxes[0].SpeedName = "WorkSpeed";
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.NextFindTravelResult = FindTravelResult.Ok(-1, 8);

        await harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].Axes[0]);

        Assert.Equal(2, harness.Debug.WaitMoves.Count);
        Assert.Equal("Z", harness.Debug.WaitMoves[0].AxisName);
        Assert.Equal(6, harness.Debug.WaitMoves[0].Position);
        Assert.Equal("WorkSpeed", harness.Debug.WaitMoves[0].SpeedName);
        Assert.Equal("X", harness.Debug.WaitMoves[1].AxisName);
        Assert.Equal(-1, harness.Debug.WaitMoves[1].Position);
        Assert.Empty(harness.Motion.MoveAbsoluteCalls);
        Assert.Equal(["X"], harness.Debug.FindTravelCalls.ToArray());
    }

    [Fact]
    public async Task Seek_start_and_end_refresh_in_step_edit_commands_and_lock_load_editors()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var step = harness.ViewModel.Steps[0];
        Assert.True(step.AddAxisCommand.CanExecute());
        Assert.True(step.DeleteAxisCommand.CanExecute(step.Axes[0]));

        var find = harness.ViewModel.FindTravelAsync(step.Axes[0]);
        await WaitUntilAsync(() => harness.ViewModel.IsFindingTravel);
        Assert.False(harness.ViewModel.CanEditControls);
        Assert.True(harness.ViewModel.IsEditingLocked);
        Assert.False(step.AddAxisCommand.CanExecute());
        Assert.False(step.DeleteAxisCommand.CanExecute(step.Axes[0]));
        Assert.False(step.AddSafeAxisCommand.CanExecute());

        harness.Debug.FindTravelGate.TrySetResult();
        await find;
        Assert.True(harness.ViewModel.CanEditControls);
        Assert.True(step.AddAxisCommand.CanExecute());
        Assert.True(step.DeleteAxisCommand.CanExecute(step.Axes[0]));
    }

    [Fact]
    public async Task Seek_limit_locks_editors_until_it_finishes()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Dialogs.NextConfirmResult = true;
        harness.Debug.FindTravelGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var find = harness.ViewModel.FindTravelAsync(harness.ViewModel.Steps[0].Axes[0]);
        await WaitUntilAsync(() => harness.ViewModel.IsFindingTravel);
        Assert.True(harness.ViewModel.IsEditingLocked);
        Assert.False(harness.ViewModel.CanEditControls);

        harness.Debug.FindTravelGate.TrySetResult();
        await find;
        Assert.False(harness.ViewModel.IsEditingLocked);
    }

    [Fact]
    public async Task Dirty_recipe_blocks_run_monitor_start_until_saved_or_confirmed()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.RepeatTimes = 8;
        Assert.True(harness.Dirty.IsDirty);

        harness.Motion.Connect();
        using var monitor = harness.CreateMonitor();
        monitor.OnNavigatedTo(null!);
        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;
        await monitor.StartAsync();
        Assert.Equal(0, harness.Engine.StartCalls);
        Assert.Contains(RunMonitorViewModel.DirtyConfigConfirmMessage, harness.Dialogs.Confirms);

        harness.Dialogs.NextConfirmResult = true;
        await monitor.StartAsync();
        Assert.Equal(1, harness.Engine.StartCalls);
        Assert.Equal(3, harness.Store.Config.RepeatTimes);

        await harness.Engine.StopAsync();
        harness.Dialogs.Confirms.Clear();
        harness.ViewModel.RepeatTimes = 8;
        await harness.ViewModel.SaveAsync();
        Assert.False(harness.Dirty.IsDirty);

        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;
        await monitor.StartAsync();
        Assert.Equal(2, harness.Engine.StartCalls);
        Assert.DoesNotContain(RunMonitorViewModel.DirtyConfigConfirmMessage, harness.Dialogs.Confirms);
    }

    [Fact]
    public void Navigation_subscribes_and_clear_unsubscribes_then_disposes()
    {
        using var harness = Harness.Create();
        Assert.False(harness.ViewModel.IsListening);

        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.ViewModel.IsActive);
        Assert.True(harness.ViewModel.IsListening);

        harness.ViewModel.OnNavigatedFrom(null!);
        Assert.False(harness.ViewModel.IsActive);
        Assert.False(harness.ViewModel.IsListening);

        harness.Engine.SetState(AgingEngineState.Running);
        Assert.False(harness.ViewModel.IsReadOnly);

        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.ViewModel.IsReadOnly);

        var manager = new FakeRegionManager();
        var region = new FakeRegion(RegionNames.ContentRegion);
        manager.Regions.Add(region);
        region.Add(new ViewHost { DataContext = harness.ViewModel });
        new PrismRegionNavigator(manager, harness.Auth).Clear(RegionNames.ContentRegion);

        Assert.False(harness.ViewModel.IsListening);
        harness.Engine.SetState(AgingEngineState.Idle);
        Assert.True(harness.ViewModel.IsReadOnly);
        Assert.Throws<ObjectDisposedException>(() => harness.ViewModel.OnNavigatedTo(null!));
    }

    [Fact]
    public void Load_failure_keeps_previous_page_and_records_audit()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Store.LoadException = new InvalidDataException("BurnIn.json 无法解析。");

        harness.ViewModel.Load();

        Assert.Equal(3, harness.ViewModel.RepeatTimes);
        Assert.Contains("无法解析", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains(harness.Dialogs.Informs, message => message.Contains("无法解析", StringComparison.Ordinal));
        Assert.Contains(harness.Log.Recorded, entry => entry.Action == "加载配置" && !entry.Success);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class ViewHost
    {
        public object? DataContext { get; set; }
    }

    private sealed class Harness : IDisposable
    {
        private Harness(
            RecipeViewModel viewModel,
            FakeBurnInConfigStore store,
            FakeDebugService debug,
            FakeAgingEngine engine,
            FakeMotionAdapter motion,
            FakeAuthService auth,
            BurnInConfigDirtyState dirty,
            RecordingDialogs dialogs,
            FakeToastService toasts,
            FakeOperationLog log)
        {
            ViewModel = viewModel;
            Store = store;
            Debug = debug;
            Engine = engine;
            Motion = motion;
            Auth = auth;
            Dirty = dirty;
            Dialogs = dialogs;
            Toasts = toasts;
            Log = log;
        }

        public RecipeViewModel ViewModel { get; }

        public FakeBurnInConfigStore Store { get; }

        public FakeDebugService Debug { get; }

        public FakeAgingEngine Engine { get; }

        public FakeMotionAdapter Motion { get; }

        public FakeAuthService Auth { get; }

        public BurnInConfigDirtyState Dirty { get; }

        public RecordingDialogs Dialogs { get; }

        public FakeToastService Toasts { get; }

        public FakeOperationLog Log { get; }

        public static Harness Create(UserRole role = UserRole.Engineer)
        {
            var store = new FakeBurnInConfigStore { Config = SampleConfig() };
            var debug = new FakeDebugService();
            var engine = new FakeAgingEngine();
            var motion = new FakeMotionAdapter();
            var auth = new FakeAuthService();
            auth.SignIn(role.ToString().ToLowerInvariant(), role);
            var dirty = new BurnInConfigDirtyState();
            var dialogs = new RecordingDialogs();
            var toasts = new FakeToastService();
            var log = new FakeOperationLog();
            var viewModel = new RecipeViewModel(
                store,
                new BurnInConfigValidator(),
                debug,
                engine,
                auth,
                dirty,
                motion,
                log,
                dialogs,
                toasts,
                action => action());
            return new Harness(viewModel, store, debug, engine, motion, auth, dirty, dialogs, toasts, log);
        }

        public RunMonitorViewModel CreateMonitor()
        {
            SynchronizationContext.SetSynchronizationContext(new ImmediateSynchronizationContext());
            return new RunMonitorViewModel(
                Engine,
                Motion,
                new FakeBurnInReportService(),
                Auth,
                Store,
                Dirty,
                new EventAggregator(),
                Dialogs,
                Toasts,
                new ManualCoordinateRefreshTimer(),
                action => action());
        }

        public void Dispose() => ViewModel.Dispose();

        private static BurnInConfig SampleConfig() =>
            new()
            {
                RepeatTimes = 3,
                RunMode = RunMode.Cycle,
                DryRun = true,
                MaxConsecutiveFailures = 4,
                StopOnDiAssertFail = false,
                StopOnAxisAlarm = false,
                AccuracyTolerance = 0.02,
                AccuracySampleInterval = 5,
                MutexGroups =
                [
                    new BurnInMutexGroup { GroupName = "Keep-Group" },
                ],
                Tasks =
                [
                    new BurnInTask
                    {
                        TaskName = "往复",
                        Enabled = true,
                        Axes =
                        [
                            new BurnInAxis
                            {
                                AxisGroup = "G",
                                AxisIndex = 0,
                                AxisName = "X",
                                StartPos = 0,
                                EndPos = 10,
                                SafePos = 1,
                                SpeedName = "WorkSpeed",
                                MutexGroup = "Mutex-A",
                                Enabled = true,
                            },
                        ],
                    },
                ],
            };
    }
}

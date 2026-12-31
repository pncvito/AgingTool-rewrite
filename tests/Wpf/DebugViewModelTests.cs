using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class DebugViewModelTests
{
    [Fact]
    public async Task Navigation_starts_and_stops_200ms_polling()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();

        Assert.False(harness.ViewModel.IsPolling);
        Assert.False(harness.Timer.IsRunning);

        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.LiveRefresh;
        Assert.True(harness.ViewModel.IsActive);
        Assert.True(harness.ViewModel.IsPolling);
        Assert.True(harness.Timer.IsRunning);
        Assert.Equal(1, harness.Motion.ReadAxisStatusCalls);
        Assert.Equal("AbsAxis", Assert.Single(harness.ViewModel.Axes).Name);

        var readsAfterEnter = harness.Motion.ReadAxisStatusCalls;
        harness.ViewModel.OnNavigatedFrom(null!);
        Assert.False(harness.ViewModel.IsPolling);
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsActive);

        harness.Timer.Pulse();
        Assert.Equal(readsAfterEnter, harness.Motion.ReadAxisStatusCalls);

        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.LiveRefresh;
        Assert.True(harness.Timer.IsRunning);
        harness.Motion.SetAxes(new AxisStatus { Name = "AbsAxis", CommandPosition = 12.5, IsHomed = true });
        harness.Timer.Pulse();
        await harness.ViewModel.LiveRefresh;
        Assert.Equal(12.5, Assert.Single(harness.ViewModel.Axes).CommandPosition);

        harness.ViewModel.Dispose();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsPolling);
    }

    [Fact]
    public void View_unload_pauses_polling_and_load_resumes_only_while_active()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.Timer.IsRunning);

        harness.ViewModel.OnViewUnloaded();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsPolling);
        Assert.True(harness.ViewModel.IsActive);

        harness.ViewModel.OnViewLoaded();
        Assert.True(harness.Timer.IsRunning);
        Assert.True(harness.ViewModel.IsPolling);

        harness.ViewModel.OnNavigatedFrom(null!);
        harness.ViewModel.OnViewLoaded();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsActive);
    }

    [Fact]
    public async Task Dispose_stops_polling_and_unsubscribes_connection_events()
    {
        using var harness = Harness.Create(UserRole.Admin);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.LiveRefresh;
        Assert.True(harness.Timer.IsRunning);

        harness.ViewModel.Dispose();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsPolling);

        var reads = harness.Motion.ReadAxisStatusCalls;
        harness.Motion.Connect();
        harness.Timer.Pulse();
        Assert.Equal(reads, harness.Motion.ReadAxisStatusCalls);
        Assert.Throws<ObjectDisposedException>(() => harness.ViewModel.OnNavigatedTo(null!));
    }

    [Fact]
    public void Clear_content_region_stops_debug_polling_and_disposes_the_view_model()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.Timer.IsRunning);

        var manager = new FakeRegionManager();
        var region = new FakeRegion(RegionNames.ContentRegion);
        manager.Regions.Add(region);
        region.Add(new ViewHost { DataContext = harness.ViewModel });

        var auth = new FakeAuthService();
        auth.SignIn("engineer", UserRole.Engineer);
        new PrismRegionNavigator(manager, auth).Clear(RegionNames.ContentRegion);

        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsPolling);
        Assert.False(harness.ViewModel.IsActive);
        Assert.Throws<ObjectDisposedException>(() => harness.ViewModel.OnNavigatedTo(null!));
    }

    [Theory]
    [InlineData("老化进行中，禁止手动运动与输出。")]
    [InlineData("急停已按下，禁止手动运动与输出。")]
    [InlineData("安全门打开或光栅遮挡，手动速度已限制。")]
    [InlineData("安全输入缺失，禁止手动运动与输出。")]
    [InlineData("安全回路断开，禁止手动运动与输出。")]
    public void Interlock_hints_come_from_debug_gate(string message)
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        var limited = message.Contains("速度已限制", StringComparison.Ordinal);
        harness.Debug.Gate = new DebugGate
        {
            MotionAllowed = limited,
            OutputAllowed = limited,
            SpeedLimited = limited,
            Message = message,
        };

        harness.ViewModel.OnNavigatedTo(null!);

        Assert.Equal(message, harness.ViewModel.GateMessage);
        Assert.True(harness.ViewModel.HasGateHint);
        Assert.Equal(limited, harness.ViewModel.SpeedLimited);
        Assert.Equal(limited, harness.ViewModel.MotionAllowed);
        Assert.True(harness.ViewModel.StopAllCommand.CanExecute());
        Assert.Equal(limited, harness.ViewModel.HomeCommand.CanExecute(harness.ViewModel.SelectedAxis!));
    }

    [Fact]
    public async Task Jog_is_rejected_when_aging_is_running_and_stop_still_works()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.Debug.Gate = new DebugGate
        {
            MotionAllowed = false,
            OutputAllowed = false,
            Message = "老化进行中，禁止手动运动与输出。",
        };
        harness.Debug.NextResult = OperationResult.Fail("老化进行中，禁止手动运动与输出。");
        harness.ViewModel.OnNavigatedTo(null!);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        await harness.ViewModel.JogPressAsync(handle);

        Assert.Empty(harness.Debug.JogStartCalls);
        Assert.Contains("老化进行中，禁止手动运动与输出。", harness.Dialogs.Informs);

        await harness.ViewModel.StopAllAsync();
        Assert.Equal(1, harness.Debug.StopAllCalls);
    }

    [Fact]
    public async Task Soft_travel_outside_defaults_to_no_and_does_not_move()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.Debug.SoftTravel = SoftTravelCheck.Outside;
        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.IsAbsoluteMode = true;
        harness.ViewModel.AbsolutePositionText = "80";

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        await harness.ViewModel.HandleMoveAsync(handle);

        Assert.Empty(harness.Debug.AbsoluteCalls);
        Assert.Contains(harness.Dialogs.Confirms, message => message.Contains("超出软行程", StringComparison.Ordinal));
        Assert.False(ConfirmDialogPolicy.DefaultResult);
        Assert.Equal("AbsAxis", harness.Debug.LastSoftTravelAxis);
        Assert.Equal(80, harness.Debug.LastSoftTravelTarget);
    }

    [Fact]
    public async Task Soft_travel_outside_moves_only_after_explicit_yes()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.Debug.SoftTravel = SoftTravelCheck.Outside;
        harness.Dialogs.NextConfirmResult = true;
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.IsRelativeMode = true;
        harness.ViewModel.RelativeDistanceText = "5";
        harness.ViewModel.SpeedValueText = "12";

        var handle = harness.ViewModel.HandleButtons.First(button => button.Direction == JogDirection.Negative);
        await harness.ViewModel.HandleMoveAsync(handle);

        var call = Assert.Single(harness.Debug.RelativeCalls);
        Assert.Equal("AbsAxis", call.Axis);
        Assert.Equal(-5, call.Distance);
        Assert.Equal(12, call.Velocity);
        Assert.Contains(harness.Dialogs.Confirms, message => message.Contains("超出软行程", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Soft_travel_unreadable_is_refused_without_moving()
    {
        using var harness = Harness.Create(UserRole.Admin);
        harness.ConnectBoard();
        harness.Debug.SoftTravel = SoftTravelCheck.Unreadable;
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.IsAbsoluteMode = true;
        harness.ViewModel.AbsolutePositionText = "1";

        await harness.ViewModel.HandleMoveAsync(harness.ViewModel.HandleButtons[0]);

        Assert.Empty(harness.Debug.AbsoluteCalls);
        Assert.Contains(DebugViewModel.SoftTravelUnreadableMessage, harness.Dialogs.Informs);
        Assert.Empty(harness.Dialogs.Confirms);
    }

    [Fact]
    public async Task Jog_does_not_check_soft_travel()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.Debug.SoftTravel = SoftTravelCheck.Outside;
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.SpeedValueText = "8";

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        await harness.ViewModel.JogPressAsync(handle);
        await harness.ViewModel.JogReleaseAsync(handle);

        Assert.Equal(0, harness.Debug.CheckSoftTravelCalls);
        Assert.Single(harness.Debug.JogStartCalls);
        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Empty(harness.Dialogs.Confirms);
    }

    [Theory]
    [InlineData(UserRole.Operator, false)]
    [InlineData(UserRole.Engineer, true)]
    [InlineData(UserRole.Admin, true)]
    public void Manual_debug_permission_gates_operator_engineer_and_admin(UserRole role, bool allowed)
    {
        using var harness = Harness.Create(role);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);

        Assert.Equal(allowed, harness.ViewModel.HasManualDebugPermission);
        Assert.Equal(allowed, harness.ViewModel.CanOperate);
        Assert.Equal(allowed, harness.ViewModel.StopAllCommand.CanExecute());
        Assert.Equal(allowed, harness.ViewModel.HomeCommand.CanExecute(harness.ViewModel.SelectedAxis!));
        Assert.Equal(allowed, harness.ViewModel.CylinderExtendCommand.CanExecute(harness.ViewModel.Cylinders[0]));
        if (!allowed)
        {
            Assert.Equal(DebugViewModel.OperatorDeniedMessage, harness.ViewModel.GateMessage);
        }
    }

    [Fact]
    public async Task Operator_cannot_execute_debug_actions()
    {
        using var harness = Harness.Create(UserRole.Operator);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.HomeAsync(harness.ViewModel.SelectedAxis);
        await harness.ViewModel.StopAllAsync();
        await harness.ViewModel.JogPressAsync(harness.ViewModel.HandleButtons[0]);
        await harness.ViewModel.CylinderExtendAsync(harness.ViewModel.Cylinders[0]);
        await harness.ViewModel.ToggleOutputAsync(harness.ViewModel.Outputs[0]);

        Assert.Empty(harness.Debug.HomeCalls);
        Assert.Equal(0, harness.Debug.StopAllCalls);
        Assert.Empty(harness.Debug.JogStartCalls);
        Assert.Empty(harness.Debug.CylinderExtendCalls);
        Assert.Empty(harness.Debug.WriteOutputCalls);
        Assert.Contains(DebugViewModel.OperatorDeniedMessage, harness.Dialogs.Informs);
    }

    [Fact]
    public async Task Engineer_can_home_enable_clear_find_and_stop()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        var axis = harness.ViewModel.SelectedAxis!;

        await harness.ViewModel.HomeAsync(axis);
        await harness.ViewModel.EnableAsync(axis);
        await harness.ViewModel.ClearFaultAsync(axis);
        await harness.ViewModel.ClearAllFaultsAsync();
        await harness.ViewModel.FindTravelAsync(axis);
        await harness.ViewModel.StopAllAsync();

        Assert.Equal(["AbsAxis"], harness.Debug.HomeCalls);
        Assert.Equal(["AbsAxis"], harness.Debug.EnableCalls);
        Assert.Equal(["AbsAxis"], harness.Debug.ClearFaultCalls);
        Assert.Equal(1, harness.Debug.ClearAllFaultsCalls);
        Assert.Equal(["AbsAxis"], harness.Debug.FindTravelCalls);
        Assert.Equal(1, harness.Debug.StopAllCalls);
    }

    [Fact]
    public async Task Set_zero_is_rejected_for_non_absolute_axis()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard(homeKind: AxisHomeKind.Pulse);
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.SetZeroAsync(harness.ViewModel.SelectedAxis);

        Assert.Empty(harness.Debug.SetZeroCalls);
        Assert.Contains(DebugViewModel.SetZeroNotAbsoluteMessage, harness.Dialogs.Informs);
        Assert.False(harness.ViewModel.SetZeroCommand.CanExecute(harness.ViewModel.SelectedAxis!));
    }

    [Fact]
    public async Task Set_zero_confirm_defaults_to_no_and_persist_is_optional()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);

        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;
        await harness.ViewModel.SetZeroAsync(harness.ViewModel.SelectedAxis);
        Assert.Empty(harness.Debug.SetZeroCalls);
        Assert.Contains(DebugViewModel.SetZeroConfirmMessage("AbsAxis"), harness.Dialogs.Confirms);

        harness.Dialogs.Confirms.Clear();
        harness.Dialogs.ConfirmResults.Enqueue(true);
        harness.Dialogs.ConfirmResults.Enqueue(false);
        await harness.ViewModel.SetZeroAsync(harness.ViewModel.SelectedAxis);
        Assert.Equal(("AbsAxis", false), Assert.Single(harness.Debug.SetZeroCalls));

        harness.Debug.SetZeroCalls.Clear();
        harness.Dialogs.ConfirmResults.Enqueue(true);
        harness.Dialogs.ConfirmResults.Enqueue(true);
        await harness.ViewModel.SetZeroAsync(harness.ViewModel.SelectedAxis);
        Assert.Equal(("AbsAxis", true), Assert.Single(harness.Debug.SetZeroCalls));
    }

    [Fact]
    public async Task Cylinder_and_output_actions_call_debug_service()
    {
        using var harness = Harness.Create(UserRole.Admin);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.CylinderExtendAsync(harness.ViewModel.Cylinders[0]);
        await harness.ViewModel.CylinderRetractAsync(harness.ViewModel.Cylinders[0]);
        await harness.ViewModel.CylinderActAsync(harness.ViewModel.Cylinders[0]);
        await harness.ViewModel.ToggleOutputAsync(harness.ViewModel.Outputs[0]);

        Assert.Equal(["Clamp"], harness.Debug.CylinderExtendCalls);
        Assert.Equal(["Clamp"], harness.Debug.CylinderRetractCalls);
        Assert.Equal(["Clamp"], harness.Debug.CylinderActCalls);
        Assert.Equal(("Lamp", true), Assert.Single(harness.Debug.WriteOutputCalls));
        Assert.True(harness.ViewModel.Cylinders[0].SensorAlarm);
    }

    [Fact]
    public async Task Leaving_the_page_stops_an_active_jog()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        await harness.ViewModel.JogPressAsync(handle);
        Assert.Equal("AbsAxis", harness.ViewModel.JoggingAxis);

        harness.ViewModel.OnNavigatedFrom(null!);
        await harness.ViewModel.StopActiveJogAsync();

        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Null(harness.ViewModel.JoggingAxis);
        Assert.False(harness.Timer.IsRunning);
    }






    [Fact]
    public async Task Repress_while_previous_start_is_in_flight_does_not_stop_the_held_jog()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        var firstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Debug.JogStartGates.Enqueue(firstGate);
        harness.Debug.JogStartGates.Enqueue(secondGate);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        var firstPress = harness.ViewModel.JogPressAsync(handle);
        await WaitUntilAsync(() => harness.Debug.JogStartCalls.Count == 1);
        await harness.ViewModel.JogReleaseAsync(handle);

        var secondPress = harness.ViewModel.JogPressAsync(handle);
        Assert.Single(harness.Debug.JogStartCalls);

        firstGate.SetResult();
        await firstPress;
        await WaitUntilAsync(() => harness.Debug.JogStartCalls.Count == 2);
        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);

        secondGate.SetResult();
        await secondPress;
        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Equal("AbsAxis", harness.ViewModel.JoggingAxis);

        await harness.ViewModel.JogReleaseAsync(handle);
        Assert.Equal(["AbsAxis", "AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Null(harness.ViewModel.JoggingAxis);
    }

    [Fact]
    public async Task Repress_released_before_previous_start_returns_does_not_start_again()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        var firstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Debug.JogStartGates.Enqueue(firstGate);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        var firstPress = harness.ViewModel.JogPressAsync(handle);
        await WaitUntilAsync(() => harness.Debug.JogStartCalls.Count == 1);
        await harness.ViewModel.JogReleaseAsync(handle);

        var secondPress = harness.ViewModel.JogPressAsync(handle);
        await harness.ViewModel.JogReleaseAsync(handle);

        firstGate.SetResult();
        await firstPress;
        await secondPress;

        Assert.Single(harness.Debug.JogStartCalls);
        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Null(harness.ViewModel.JoggingAxis);
    }

    [Fact]
    public async Task Release_while_jog_start_is_in_flight_stops_after_start_returns()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Debug.JogStartGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        var press = harness.ViewModel.JogPressAsync(handle);
        await WaitUntilAsync(() => harness.Debug.JogStartCalls.Count == 1);

        await harness.ViewModel.JogReleaseAsync(handle);
        Assert.Empty(harness.Debug.JogStopCalls);

        harness.Debug.JogStartGate.SetResult();
        await press;

        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Null(harness.ViewModel.JoggingAxis);
    }

    [Fact]
    public async Task Leaving_the_page_while_jog_start_is_in_flight_stops_after_start_returns()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.Debug.JogStartGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        var press = harness.ViewModel.JogPressAsync(handle);
        await WaitUntilAsync(() => harness.Debug.JogStartCalls.Count == 1);

        harness.ViewModel.OnNavigatedFrom(null!);
        Assert.Empty(harness.Debug.JogStopCalls);

        harness.Debug.JogStartGate.SetResult();
        await press;
        await harness.ViewModel.StopActiveJogAsync();

        Assert.Equal(["AbsAxis"], harness.Debug.JogStopCalls);
        Assert.Null(harness.ViewModel.JoggingAxis);
    }

    [Fact]
    public async Task Repeated_direction_press_is_ignored_while_a_move_is_issued()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        harness.ViewModel.IsAbsoluteMode = true;
        harness.ViewModel.AbsolutePositionText = "3";
        harness.Debug.MoveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = harness.ViewModel.HandleMoveAsync(harness.ViewModel.HandleButtons[1]);
        await WaitUntilAsync(() => harness.Debug.AbsoluteCalls.Count == 1);
        var second = harness.ViewModel.HandleMoveAsync(harness.ViewModel.HandleButtons[1]);
        harness.Debug.MoveGate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Single(harness.Debug.AbsoluteCalls);
    }

    [Fact]
    public void Handle_shows_only_axes_configured_on_the_selected_group()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);

        Assert.Equal(["Carrier"], harness.ViewModel.AxisGroups);
        Assert.Equal(2, harness.ViewModel.HandleButtons.Count);
        Assert.All(harness.ViewModel.HandleButtons, button => Assert.Equal("AbsAxis", button.AxisName));
        Assert.Contains(harness.ViewModel.HandleButtons, button => button.Label == "AbsAxis−");
        Assert.Contains(harness.ViewModel.HandleButtons, button => button.Label == "AbsAxis+");
    }

    [Fact]
    public async Task Refresh_updates_axis_cylinder_and_io_status()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.LiveRefresh;

        harness.Motion.SetAxes(new AxisStatus
        {
            Name = "AbsAxis",
            CommandPosition = 4.2,
            EncoderPosition = 4.1,
            PositiveLimit = true,
            Alarm = true,
            Moving = true,
            IsHomed = true,
        });
        harness.Motion.SetCylinders(new CylinderStatus { Name = "Clamp", Retracted = true, Extended = false });
        harness.Motion.SetInputs(new IoSample { Name = "Door", Channel = 1, Value = true });
        harness.Motion.SetOutputs(new IoSample { Name = "Lamp", Channel = 2, Value = true });
        harness.Timer.Pulse();
        await harness.ViewModel.LiveRefresh;

        var axis = Assert.Single(harness.ViewModel.Axes);
        Assert.Equal(4.2, axis.CommandPosition);
        Assert.Equal("触发", axis.PositiveLimitText);
        Assert.Equal("报警", axis.AlarmText);
        Assert.Equal("运行", axis.MovingText);
        Assert.False(harness.ViewModel.Cylinders[0].SensorAlarm);
        Assert.Equal("开", harness.ViewModel.Inputs[0].ValueText);
        Assert.True(harness.ViewModel.Outputs[0].IsOn);
    }

    [Fact]
    public async Task Live_refresh_does_not_delay_jog_press_or_release()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.LiveRefresh;

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Motion.ReadHold = hold;
        harness.Timer.Pulse();
        await WaitUntilAsync(() => harness.Motion.ConcurrentReads == 1);

        var handle = harness.ViewModel.HandleButtons.First(button => button.IsPositive);
        var press = harness.ViewModel.JogPressAsync(handle);
        await press.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(harness.Debug.JogStartCalls);

        var release = harness.ViewModel.JogReleaseAsync(handle);
        await release.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(harness.Debug.JogStopCalls);

        hold.TrySetResult();
        await harness.ViewModel.LiveRefresh;
        Assert.Equal(1, harness.Motion.MaxConcurrentReads);
    }

    [Fact]
    public async Task Live_refresh_skips_a_tick_while_the_previous_read_is_running()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.ConnectBoard();
        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.LiveRefresh;

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Motion.ReadHold = hold;
        harness.Timer.Pulse();
        await WaitUntilAsync(() => harness.Motion.ConcurrentReads == 1);
        var reads = harness.Motion.ReadAxisStatusCalls;
        harness.Timer.Pulse();
        Assert.Equal(reads, harness.Motion.ReadAxisStatusCalls);
        hold.TrySetResult();
        await harness.ViewModel.LiveRefresh;
        Assert.Equal(1, harness.Motion.MaxConcurrentReads);
    }

    private sealed class ViewHost
    {
        public object? DataContext { get; set; }
    }

    private sealed class Harness : IDisposable
    {
        private Harness(
            DebugViewModel viewModel,
            FakeDebugService debug,
            FakeMotionAdapter motion,
            RecordingDialogs dialogs,
            ManualCoordinateRefreshTimer timer)
        {
            ViewModel = viewModel;
            Debug = debug;
            Motion = motion;
            Dialogs = dialogs;
            Timer = timer;
        }

        public DebugViewModel ViewModel { get; }

        public FakeDebugService Debug { get; }

        public FakeMotionAdapter Motion { get; }

        public RecordingDialogs Dialogs { get; }

        public ManualCoordinateRefreshTimer Timer { get; }

        public static Harness Create(UserRole role)
        {
            var debug = new FakeDebugService();
            var motion = new FakeMotionAdapter();
            var auth = new FakeAuthService();
            auth.SignIn(role.ToString().ToLowerInvariant(), role);
            var dialogs = new RecordingDialogs();
            var timer = new ManualCoordinateRefreshTimer();
            var viewModel = new DebugViewModel(
                debug,
                motion,
                auth,
                dialogs,
                new FakeToastService(),
                timer,
                action => action());
            return new Harness(viewModel, debug, motion, dialogs, timer);
        }

        public void ConnectBoard(AxisHomeKind homeKind = AxisHomeKind.AbsoluteEncoder)
        {
            Motion.Config = new MotionConfigProjection
            {
                Axes =
                [
                    new AxisInfo { Name = "AbsAxis", HomeKind = homeKind, HomeOrder = 1 },
                    new AxisInfo { Name = "SpareAxis", HomeKind = AxisHomeKind.Pulse, HomeOrder = 0 },
                ],
                AxisGroups = [new AxisGroupInfo { Name = "Carrier", Axes = ["AbsAxis"] }],
                Speeds = [new SpeedProfile { Name = "低速", MoveVel = 10, MaxVel = 50 }],
                Cylinders = [new CylinderInfo { Name = "Clamp" }],
                DigitalInputs = [new DiInfo { Name = "Door", Channel = 1 }],
                DigitalOutputs = [new DoInfo { Name = "Lamp", Channel = 2 }],
            };
            Motion.SetAxes(new AxisStatus { Name = "AbsAxis", CommandPosition = 1.5, IsHomed = true, Enabled = true });
            Motion.SetCylinders(new CylinderStatus { Name = "Clamp", Retracted = true, Extended = true });
            Motion.SetInputs(new IoSample { Name = "Door", Channel = 1, Value = false });
            Motion.SetOutputs(new IoSample { Name = "Lamp", Channel = 2, Value = false });
            Motion.Connect();
        }

        public void Dispose() => ViewModel.Dispose();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}

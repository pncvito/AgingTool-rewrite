using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;
using ClosedXML.Excel;

namespace AgingTool.Modules.Report;

/// <summary>按模板填写报表信息、运行记录，并建立精度页表头与首行。</summary>
internal static class ReportWorkbook
{
    public const string InfoSheet = "报表信息";
    public const string RunSheet = "联动老化运行记录";
    public const string NoteSheet = "填写说明";
    public const int TemplateLastRow = 61;

    public static readonly string[] AccuracyHeaders =
    [
        "序号", "时间", "班次", "总轮次", "采样轮次", "轴组", "轴名称", "速度名称", "速度mm/s|°/s",
        "加速度时间", "减速度时间", "负载状态", "端点", "目标位置", "实际位置", "偏差mm", "定位误差mm|°", "结果",
    ];

    public static readonly double[] AccuracyColumnWidths =
        [8, 20, 8, 10, 10, 12, 10, 14, 14, 12, 12, 10, 8, 14, 14, 12, 14, 10];

    public static void Write(
        string templatePath,
        string destinationPath,
        string lineStation,
        IReadOnlyList<AgingSessionRecord> sessions,
        IReadOnlyList<AccuracySheetRow> accuracyRows,
        TimeZoneInfo timeZone)
    {
        using var workbook = new XLWorkbook(templatePath);
        var info = workbook.Worksheet(InfoSheet);
        var runs = workbook.Worksheet(RunSheet);

        FillInfo(info, lineStation, sessions, timeZone);
        FillRuns(runs, sessions, timeZone);
        WriteAccuracyHead(workbook, accuracyRows);

        workbook.SaveAs(destinationPath);
        AccuracySheetStreamer.UpdateDimension(destinationPath, Math.Max(1, accuracyRows.Count + 1));
    }

    private static void FillInfo(
        IXLWorksheet sheet,
        string lineStation,
        IReadOnlyList<AgingSessionRecord> sessions,
        TimeZoneInfo timeZone)
    {
        var first = sessions[0];
        var last = sessions[^1];
        sheet.Cell("B4").Value = first.MachineId;
        sheet.Cell("B5").Value = FirstNonEmpty(first.MachineName, first.MachineType);
        sheet.Cell("B6").Value = lineStation;
        sheet.Cell("B7").Value = first.MachineType;
        sheet.Cell("B8").Value = TimeZoneInfo.ConvertTime(first.StartTime, timeZone).DateTime.Date;
        sheet.Cell("B8").Style.DateFormat.Format = "yyyy-mm-dd";
        sheet.Cell("B9").Value = TimeZoneInfo.ConvertTime(last.EndTime!.Value, timeZone).DateTime.Date;
        sheet.Cell("B9").Style.DateFormat.Format = "yyyy-mm-dd";

        var lastRow = Math.Max(TemplateLastRow, sessions.Count + 1);
        if (sessions.Count + 1 > TemplateLastRow)
        {
            sheet.Cell("B17").FormulaA1 = $"SUM({RunSheet}!F2:F{lastRow})";
            sheet.Cell("B18").FormulaA1 = $"SUM({RunSheet}!G2:G{lastRow})";
            sheet.Cell("B20").FormulaA1 = $"COUNTA({RunSheet}!J2:J{lastRow})";
            sheet.Cell("B21").FormulaA1 = $"COUNTIF({RunSheet}!L2:L{lastRow},\"待确认\")";
        }
    }

    private static void FillRuns(IXLWorksheet sheet, IReadOnlyList<AgingSessionRecord> sessions, TimeZoneInfo timeZone)
    {
        var lastRow = Math.Max(TemplateLastRow, sessions.Count + 1);
        for (var row = 2; row <= lastRow; row++)
        {
            if (row > TemplateLastRow)
            {
                sheet.Row(TemplateLastRow).CopyTo(sheet.Row(row));
            }

            sheet.Cell(row, 1).Value = row - 1;
            for (var column = 2; column <= 7; column++)
            {
                sheet.Cell(row, column).Clear(XLClearOptions.Contents);
            }

            for (var column = 10; column <= 14; column++)
            {
                sheet.Cell(row, column).Clear(XLClearOptions.Contents);
            }
        }

        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            var row = index + 2;
            var start = TimeZoneInfo.ConvertTime(session.StartTime, timeZone).DateTime;
            var end = TimeZoneInfo.ConvertTime(session.EndTime!.Value, timeZone).DateTime;
            var hours = Math.Round(Math.Max(0, (end - start).TotalHours), 1);
            var anomalies = AnomalyText(session);

            sheet.Cell(row, 1).Value = index + 1;
            sheet.Cell(row, 2).Value = start.Date;
            sheet.Cell(row, 2).Style.DateFormat.Format = "yyyy-mm-dd";
            sheet.Cell(row, 3).Value = ShiftName(start);
            sheet.Cell(row, 4).Value = start.TimeOfDay.TotalDays;
            sheet.Cell(row, 4).Style.DateFormat.Format = "hh:mm:ss";
            sheet.Cell(row, 5).Value = end.TimeOfDay.TotalDays;
            sheet.Cell(row, 5).Style.DateFormat.Format = "hh:mm:ss";
            sheet.Cell(row, 6).Value = hours;
            sheet.Cell(row, 6).Style.NumberFormat.Format = "0.0";
            sheet.Cell(row, 7).Value = session.CompletedCycles;
            sheet.Cell(row, 8).Style.NumberFormat.Format = "0.0";
            if (anomalies.Length > 0)
            {
                sheet.Cell(row, 10).Value = anomalies;
            }

            sheet.Cell(row, 11).Value = "";
            sheet.Cell(row, 12).Value = anomalies.Length == 0 ? "正常" : "异常";
            sheet.Cell(row, 13).Value = session.Operator;
            sheet.Cell(row, 14).Value = $"{session.RecipeName}；{ModeText(session)}；{ResultText(session)}";
        }

        WriteCumulativeFormulas(sheet, lastRow);
    }

    private static void WriteCumulativeFormulas(IXLWorksheet sheet, int lastRow)
    {
        sheet.Cell(2, 8).FormulaA1 = "F2";
        sheet.Cell(2, 8).Style.NumberFormat.Format = "0.0";
        sheet.Cell(2, 9).FormulaA1 = "G2";
        for (var row = 3; row <= lastRow; row++)
        {
            sheet.Cell(row, 8).FormulaA1 = $"H{row - 1}+F{row}";
            sheet.Cell(row, 8).Style.NumberFormat.Format = "0.0";
            sheet.Cell(row, 9).FormulaA1 = $"I{row - 1}+G{row}";
        }
    }

    private static void WriteAccuracyHead(XLWorkbook workbook, IReadOnlyList<AccuracySheetRow> accuracyRows)
    {
        var sheet = workbook.Worksheets.Contains(AccuracySheetStreamer.SheetName)
            ? workbook.Worksheet(AccuracySheetStreamer.SheetName)
            : workbook.Worksheets.Add(AccuracySheetStreamer.SheetName);

        sheet.Clear();
        for (var column = 0; column < AccuracyHeaders.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = AccuracyHeaders[column];
            sheet.Cell(1, column + 1).Style.Font.Bold = true;
            sheet.Column(column + 1).Width = AccuracyColumnWidths[column];
        }

        if (accuracyRows.Count == 0)
        {
            return;
        }

        WriteAccuracyRow(sheet, 2, accuracyRows[0]);
    }

    private static void WriteAccuracyRow(IXLWorksheet sheet, int row, AccuracySheetRow item)
    {
        sheet.Cell(row, 1).Value = item.Index;
        sheet.Cell(row, 2).Value = item.Time;
        sheet.Cell(row, 2).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
        sheet.Cell(row, 3).Value = item.Shift;
        sheet.Cell(row, 4).Value = item.CompletedCycles;
        sheet.Cell(row, 5).Value = item.Cycle;
        sheet.Cell(row, 6).Value = item.AxisGroup;
        sheet.Cell(row, 7).Value = item.AxisName;
        sheet.Cell(row, 8).Value = item.SpeedName;
        sheet.Cell(row, 9).Value = item.SpeedValue;
        sheet.Cell(row, 9).Style.NumberFormat.Format = "0.000";
        sheet.Cell(row, 10).Value = item.AccTime;
        sheet.Cell(row, 10).Style.NumberFormat.Format = "0.000";
        sheet.Cell(row, 11).Value = item.DecTime;
        sheet.Cell(row, 11).Style.NumberFormat.Format = "0.000";
        sheet.Cell(row, 12).Value = item.LoadStatus;
        sheet.Cell(row, 13).Value = item.Target;
        sheet.Cell(row, 14).Value = item.TargetPos;
        sheet.Cell(row, 15).Value = item.ActualPos;
        sheet.Cell(row, 16).Value = item.Deviation;
        sheet.Cell(row, 16).Style.NumberFormat.Format = "0.0000";
        sheet.Cell(row, 17).Value = item.AccuracyTolerance;
        sheet.Cell(row, 17).Style.NumberFormat.Format = "0.0000";
        sheet.Cell(row, 18).Value = item.Result;
    }

    internal static AccuracySheetRow ToRow(int index, AgingSessionRecord run, AccuracyRecord record) => new(
        index,
        record.Time,
        ShiftName(record.Time),
        run.CompletedCycles,
        record.Cycle,
        record.AxisGroup,
        record.AxisName,
        record.SpeedName,
        record.SpeedValue,
        record.AccTime,
        record.DecTime,
        record.LoadStatus == AxisLoadStatus.Load ? "负载" : "空载",
        record.Target,
        record.TargetPos,
        record.ActualPos,
        record.Deviation,
        run.AccuracyTolerance,
        record.Pass ? "Pass" : "Fail");

    internal static string AnomalyText(AgingSessionRecord run)
    {
        var parts = new List<string>();
        if (run.Stats.AlarmCount > 0)
        {
            parts.Add($"报警{run.Stats.AlarmCount}次");
        }

        if (run.Stats.DiAssertFails > 0)
        {
            parts.Add($"DI断言失败{run.Stats.DiAssertFails}次");
        }

        if (run.Stats.AccuracyFails > 0)
        {
            parts.Add($"定位超差{run.Stats.AccuracyFails}次");
        }

        if (!run.IsSuccess
            && run.FinalState != StoredFinalState.Stopped
            && !string.IsNullOrEmpty(run.FailureReason))
        {
            parts.Add(run.FailureReason);
        }

        return string.Join("；", parts);
    }

    internal static string ModeText(AgingSessionRecord run)
    {
        var mode = run.RunMode == RunMode.Duration
            ? $"时长模式，计划{run.DurationHours:0.##}h"
            : $"循环模式，目标{run.TotalCycles}轮";
        return run.DryRun ? mode + "；试运行" : mode;
    }

    internal static string ResultText(AgingSessionRecord run) => run.FinalState switch
    {
        StoredFinalState.Completed => "完成",
        StoredFinalState.Stopped => "停止",
        StoredFinalState.Failed => "故障",
        StoredFinalState.Interrupted => "中断",
        _ => run.IsSuccess ? "完成" : "故障",
    };

    internal static string ShiftName(DateTime time) =>
        time.TimeOfDay >= TimeSpan.FromHours(8) && time.TimeOfDay < TimeSpan.FromHours(20) ? "白班" : "夜班";

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return "";
    }
}

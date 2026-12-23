using System.Globalization;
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
    public const int TemplateRunRows = 60;

    public static readonly string[] AccuracyHeaders =
    [
        "时间", "循环", "轴号", "轴名", "轴组", "目标", "目标位置", "实际位置", "偏差", "合格",
        "速度档", "速度", "加速时间", "减速时间", "负载",
    ];

    public static void Write(
        string templatePath,
        string destinationPath,
        DateOnly day,
        string lineStation,
        IReadOnlyList<AgingSessionRecord> sessions,
        IReadOnlyList<AccuracySheetRow> accuracyRows,
        TimeZoneInfo timeZone)
    {
        using var workbook = new XLWorkbook(templatePath);
        var info = workbook.Worksheet(InfoSheet);
        var runs = workbook.Worksheet(RunSheet);

        FillInfo(info, day, lineStation, sessions, timeZone);
        FillRuns(runs, sessions, timeZone);
        WriteAccuracyHead(workbook, accuracyRows);

        workbook.SaveAs(destinationPath);
    }

    private static void FillInfo(
        IXLWorksheet sheet,
        DateOnly day,
        string lineStation,
        IReadOnlyList<AgingSessionRecord> sessions,
        TimeZoneInfo timeZone)
    {
        var latest = sessions.Count == 0 ? null : sessions[^1];
        sheet.Cell("B4").Value = latest?.MachineId ?? "";
        sheet.Cell("B5").Value = FirstNonEmpty(latest?.MachineName, latest?.MachineType);
        sheet.Cell("B6").Value = lineStation;
        sheet.Cell("B7").Value = latest?.MachineType ?? "";
        sheet.Cell("B8").Value = sessions.Count == 0
            ? day.ToDateTime(TimeOnly.MinValue)
            : sessions.Min(session => TimeZoneInfo.ConvertTime(session.StartTime, timeZone).DateTime).Date;
        sheet.Cell("B8").Style.DateFormat.Format = "yyyy-mm-dd";
        sheet.Cell("B9").Value = day.ToDateTime(TimeOnly.MinValue);
        sheet.Cell("B9").Style.DateFormat.Format = "yyyy-mm-dd";

        var cycleTarget = sessions.Where(session => session.RunMode == RunMode.Cycle).Sum(session => session.TotalCycles);
        var durationTarget = sessions.Where(session => session.RunMode == RunMode.Duration).Sum(session => session.DurationHours);
        sheet.Cell("B12").Value = cycleTarget;
        sheet.Cell("B13").Value = durationTarget;
    }

    private static void FillRuns(IXLWorksheet sheet, IReadOnlyList<AgingSessionRecord> sessions, TimeZoneInfo timeZone)
    {
        var lastRow = Math.Max(TemplateRunRows + 1, sessions.Count + 1);
        for (var row = 2; row <= lastRow; row++)
        {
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
            sheet.Cell(row, 1).Value = index + 1;
            sheet.Cell(row, 2).Value = end.Date;
            sheet.Cell(row, 2).Style.DateFormat.Format = "yyyy-mm-dd";
            sheet.Cell(row, 3).Value = ShiftName(start);
            sheet.Cell(row, 4).Value = start.TimeOfDay.TotalDays;
            sheet.Cell(row, 4).Style.DateFormat.Format = "hh:mm:ss";
            sheet.Cell(row, 5).Value = end.TimeOfDay.TotalDays;
            sheet.Cell(row, 5).Style.DateFormat.Format = "hh:mm:ss";
            sheet.Cell(row, 6).Value = Math.Max(0, (end - start).TotalHours);
            sheet.Cell(row, 6).Style.NumberFormat.Format = "0.00";
            sheet.Cell(row, 7).Value = session.CompletedCycles;
            sheet.Cell(row, 10).Value = ProblemText(session);
            sheet.Cell(row, 11).Value = "";
            sheet.Cell(row, 12).Value = StatusText(session);
            sheet.Cell(row, 13).Value = session.Operator;
            sheet.Cell(row, 14).Value = session.DryRun ? "试运行" : session.RecipeName;
        }

        WriteCumulativeFormulas(sheet, lastRow);
        UpdateSummaryFormulas(sheet.Workbook.Worksheet(InfoSheet), lastRow);
    }

    private static void WriteCumulativeFormulas(IXLWorksheet sheet, int lastRow)
    {
        sheet.Cell(2, 8).FormulaA1 = "F2";
        sheet.Cell(2, 9).FormulaA1 = "G2";
        for (var row = 3; row <= lastRow; row++)
        {
            sheet.Cell(row, 8).FormulaA1 = $"H{row - 1}+F{row}";
            sheet.Cell(row, 9).FormulaA1 = $"I{row - 1}+G{row}";
        }
    }

    private static void UpdateSummaryFormulas(IXLWorksheet info, int lastRow)
    {
        info.Cell("B17").FormulaA1 = $"SUM({RunSheet}!F2:F{lastRow})";
        info.Cell("B18").FormulaA1 = $"SUM({RunSheet}!G2:G{lastRow})";
        info.Cell("B19").FormulaA1 = "IF(B12=0,\"\",B18/B12)";
        info.Cell("B20").FormulaA1 = $"COUNTA({RunSheet}!J2:J{lastRow})";
        info.Cell("B21").FormulaA1 = $"COUNTIF({RunSheet}!L2:L{lastRow},\"待确认\")";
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
        }

        if (accuracyRows.Count == 0)
        {
            return;
        }

        var item = accuracyRows[0];
        sheet.Cell(2, 1).Value = item.Time;
        sheet.Cell(2, 2).Value = item.Cycle;
        sheet.Cell(2, 3).Value = item.AxisId;
        sheet.Cell(2, 4).Value = item.AxisName;
        sheet.Cell(2, 5).Value = item.AxisGroup;
        sheet.Cell(2, 6).Value = item.Target;
        sheet.Cell(2, 7).Value = item.TargetPos;
        sheet.Cell(2, 8).Value = item.ActualPos;
        sheet.Cell(2, 9).Value = item.Deviation;
        sheet.Cell(2, 10).Value = item.Pass;
        sheet.Cell(2, 11).Value = item.SpeedName;
        sheet.Cell(2, 12).Value = item.SpeedValue;
        sheet.Cell(2, 13).Value = item.AccTime;
        sheet.Cell(2, 14).Value = item.DecTime;
        sheet.Cell(2, 15).Value = item.LoadStatus;
    }

    internal static AccuracySheetRow ToRow(AccuracyRecord record) => new(
        record.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        record.Cycle,
        record.AxisId,
        record.AxisName,
        record.AxisGroup,
        record.Target,
        record.TargetPos,
        record.ActualPos,
        record.Deviation,
        record.Pass ? "合格" : "超差",
        record.SpeedName,
        record.SpeedValue,
        record.AccTime,
        record.DecTime,
        record.LoadStatus == AxisLoadStatus.Load ? "负载" : "空载");

    private static string ShiftName(DateTime start) =>
        start.Hour is >= 8 and < 20 ? "白班" : "夜班";

    private static string StatusText(AgingSessionRecord session)
    {
        if (session.IsSuccess || session.FinalState == StoredFinalState.Completed)
        {
            return "正常";
        }

        if (session.FinalState == StoredFinalState.Stopped)
        {
            return "正常";
        }

        return "异常";
    }

    private static string ProblemText(AgingSessionRecord session)
    {
        if (!string.IsNullOrWhiteSpace(session.FailureReason))
        {
            return session.FailureReason;
        }

        if (session.Faults.Count == 0)
        {
            return "";
        }

        return string.Join("；", session.Faults.Select(fault =>
            string.IsNullOrWhiteSpace(fault.Code) ? fault.Message : fault.Code + " " + fault.Message));
    }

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

using System.Globalization;
using System.Text;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Report;

/// <summary>历史 CSV。UTF-8 BOM，字段走 <see cref="CsvField.Escape"/>（SPEC AC-35.1）。</summary>
internal static class HistoryCsvExporter
{
    public static async Task WriteAsync(
        string filePath,
        IReadOnlyList<AgingSessionRecord> sessions,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        AppendRow(
            builder,
            "运行Id",
            "开始时间",
            "结束时间",
            "操作员",
            "结果",
            "循环次数",
            "失败原因",
            "机台编号",
            "机台名称",
            "配方");

        foreach (var session in sessions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendRow(
                builder,
                session.Id,
                FormatTime(session.StartTime),
                session.EndTime is { } end ? FormatTime(end) : "",
                session.Operator,
                session.FinalState ?? "",
                session.CompletedCycles.ToString(CultureInfo.InvariantCulture),
                session.FailureReason,
                session.MachineId,
                session.MachineName,
                session.RecipeName);
        }

        var encoding = CsvField.Utf8Bom;
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(builder.ToString());
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0);
        body.CopyTo(bytes, preamble.Length);
        await AtomicFile.WriteAllBytesAsync(filePath, bytes, cancellationToken).ConfigureAwait(false);
    }

    private static string FormatTime(DateTimeOffset time) =>
        time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static void AppendRow(StringBuilder builder, params string?[] fields)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(CsvField.Escape(fields[i]));
        }

        builder.Append("\r\n");
    }
}

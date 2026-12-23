using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.History;

namespace AgingTool.Shared.Contracts.Report;

/// <summary><c>Data/settings.json</c>。</summary>
public sealed class ReportSettings
{
    [JsonPropertyName("LineStation")]
    public string LineStation { get; set; } = "";
}

/// <summary>
/// 线体工站和 Excel 日报表。
/// <see cref="GenerateAsync"/> 按结束日汇总，跨天计入结束日，原子替换当天文件。
/// 文件被占用时抛出 <see cref="IOException"/>，不另存带时间戳的副本。
/// 模板缺失时抛出 <see cref="FileNotFoundException"/>。
/// </summary>
public interface IBurnInReportService
{
    /// <summary>上次成功写入的线体工站。</summary>
    string LineStation { get; }

    /// <summary>
    /// 连续修改按调用顺序串行写入，失败不改变 <see cref="LineStation"/>。
    /// 老化处于预检、运行、暂停或停止中时拒绝。
    /// </summary>
    Task<OperationResult> SaveLineStationAsync(string lineStation, CancellationToken cancellationToken = default);

    Task GenerateAsync(DateOnly day, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按查询导出历史 CSV。文件以 UTF-8 BOM 开头，字段经 <c>CsvField.Escape</c> 处理。
    /// 导出筛选全量，不按界面 200 条截断。
    /// </summary>
    Task<OperationResult> ExportHistoryCsvAsync(
        HistoryQuery query,
        string filePath,
        CancellationToken cancellationToken = default);
}

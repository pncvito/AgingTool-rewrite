using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Report;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeBurnInReportService : IBurnInReportService
{
    public string LineStation { get; set; } = "LINE-1";

    public DateOnly? LastGeneratedDay { get; private set; }

    public Exception? GenerateError { get; set; }

    public int GenerateCalls { get; private set; }

    public List<string> SavedValues { get; } = [];

    public OperationResult SaveResult { get; set; } = OperationResult.Ok();

    public Task<OperationResult> SaveLineStationAsync(
        string lineStation,
        CancellationToken cancellationToken = default)
    {
        SavedValues.Add(lineStation ?? "");
        if (!SaveResult.Success)
        {
            return Task.FromResult(SaveResult);
        }

        LineStation = lineStation ?? "";
        return Task.FromResult(SaveResult);
    }

    public Task GenerateAsync(DateOnly day, CancellationToken cancellationToken = default)
    {
        GenerateCalls++;
        LastGeneratedDay = day;
        if (GenerateError is not null)
        {
            throw GenerateError;
        }

        return Task.CompletedTask;
    }

    public Task<OperationResult> ExportHistoryCsvAsync(
        HistoryQuery query,
        string filePath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());
}

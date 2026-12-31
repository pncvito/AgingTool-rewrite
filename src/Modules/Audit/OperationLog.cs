using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Infrastructure;
using Serilog;

namespace AgingTool.Modules.Audit;

/// <summary>
/// JSONL 操作日志。<c>Data/Audit/yyyy-MM-dd.jsonl</c> 只追加，并用 <c>Prev</c>/<c>Chain</c> 串成哈希链。
/// <see cref="Record"/> 只入队；落盘由写队列或 <see cref="FlushAsync"/> 完成。
/// </summary>
public sealed class OperationLog : IOperationLog
{
    private const string ModifiedReason = "已被修改";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions LineOptions = CreateLineOptions();

    private readonly string _programDirectory;
    private readonly object _gate = new();
    private readonly object _lifetime = new();
    private readonly Queue<OperationLogWrite> _pending = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly SemaphoreSlim _writer = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _consumer;

    public OperationLog()
        : this(AppContext.BaseDirectory)
    {
    }

    public OperationLog(string programDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        _programDirectory = Path.GetFullPath(programDirectory);
    }

    /// <summary>进入队列后立即返回，不在调用线程写盘。</summary>
    public void Record(OperationLogWrite entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Time is null)
        {
            entry = entry with { Time = DateTimeOffset.Now };
        }

        lock (_gate)
        {
            _pending.Enqueue(entry);
        }

        _signal.Release();
    }

    public AuditQueryResult Query(AuditQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Read(query);
    }

    public async Task<AuditQueryResult> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await ReadAsync(query, cancellationToken).ConfigureAwait(false);
    }

    public AuditIntegrity Verify(DateOnly day) => Read(new AuditQuery { Day = day }).Integrity;

    public async Task<OperationResult> ExportCsvAsync(
        AuditQuery query,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();

        var result = Read(query);
        var builder = new StringBuilder();
            AppendCsvRow(builder, "时间", "用户", "类别", "操作", "详情", "结果");
        foreach (var entry in result.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendCsvRow(
                builder,
                entry.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                entry.User,
                entry.Category,
                entry.Action,
                entry.Detail,
                entry.Success ? "成功" : "失败");
        }

        try
        {
            var encoding = CsvField.Utf8Bom;
            var preamble = encoding.GetPreamble();
            var body = encoding.GetBytes(builder.ToString());
            var bytes = new byte[preamble.Length + body.Length];
            preamble.CopyTo(bytes, 0);
            body.CopyTo(bytes, preamble.Length);
            await AtomicFile.WriteAllBytesAsync(filePath, bytes, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail("导出操作日志失败：" + ex.Message);
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        await _writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WritePending();
        }
        finally
        {
            _writer.Release();
        }
    }

    internal Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lifetime)
        {
            if (_consumer is { IsCompleted: false })
            {
                return Task.CompletedTask;
            }

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _consumer = Task.Run(() => ConsumeAsync(token));
        }

        return Task.CompletedTask;
    }

    internal async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? consumer;
        CancellationTokenSource? cts;
        lock (_lifetime)
        {
            consumer = _consumer;
            cts = _cts;
            _consumer = null;
            _cts = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        Exception? consumerError = null;
        if (consumer is not null)
        {
            try
            {
                await consumer.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                consumerError = ex;
            }
        }

        cts?.Dispose();
        await FlushAsync(cancellationToken).ConfigureAwait(false);
        if (consumerError is not null)
        {
            throw consumerError;
        }
    }

    private async Task ConsumeAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!HasPending())
                {
                    await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
                    while (_signal.CurrentCount > 0 && !cancellationToken.IsCancellationRequested)
                    {
                        await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                await _writer.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    WritePending();
                }
                finally
                {
                    _writer.Release();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error(ex, "写入操作日志失败，将重试。");
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private bool HasPending()
    {
        lock (_gate)
        {
            return _pending.Count > 0;
        }
    }

    private AuditQueryResult Read(AuditQuery query)
    {
        _writer.Wait();
        try
        {
            WritePending();
            return ReadUnlocked(query);
        }
        finally
        {
            _writer.Release();
        }
    }

    private async Task<AuditQueryResult> ReadAsync(AuditQuery query, CancellationToken cancellationToken)
    {
        await _writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WritePending();
            return await Task.Run(() => ReadUnlocked(query), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writer.Release();
        }
    }

    private AuditQueryResult ReadUnlocked(AuditQuery query)
    {
        var matched = new List<SequencedEntry>();
        var broken = new List<string>();
        var sequence = 0;
        var days = Days(query).ToList();
        var knownChains = KnownChains(days);
        foreach (var current in days)
        {
            var read = ReadDay(current, knownChains);
            if (!read.Integrity.Intact)
            {
                broken.Add(read.Integrity.Message);
            }

            foreach (var entry in read.Entries)
            {
                var index = sequence++;
                if (Matches(entry, query))
                {
                    matched.Add(new SequencedEntry(entry, index));
                }
            }
        }

        var entries = matched
            .OrderByDescending(item => item.Entry.Time)
            .ThenByDescending(item => item.Index)
            .Select(item => item.Entry)
            .ToArray();
        var integrity = broken.Count == 0
            ? AuditIntegrity.Ok
            : AuditIntegrity.Broken(string.Join("；", broken));
        return new AuditQueryResult(entries, integrity);
    }

    private IEnumerable<DateOnly> Days(AuditQuery query)
    {
        if (query.Day is { } day)
        {
            return [day];
        }

        var directory = AppPaths.Combine(_programDirectory, AppPaths.AuditDirectory);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return ListDays();
    }

    private List<DateOnly> ListDays()
    {
        var directory = AppPaths.Combine(_programDirectory, AppPaths.AuditDirectory);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var days = new List<DateOnly>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (DateOnly.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                days.Add(parsed);
            }
        }

        days.Sort();
        return days;
    }

    private DayRead ReadDay(DateOnly day, HashSet<string> knownChains)
    {
        var lines = ReadPhysicalLines(DayPath(day));
        var entries = new List<OperationLogEntry>(lines.Count);
        var modified = false;
        var missing = false;
        var missingLine = 0;
        var lineNumber = 0;
        foreach (var line in lines)
        {
            lineNumber++;
            if (TryReadChained(line, out var chained, out var recordJson, out var prev, out var chain))
            {
                entries.Add(chained);
                if (prev.Length > 0 && !knownChains.Contains(prev))
                {
                    missing = true;
                    if (missingLine == 0)
                    {
                        missingLine = lineNumber;
                    }
                }

                var expectedChain = AuditChain.Compute(prev, recordJson);
                if (!string.Equals(chain, expectedChain, StringComparison.Ordinal))
                {
                    modified = true;
                }

                continue;
            }

            if (TryParse(line, out var legacy))
            {
                entries.Add(legacy);
            }
        }

        return new DayRead(entries, ToIntegrity(day, modified, missing, missingLine));
    }

    /// <summary>
    /// Known chains come from the checked days and, when the range has a start, the nearest earlier day file.
    /// A Prev is known when it equals one of those chains. Order inside that set does not matter.
    /// A later day outside the range is not included, so a single-day check after a clock rollback can report a gap.
    /// </summary>
    private HashSet<string> KnownChains(IReadOnlyList<DateOnly> checkedDays)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        if (checkedDays.Count == 0)
        {
            return known;
        }

        var start = checkedDays[0];
        DateOnly? preceding = null;
        foreach (var day in ListDays())
        {
            if (day >= start)
            {
                break;
            }

            preceding = day;
        }

        if (preceding is { } previousDay)
        {
            AddChains(previousDay, known);
        }

        foreach (var day in checkedDays)
        {
            AddChains(day, known);
        }

        return known;
    }

    private void AddChains(DateOnly day, HashSet<string> known)
    {
        foreach (var line in ReadPhysicalLines(DayPath(day)))
        {
            if (TryReadChained(line, out _, out _, out _, out var chain))
            {
                known.Add(chain);
            }
        }
    }

    /// <summary>
    /// Next Prev is the last chained line in the newest file.
    /// A newest file with only old lines starts a new chain.
    /// </summary>
    private string ReadTailForAppend()
    {
        var days = ListDays();
        if (days.Count == 0)
        {
            return "";
        }

        string? last = null;
        foreach (var line in ReadPhysicalLines(DayPath(days[^1])))
        {
            if (TryReadChained(line, out _, out _, out _, out var chain))
            {
                last = chain;
            }
        }

        return last ?? "";
    }

    private void WritePending()
    {
        List<OperationLogWrite> batch;
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            batch = new List<OperationLogWrite>(_pending.Count);
            while (_pending.Count > 0)
            {
                batch.Add(_pending.Dequeue());
            }
        }

        try
        {
            WriteBatch(batch);
        }
        catch
        {
            lock (_gate)
            {
                var arrived = new List<OperationLogWrite>(_pending.Count);
                while (_pending.Count > 0)
                {
                    arrived.Add(_pending.Dequeue());
                }

                foreach (var item in batch)
                {
                    _pending.Enqueue(item);
                }

                foreach (var item in arrived)
                {
                    _pending.Enqueue(item);
                }
            }

            throw;
        }
    }

    private void WriteBatch(IReadOnlyList<OperationLogWrite> batch)
    {
        var prev = ReadTailForAppend();
        var order = new List<DateOnly>();
        var groups = new Dictionary<DateOnly, List<string>>();
        foreach (var write in batch)
        {
            var time = write.Time ?? DateTimeOffset.Now;
            var day = DateOnly.FromDateTime(time.DateTime);
            var recordJson = SerializeBody(write, time);
            var chain = AuditChain.Compute(prev, recordJson);
            if (!groups.TryGetValue(day, out var lines))
            {
                lines = [];
                groups.Add(day, lines);
                order.Add(day);
            }

            lines.Add(AttachChain(recordJson, prev, chain));
            prev = chain;
        }

        foreach (var day in order)
        {
            AppendLines(day, groups[day]);
        }
    }

    private void AppendLines(DateOnly day, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var path = DayPath(day);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var pending = NotYetOnDisk(path, lines);
        if (pending.Count == 0)
        {
            return;
        }

        var prefixNewline = File.Exists(path) && new FileInfo(path).Length > 0 && !EndsWithNewline(path);
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, Utf8) { NewLine = "\n" };
        if (prefixNewline)
        {
            writer.Write('\n');
        }

        foreach (var line in pending)
        {
            writer.WriteLine(line);
        }

        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private string DayPath(DateOnly day) => AppPaths.Combine(_programDirectory, AppPaths.AuditFile(day));

    private static string SerializeBody(OperationLogWrite write, DateTimeOffset time)
    {
        var body = new AuditRecordBody
        {
            Time = time,
            User = string.IsNullOrWhiteSpace(write.UserName) ? AuditUsers.System : write.UserName,
            Category = write.Category ?? "",
            Action = write.Action ?? "",
            Detail = string.IsNullOrWhiteSpace(write.Detail) ? null : write.Detail,
            Success = write.Success,
        };
        return JsonSerializer.Serialize(body, LineOptions);
    }

    /// <summary>
    /// The original line is the record JSON with <c>,"Prev":"…","Chain":"…"</c> inserted before the closing brace.
    /// </summary>
    private static string AttachChain(string recordJson, string prev, string chain)
    {
        if (recordJson.Length == 0 || recordJson[^1] != '}')
        {
            throw new InvalidOperationException("操作日志记录不是 JSON 对象。");
        }

        return recordJson[..^1] + ",\"Prev\":\"" + prev + "\",\"Chain\":\"" + chain + "\"}";
    }

    private static bool Matches(OperationLogEntry entry, AuditQuery query)
    {
        var user = query.UserName?.Trim();
        if (!string.IsNullOrEmpty(user) && !Contains(entry.User, user))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(query.Category) &&
            !string.Equals(entry.Category, query.Category, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(query.Keyword))
        {
            return true;
        }

        return Contains(entry.User, query.Keyword) ||
            Contains(entry.Category, query.Keyword) ||
            Contains(entry.Action, query.Keyword) ||
            Contains(entry.Detail, query.Keyword);
    }

    private static bool Contains(string? haystack, string needle) =>
        (haystack ?? "").Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static void AppendCsvRow(StringBuilder builder, params string?[] fields)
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

    private static AuditIntegrity ToIntegrity(DateOnly day, bool modified, bool missing, int missingLine)
    {
        if (!modified && !missing)
        {
            return AuditIntegrity.Ok;
        }

        var missingText = $"{day:yyyy-MM-dd} 第 {missingLine} 行之前的记录缺失（被删除过）";
        if (modified && missing)
        {
            return AuditIntegrity.Broken($"{day:yyyy-MM-dd} 的操作日志已被修改，且第 {missingLine} 行之前的记录缺失（被删除过）。");
        }

        if (modified)
        {
            return AuditIntegrity.Broken($"{day:yyyy-MM-dd} 的操作日志已被修改。");
        }

        return AuditIntegrity.Broken(missingText);
    }

    private static List<string> ReadPhysicalLines(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var text = File.ReadAllText(path);
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        if (text.Length == 0)
        {
            return [];
        }

        var endsWithNewline = text[^1] == '\n';
        var parts = text.Split('\n');
        var limit = parts.Length;
        if (endsWithNewline)
        {
            limit--;
        }
        else if (limit > 0 && string.IsNullOrWhiteSpace(parts[limit - 1].TrimEnd('\r')))
        {
            limit--;
        }

        var lines = new List<string>(Math.Max(limit, 0));
        for (var i = 0; i < limit; i++)
        {
            var line = parts[i].TrimEnd('\r');
            if (!string.IsNullOrWhiteSpace(line))
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    private static IReadOnlyList<string> NotYetOnDisk(string path, IReadOnlyList<string> lines)
    {
        var existing = ReadPhysicalLines(path);
        var skip = 0;
        var max = Math.Min(existing.Count, lines.Count);
        for (var count = max; count >= 1; count--)
        {
            var matches = true;
            for (var i = 0; i < count; i++)
            {
                if (!string.Equals(existing[existing.Count - count + i], lines[i], StringComparison.Ordinal))
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
            {
                skip = count;
                break;
            }
        }

        if (skip == 0)
        {
            return lines;
        }

        if (skip == lines.Count)
        {
            return [];
        }

        var rest = new string[lines.Count - skip];
        for (var i = 0; i < rest.Length; i++)
        {
            rest[i] = lines[skip + i];
        }

        return rest;
    }

    private static bool EndsWithNewline(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (stream.Length == 0)
        {
            return false;
        }

        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() == '\n';
    }

    private static bool TryParse(string line, out OperationLogEntry entry)
    {
        entry = null!;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<OperationLogEntry>(line, LineOptions);
            if (parsed is null)
            {
                return false;
            }

            entry = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadChained(
        string line,
        out OperationLogEntry entry,
        out string recordJson,
        out string prev,
        out string chain)
    {
        entry = null!;
        recordJson = "";
        prev = "";
        chain = "";
        var match = ChainSuffix.Match(line);
        if (!match.Success || !TryParse(line[..match.Index] + "}", out entry))
        {
            return false;
        }

        recordJson = line[..match.Index] + "}";
        prev = match.Groups[1].Value;
        chain = match.Groups[2].Value;
        entry.Prev = prev;
        entry.Chain = chain;
        return true;
    }

    private static readonly Regex ChainSuffix = new(
        ",\"Prev\":\"([0-9A-F]{32})?\",\"Chain\":\"([0-9A-F]{32})\"}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static JsonSerializerOptions CreateLineOptions()
    {
        var options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true,
        };
        options.Converters.Add(new AuditTimeConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private readonly record struct SequencedEntry(OperationLogEntry Entry, int Index);

    private readonly record struct DayRead(List<OperationLogEntry> Entries, AuditIntegrity Integrity);

    /// <summary>
    /// Original chain: first 32 uppercase hex characters of SHA-256(<c>Prev + "|" + record JSON</c>).
    /// </summary>
    private static class AuditChain
    {
        public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffffK";

        public static string Compute(string prev, string recordJson)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(prev + "|" + recordJson));
            return Convert.ToHexString(hash.AsSpan(0, 16));
        }
    }

    private sealed class AuditRecordBody
    {
        public DateTimeOffset Time { get; set; }

        public string User { get; set; } = "";

        public string Category { get; set; } = "";

        public string Action { get; set; } = "";

        public string? Detail { get; set; }

        public bool Success { get; set; }
    }

    private sealed class AuditTimeConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException("操作日志时间必须是字符串。");
            }

            var text = reader.GetString();
            if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
            {
                throw new JsonException("操作日志时间无法解析。");
            }

            return time;
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(AuditChain.TimeFormat, CultureInfo.InvariantCulture));
    }
}

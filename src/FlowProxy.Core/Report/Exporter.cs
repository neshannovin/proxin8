using System.Globalization;
using System.Text;
using System.Text.Json;
using FlowProxy.Core.Models;

namespace FlowProxy.Core.Report;

/// <summary>
/// Exports run results to CSV and JSON files.
/// </summary>
public static class Exporter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Exports results to a UTF-8 CSV file.</summary>
    public static async Task ExportCsvAsync(IEnumerable<RunResult> results, string destinationPath, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,RunId,ProxyUri,Country,AsnType,LatencyMs,Engine,StageReached,Status,ErrorClass,ErrorMessage,DurationMs,Screenshots,Timestamp");

        foreach (RunResult r in results)
        {
            sb.Append(r.Id).Append(',')
              .Append(r.RunId).Append(',')
              .Append(EscapeCsv(r.ProxyUri)).Append(',')
              .Append(EscapeCsv(r.Country)).Append(',')
              .Append(r.AsnType).Append(',')
              .Append(r.LatencyMs).Append(',')
              .Append(r.Engine).Append(',')
              .Append(r.StageReached).Append(',')
              .Append(r.Status).Append(',')
              .Append(r.ErrorClass).Append(',')
              .Append(EscapeCsv(r.ErrorMessage ?? string.Empty)).Append(',')
              .Append(r.DurationMs).Append(',')
              .Append(EscapeCsv(r.Screenshots)).Append(',')
              .AppendLine(r.Timestamp.ToString("O", CultureInfo.InvariantCulture));
        }

        await File.WriteAllTextAsync(destinationPath, sb.ToString(), Encoding.UTF8, ct).ConfigureAwait(false);
    }

    /// <summary>Exports results to a formatted JSON file with schema version.</summary>
    public static async Task ExportJsonAsync(IEnumerable<RunResult> results, string destinationPath, CancellationToken ct = default)
    {
        var payload = new
        {
            version = 1,
            exportedAt = DateTimeOffset.UtcNow,
            results
        };
        string json = JsonSerializer.Serialize(payload, JsonOptions);
        await File.WriteAllTextAsync(destinationPath, json, Encoding.UTF8, ct).ConfigureAwait(false);
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}

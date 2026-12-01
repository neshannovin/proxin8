using System.Text.Json;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Models;

namespace FlowProxy.Core.Data;

/// <summary>
/// Seeds and merges default high-yield proxy sources and sample flow templates.
/// </summary>
public static class SeedData
{
    /// <summary>Ensures bundled high-yield sources and sample flows exist in the database.</summary>
    public static async Task EnsureSeededAsync(Db db, CancellationToken ct = default)
    {
        string? sourcesPath = FindResourceFile("seed_sources.json");
        if (sourcesPath is not null)
        {
            string json = await File.ReadAllTextAsync(sourcesPath, ct).ConfigureAwait(false);
            List<Source>? seeds = JsonSerializer.Deserialize<List<Source>>(json, FlowJson.Options);
            if (seeds is not null)
            {
                List<Source> existing = await db.GetSourcesAsync(ct).ConfigureAwait(false);
                var existingUrls = new HashSet<string>(existing.Select(x => x.UrlOrPath), StringComparer.OrdinalIgnoreCase);
                foreach (Source s in seeds)
                {
                    if (!existingUrls.Contains(s.UrlOrPath))
                    {
                        await db.UpsertSourceAsync(s, ct).ConfigureAwait(false);
                    }
                }
            }
        }

        List<FlowTemplate> existingFlows = await db.GetFlowsAsync(ct).ConfigureAwait(false);
        if (existingFlows.Count == 0)
        {
            string? flowsPath = FindResourceFile("seed_flows.json");
            if (flowsPath is not null)
            {
                string json = await File.ReadAllTextAsync(flowsPath, ct).ConfigureAwait(false);
                List<FlowTemplate>? flows = JsonSerializer.Deserialize<List<FlowTemplate>>(json, FlowJson.Options);
                if (flows is not null)
                {
                    foreach (FlowTemplate f in flows)
                    {
                        await db.SaveFlowAsync(f, ct).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private static string? FindResourceFile(string fileName)
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "resources", fileName),
            Path.Combine(baseDir, fileName),
            Path.Combine(Directory.GetCurrentDirectory(), "resources", fileName)
        ];
        return candidates.FirstOrDefault(File.Exists);
    }
}

using System.Data;
using System.Reflection;
using System.Text.Json;
using FlowProxy.Core.Config;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Models;
using Microsoft.Data.Sqlite;

namespace FlowProxy.Core.Data;

/// <summary>
/// SQLite persistence layer using WAL mode, foreign keys, and schema migrations.
/// </summary>
public sealed class Db
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>Initializes a new <see cref="Db"/> pointing to the specified SQLite file path.</summary>
    public Db(string? databasePath = null)
    {
        string path = databasePath ?? AppSettings.DatabasePath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };
        _connectionString = builder.ToString();
    }

    /// <summary>Opens and configures a SQLite connection with WAL and foreign keys enabled.</summary>
    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return conn;
    }

    /// <summary>Applies all pending embedded SQL migrations.</summary>
    public async Task MigrateAsync(CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);

            await using (var ensure = conn.CreateCommand())
            {
                ensure.CommandText = "CREATE TABLE IF NOT EXISTS schema_migrations (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);";
                await ensure.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var applied = new HashSet<int>();
            await using (var query = conn.CreateCommand())
            {
                query.CommandText = "SELECT version FROM schema_migrations;";
                await using var reader = await query.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    applied.Add(reader.GetInt32(0));
                }
            }

            Assembly asm = typeof(Db).Assembly;
            var migrations = asm.GetManifestResourceNames()
                .Where(n => n.Contains(".Data.Migrations.", StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            foreach (string resourceName in migrations)
            {
                string fileName = resourceName[(resourceName.IndexOf(".Data.Migrations.", StringComparison.Ordinal) + ".Data.Migrations.".Length)..];
                string prefix = fileName.Split('_')[0];
                if (!int.TryParse(prefix, out int version) || applied.Contains(version))
                {
                    continue;
                }

                using Stream stream = asm.GetManifestResourceStream(resourceName)
                    ?? throw new InvalidOperationException($"Missing migration resource: {resourceName}");
                using var sr = new StreamReader(stream);
                string sql = await sr.ReadToEndAsync(ct).ConfigureAwait(false);

                await using var tx = conn.BeginTransaction();
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = sql;
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await using (var mark = conn.CreateCommand())
                {
                    mark.Transaction = tx;
                    mark.CommandText = "INSERT OR IGNORE INTO schema_migrations (version, applied_at) VALUES ($v, $at);";
                    mark.Parameters.AddWithValue("$v", version);
                    mark.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
                    await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await tx.CommitAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // --- Sources ---

    /// <summary>Gets all configured proxy sources.</summary>
    public async Task<List<Source>> GetSourcesAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, url_or_path, default_scheme, interval_minutes, enabled, last_fetch_at, error_count, is_stale, last_ingested_count FROM sources ORDER BY id;";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var list = new List<Source>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Source
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                UrlOrPath = reader.GetString(2),
                DefaultScheme = Enum.TryParse<ProxyScheme>(reader.GetString(3), true, out var s) ? s : ProxyScheme.Http,
                IntervalMinutes = reader.GetInt32(4),
                Enabled = reader.GetInt32(5) == 1,
                LastFetchAt = reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6)),
                ErrorCount = reader.GetInt32(7),
                IsStale = reader.GetInt32(8) == 1,
                LastIngestedCount = reader.GetInt32(9)
            });
        }
        return list;
    }

    /// <summary>Inserts or updates a proxy source.</summary>
    public async Task<long> UpsertSourceAsync(Source source, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            if (source.Id == 0)
            {
                cmd.CommandText = """
                    INSERT INTO sources (name, url_or_path, default_scheme, interval_minutes, enabled, last_fetch_at, error_count, is_stale, last_ingested_count)
                    VALUES ($name, $url, $scheme, $interval, $enabled, $lastFetch, $err, $stale, $ingested)
                    ON CONFLICT(url_or_path) DO UPDATE SET
                        name = excluded.name,
                        default_scheme = excluded.default_scheme,
                        interval_minutes = excluded.interval_minutes,
                        enabled = excluded.enabled
                    RETURNING id;
                    """;
            }
            else
            {
                cmd.CommandText = """
                    UPDATE sources SET
                        name = $name,
                        url_or_path = $url,
                        default_scheme = $scheme,
                        interval_minutes = $interval,
                        enabled = $enabled,
                        last_fetch_at = $lastFetch,
                        error_count = $err,
                        is_stale = $stale,
                        last_ingested_count = $ingested
                    WHERE id = $id
                    RETURNING id;
                    """;
                cmd.Parameters.AddWithValue("$id", source.Id);
            }

            cmd.Parameters.AddWithValue("$name", source.Name);
            cmd.Parameters.AddWithValue("$url", source.UrlOrPath);
            cmd.Parameters.AddWithValue("$scheme", source.DefaultScheme.ToString());
            cmd.Parameters.AddWithValue("$interval", source.IntervalMinutes);
            cmd.Parameters.AddWithValue("$enabled", source.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$lastFetch", source.LastFetchAt?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$err", source.ErrorCount);
            cmd.Parameters.AddWithValue("$stale", source.IsStale ? 1 : 0);
            cmd.Parameters.AddWithValue("$ingested", source.LastIngestedCount);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            source.Id = Convert.ToInt64(scalar);
            return source.Id;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Deletes a source by ID.</summary>
    public async Task DeleteSourceAsync(long id, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM sources WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // --- Proxies ---

    /// <summary>Inserts newly fetched proxies ignoring duplicates on (scheme, host, port).</summary>
    public async Task<int> InsertRawProxiesAsync(IEnumerable<RawProxy> proxies, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = conn.BeginTransaction();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO proxies (scheme, host, port, state) VALUES ($scheme, $host, $port, 'New');";
            var pScheme = cmd.Parameters.Add("$scheme", SqliteType.Text);
            var pHost = cmd.Parameters.Add("$host", SqliteType.Text);
            var pPort = cmd.Parameters.Add("$port", SqliteType.Integer);

            int inserted = 0;
            foreach (RawProxy p in proxies)
            {
                pScheme.Value = p.Scheme.ToString();
                pHost.Value = p.Host;
                pPort.Value = p.Port;
                inserted += await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return inserted;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Returns all proxies ordered by score descending.</summary>
    public async Task<List<ProxyEntry>> GetProxiesAsync(ProxyState? stateFilter = null, int limit = 50000, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = stateFilter.HasValue
            ? "SELECT id, scheme, host, port, country, city, timezone, asn, asn_type, latency_ms, anonymity, score, state, success_count, fail_count, ban_count, last_checked_at, cooldown_until, recent_outcomes FROM proxies WHERE state = $state ORDER BY score DESC, latency_ms ASC LIMIT $limit;"
            : "SELECT id, scheme, host, port, country, city, timezone, asn, asn_type, latency_ms, anonymity, score, state, success_count, fail_count, ban_count, last_checked_at, cooldown_until, recent_outcomes FROM proxies ORDER BY score DESC, latency_ms ASC LIMIT $limit;";
        if (stateFilter.HasValue)
        {
            cmd.Parameters.AddWithValue("$state", stateFilter.Value.ToString());
        }
        cmd.Parameters.AddWithValue("$limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var list = new List<ProxyEntry>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(ReadProxy(reader));
        }
        return list;
    }

    /// <summary>Updates a proxy's validation metrics, score, and lifecycle state.</summary>
    public async Task UpdateProxyAsync(ProxyEntry proxy, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE proxies SET
                    country = $country,
                    city = $city,
                    timezone = $tz,
                    asn = $asn,
                    asn_type = $asnType,
                    latency_ms = $latency,
                    anonymity = $anon,
                    score = $score,
                    state = $state,
                    success_count = $succ,
                    fail_count = $fail,
                    ban_count = $ban,
                    last_checked_at = $checked,
                    cooldown_until = $cooldown,
                    recent_outcomes = $recent
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", proxy.Id);
            cmd.Parameters.AddWithValue("$country", proxy.Country);
            cmd.Parameters.AddWithValue("$city", proxy.City);
            cmd.Parameters.AddWithValue("$tz", proxy.Timezone);
            cmd.Parameters.AddWithValue("$asn", proxy.Asn);
            cmd.Parameters.AddWithValue("$asnType", proxy.AsnType.ToString());
            cmd.Parameters.AddWithValue("$latency", proxy.LatencyMs);
            cmd.Parameters.AddWithValue("$anon", proxy.Anonymity.ToString());
            cmd.Parameters.AddWithValue("$score", proxy.Score);
            cmd.Parameters.AddWithValue("$state", proxy.State.ToString());
            cmd.Parameters.AddWithValue("$succ", proxy.SuccessCount);
            cmd.Parameters.AddWithValue("$fail", proxy.FailCount);
            cmd.Parameters.AddWithValue("$ban", proxy.BanCount);
            cmd.Parameters.AddWithValue("$checked", proxy.LastCheckedAt?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$cooldown", proxy.CooldownUntil?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$recent", proxy.RecentOutcomes);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Deletes proxies by IDs.</summary>
    public async Task DeleteProxiesAsync(IEnumerable<long> ids, CancellationToken ct = default)
    {
        List<long> idList = ids.ToList();
        if (idList.Count == 0)
        {
            return;
        }

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = conn.BeginTransaction();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM proxies WHERE id = $id;";
            var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
            foreach (long id in idList)
            {
                pId.Value = id;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // --- Flows ---

    /// <summary>Gets all saved flow templates.</summary>
    public async Task<List<FlowTemplate>> GetFlowsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_payload FROM flows ORDER BY updated_at DESC;";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var list = new List<FlowTemplate>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            string json = reader.GetString(0);
            var flow = JsonSerializer.Deserialize<FlowTemplate>(json, FlowJson.Options);
            if (flow is not null)
            {
                list.Add(flow);
            }
        }
        return list;
    }

    /// <summary>Saves or updates a flow template and its normalized stages/steps.</summary>
    public async Task SaveFlowAsync(FlowTemplate flow, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string json = JsonSerializer.Serialize(flow, FlowJson.Options);
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = conn.BeginTransaction();

            long flowId;
            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO flows (name, version, engine, json_payload, updated_at)
                    VALUES ($name, $ver, $eng, $json, $upd)
                    ON CONFLICT(name) DO UPDATE SET
                        version = excluded.version,
                        engine = excluded.engine,
                        json_payload = excluded.json_payload,
                        updated_at = excluded.updated_at
                    RETURNING id;
                    """;
                cmd.Parameters.AddWithValue("$name", flow.Name);
                cmd.Parameters.AddWithValue("$ver", flow.Version);
                cmd.Parameters.AddWithValue("$eng", flow.Engine);
                cmd.Parameters.AddWithValue("$json", json);
                cmd.Parameters.AddWithValue("$upd", DateTimeOffset.UtcNow.ToString("O"));
                flowId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
            }

            await using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM stages WHERE flow_id = $fid;";
                del.Parameters.AddWithValue("$fid", flowId);
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            for (int i = 0; i < flow.Stages.Count; i++)
            {
                FlowStage stage = flow.Stages[i];
                long stageId;
                await using (var scmd = conn.CreateCommand())
                {
                    scmd.Transaction = tx;
                    scmd.CommandText = """
                        INSERT INTO stages (flow_id, stage_order, url, relative_to_previous, min_wait_ms, max_wait_ms, timeout_ms, on_fail, enabled)
                        VALUES ($fid, $ord, $url, $rel, $minW, $maxW, $to, $fail, $en)
                        RETURNING id;
                        """;
                    scmd.Parameters.AddWithValue("$fid", flowId);
                    scmd.Parameters.AddWithValue("$ord", i);
                    scmd.Parameters.AddWithValue("$url", stage.Url);
                    scmd.Parameters.AddWithValue("$rel", stage.RelativeToPrevious ? 1 : 0);
                    scmd.Parameters.AddWithValue("$minW", stage.MinWaitMs);
                    scmd.Parameters.AddWithValue("$maxW", stage.MaxWaitMs);
                    scmd.Parameters.AddWithValue("$to", stage.TimeoutMs);
                    scmd.Parameters.AddWithValue("$fail", stage.OnFail);
                    scmd.Parameters.AddWithValue("$en", stage.Enabled ? 1 : 0);
                    stageId = Convert.ToInt64(await scmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
                }

                for (int j = 0; j < stage.Steps.Count; j++)
                {
                    FlowStep step = stage.Steps[j];
                    await using var stcmd = conn.CreateCommand();
                    stcmd.Transaction = tx;
                    stcmd.CommandText = """
                        INSERT INTO steps (stage_id, step_order, step_type, selectors_json, text_value, extra_value, timeout_ms, optional)
                        VALUES ($sid, $ord, $type, $sel, $txt, $val, $to, $opt);
                        """;
                    stcmd.Parameters.AddWithValue("$sid", stageId);
                    stcmd.Parameters.AddWithValue("$ord", j);
                    stcmd.Parameters.AddWithValue("$type", step.Type);
                    stcmd.Parameters.AddWithValue("$sel", JsonSerializer.Serialize(step.Selectors));
                    stcmd.Parameters.AddWithValue("$txt", (object?)step.Text ?? DBNull.Value);
                    stcmd.Parameters.AddWithValue("$val", (object?)step.Value ?? DBNull.Value);
                    stcmd.Parameters.AddWithValue("$to", (object?)step.TimeoutMs ?? DBNull.Value);
                    stcmd.Parameters.AddWithValue("$opt", step.Optional ? 1 : 0);
                    await stcmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // --- Runs & Results ---

    /// <summary>Creates a new batch run session record.</summary>
    public async Task<long> CreateRunAsync(RunSession session, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO runs (flow_name, engine, requested_count, started_at, status)
                VALUES ($flow, $eng, $cnt, $start, $status)
                RETURNING id;
                """;
            cmd.Parameters.AddWithValue("$flow", session.FlowName);
            cmd.Parameters.AddWithValue("$eng", session.Engine.ToString());
            cmd.Parameters.AddWithValue("$cnt", session.RequestedCount);
            cmd.Parameters.AddWithValue("$start", session.StartedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$status", session.Status.ToString());
            session.Id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
            return session.Id;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Updates a batch run session status.</summary>
    public async Task CompleteRunAsync(long runId, RunStatus status, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE runs SET status = $status, completed_at = $comp WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", runId);
            cmd.Parameters.AddWithValue("$status", status.ToString());
            cmd.Parameters.AddWithValue("$comp", DateTimeOffset.UtcNow.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Inserts a per-proxy run result row.</summary>
    public async Task InsertResultAsync(RunResult result, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO results (run_id, proxy_id, proxy_uri, country, asn_type, latency_ms, engine, stage_reached, status, error_class, error_message, duration_ms, screenshots, timestamp)
                VALUES ($runId, $pid, $puri, $country, $asnType, $lat, $eng, $stage, $status, $errClass, $errMsg, $dur, $shots, $ts)
                RETURNING id;
                """;
            cmd.Parameters.AddWithValue("$runId", result.RunId);
            cmd.Parameters.AddWithValue("$pid", result.ProxyId);
            cmd.Parameters.AddWithValue("$puri", result.ProxyUri);
            cmd.Parameters.AddWithValue("$country", result.Country);
            cmd.Parameters.AddWithValue("$asnType", result.AsnType.ToString());
            cmd.Parameters.AddWithValue("$lat", result.LatencyMs);
            cmd.Parameters.AddWithValue("$eng", result.Engine.ToString());
            cmd.Parameters.AddWithValue("$stage", result.StageReached);
            cmd.Parameters.AddWithValue("$status", result.Status.ToString());
            cmd.Parameters.AddWithValue("$errClass", result.ErrorClass.ToString());
            cmd.Parameters.AddWithValue("$errMsg", (object?)result.ErrorMessage ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dur", result.DurationMs);
            cmd.Parameters.AddWithValue("$shots", result.Screenshots);
            cmd.Parameters.AddWithValue("$ts", result.Timestamp.ToString("O"));
            result.Id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Queries run results ordered by most recent.</summary>
    public async Task<List<RunResult>> GetResultsAsync(long? runId = null, int limit = 2000, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = runId.HasValue
            ? "SELECT id, run_id, proxy_id, proxy_uri, country, asn_type, latency_ms, engine, stage_reached, status, error_class, error_message, duration_ms, screenshots, timestamp FROM results WHERE run_id = $rid ORDER BY id DESC LIMIT $limit;"
            : "SELECT id, run_id, proxy_id, proxy_uri, country, asn_type, latency_ms, engine, stage_reached, status, error_class, error_message, duration_ms, screenshots, timestamp FROM results ORDER BY id DESC LIMIT $limit;";
        if (runId.HasValue)
        {
            cmd.Parameters.AddWithValue("$rid", runId.Value);
        }
        cmd.Parameters.AddWithValue("$limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var list = new List<RunResult>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new RunResult
            {
                Id = reader.GetInt64(0),
                RunId = reader.GetInt64(1),
                ProxyId = reader.GetInt64(2),
                ProxyUri = reader.GetString(3),
                Country = reader.GetString(4),
                AsnType = Enum.TryParse<AsnType>(reader.GetString(5), true, out var at) ? at : AsnType.Unknown,
                LatencyMs = reader.GetInt32(6),
                Engine = Enum.TryParse<EngineKind>(reader.GetString(7), true, out var ek) ? ek : EngineKind.B,
                StageReached = reader.GetInt32(8),
                Status = Enum.TryParse<RunStatus>(reader.GetString(9), true, out var rs) ? rs : RunStatus.Failed,
                ErrorClass = Enum.TryParse<ErrorClass>(reader.GetString(10), true, out var ec) ? ec : ErrorClass.None,
                ErrorMessage = reader.IsDBNull(11) ? null : reader.GetString(11),
                DurationMs = reader.GetInt64(12),
                Screenshots = reader.GetString(13),
                Timestamp = DateTimeOffset.Parse(reader.GetString(14))
            });
        }
        return list;
    }

    /// <summary>Persists a structured event log row.</summary>
    public async Task LogEventAsync(string level, string category, string message, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO events (timestamp, level, category, message) VALUES ($ts, $lvl, $cat, $msg);";
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$lvl", level);
            cmd.Parameters.AddWithValue("$cat", category);
            cmd.Parameters.AddWithValue("$msg", message);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static ProxyEntry ReadProxy(IDataRecord r) => new()
    {
        Id = r.GetInt64(0),
        Scheme = Enum.TryParse<ProxyScheme>(r.GetString(1), true, out var s) ? s : ProxyScheme.Http,
        Host = r.GetString(2),
        Port = r.GetInt32(3),
        Country = r.GetString(4),
        City = r.GetString(5),
        Timezone = r.GetString(6),
        Asn = r.GetString(7),
        AsnType = Enum.TryParse<AsnType>(r.GetString(8), true, out var at) ? at : AsnType.Unknown,
        LatencyMs = r.GetInt32(9),
        Anonymity = Enum.TryParse<AnonymityLevel>(r.GetString(10), true, out var an) ? an : AnonymityLevel.Unknown,
        Score = r.GetInt32(11),
        State = Enum.TryParse<ProxyState>(r.GetString(12), true, out var st) ? st : ProxyState.New,
        SuccessCount = r.GetInt32(13),
        FailCount = r.GetInt32(14),
        BanCount = r.GetInt32(15),
        LastCheckedAt = r.IsDBNull(16) ? null : DateTimeOffset.Parse(r.GetString(16)),
        CooldownUntil = r.IsDBNull(17) ? null : DateTimeOffset.Parse(r.GetString(17)),
        RecentOutcomes = r.GetString(18)
    };
}

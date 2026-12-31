using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.Infrastructure.Storage;

/// <summary>
/// SQLite-backed repository for persisted <see cref="PrintJob"/> records, raw <c>.prn</c> files, and rendered pages.
/// </summary>
public sealed partial class SqliteJobRepository : IJobRepository, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _dataDirectory;
    private readonly string _jobsDirectory;
    private readonly string _connectionString;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SqliteJobRepository> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteJobRepository"/> class.
    /// </summary>
    /// <param name="dataDirectory">Root persistence directory.</param>
    /// <param name="timeProvider">Time provider.</param>
    /// <param name="logger">Logger instance.</param>
    public SqliteJobRepository(
        string dataDirectory,
        TimeProvider timeProvider,
        ILogger<SqliteJobRepository> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dataDirectory = dataDirectory;
        _jobsDirectory = Path.Combine(dataDirectory, "jobs");
        string dbPath = Path.Combine(dataDirectory, "jobs.db");
        _connectionString = $"Data Source={dbPath};Pooling=False;Foreign Keys=True";
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(_jobsDirectory);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                const string ddl = """
                    PRAGMA journal_mode=WAL;
                    PRAGMA busy_timeout=5000;
                    PRAGMA foreign_keys=ON;

                    CREATE TABLE IF NOT EXISTS print_jobs (
                        id TEXT PRIMARY KEY,
                        sequence_number INTEGER NOT NULL UNIQUE,
                        received_at_utc TEXT NOT NULL,
                        protocol TEXT NOT NULL,
                        status TEXT NOT NULL,
                        payload_byte_length INTEGER NOT NULL,
                        raw_payload_path TEXT NOT NULL,
                        page_count INTEGER NOT NULL,
                        render_parameters_json TEXT NOT NULL,
                        error_code TEXT NULL,
                        error_message TEXT NULL
                    );

                    CREATE TABLE IF NOT EXISTS job_pages (
                        job_id TEXT NOT NULL,
                        page_index INTEGER NOT NULL,
                        image_path TEXT NOT NULL,
                        pixel_width INTEGER NOT NULL,
                        pixel_height INTEGER NOT NULL,
                        PRIMARY KEY (job_id, page_index),
                        FOREIGN KEY (job_id) REFERENCES print_jobs(id) ON DELETE CASCADE
                    );

                    CREATE INDEX IF NOT EXISTS idx_print_jobs_seq ON print_jobs(sequence_number DESC);
                    """;

                var command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = ddl;
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<PrintJob> CreateQueuedJobAsync(
        Guid jobId,
        DateTimeOffset receivedAtUtc,
        DetectedProtocol protocol,
        byte[] rawPayload,
        RenderParameters renderParameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rawPayload);
        ArgumentNullException.ThrowIfNull(renderParameters);

        string jobDirectory = Path.Combine(_jobsDirectory, jobId.ToString("N"));
        string rawPath = Path.Combine(jobDirectory, "raw.prn");
        Directory.CreateDirectory(jobDirectory);

        await File.WriteAllBytesAsync(rawPath, rawPayload, cancellationToken).ConfigureAwait(false);

        DateTimeOffset effectiveTimestamp = receivedAtUtc == default ? _timeProvider.GetUtcNow() : receivedAtUtc;
        string paramsJson = JsonSerializer.Serialize(renderParameters, JsonOptions);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long sequenceNumber = await InsertQueuedJobRowAsync(
                jobId,
                effectiveTimestamp,
                protocol,
                rawPayload.LongLength,
                rawPath,
                paramsJson,
                cancellationToken).ConfigureAwait(false);

            return new PrintJob
            {
                Id = jobId,
                SequenceNumber = sequenceNumber,
                ReceivedAtUtc = effectiveTimestamp,
                Protocol = protocol,
                Status = PrintJobStatus.Queued,
                PayloadByteLength = rawPayload.LongLength,
                RawPayloadPath = rawPath,
                PageCount = 0,
                RenderParameters = renderParameters,
                Pages = [],
            };
        }
        catch
        {
            TryDeleteDirectory(jobDirectory);
            throw;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<long> InsertQueuedJobRowAsync(
        Guid jobId,
        DateTimeOffset receivedAtUtc,
        DetectedProtocol protocol,
        long payloadByteLength,
        string rawPath,
        string paramsJson,
        CancellationToken cancellationToken)
    {
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                long sequenceNumber = await GetNextSequenceNumberAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

                var cmd = connection.CreateCommand();
                await using (cmd.ConfigureAwait(false))
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText = """
                        INSERT INTO print_jobs (
                            id, sequence_number, received_at_utc, protocol, status,
                            payload_byte_length, raw_payload_path, page_count,
                            render_parameters_json, error_code, error_message)
                        VALUES (
                            @id, @seq, @receivedAt, @protocol, @status,
                            @byteLength, @rawPath, 0,
                            @paramsJson, NULL, NULL);
                        """;
                    cmd.Parameters.AddWithValue("@id", jobId.ToString("D"));
                    cmd.Parameters.AddWithValue("@seq", sequenceNumber);
                    cmd.Parameters.AddWithValue("@receivedAt", receivedAtUtc.ToString("O", CultureInfo.InvariantCulture));
                    cmd.Parameters.AddWithValue("@protocol", protocol.ToString());
                    cmd.Parameters.AddWithValue("@status", PrintJobStatus.Queued.ToString());
                    cmd.Parameters.AddWithValue("@byteLength", payloadByteLength);
                    cmd.Parameters.AddWithValue("@rawPath", rawPath);
                    cmd.Parameters.AddWithValue("@paramsJson", paramsJson);
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return sequenceNumber;
            }
        }
    }

    /// <inheritdoc />
    public async Task UpdateJobRenderingAsync(
        Guid jobId,
        RenderParameters renderParameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderParameters);

        string paramsJson = JsonSerializer.Serialize(renderParameters, JsonOptions);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    var updateCmd = connection.CreateCommand();
                    await using (updateCmd.ConfigureAwait(false))
                    {
                        updateCmd.Transaction = transaction;
                        updateCmd.CommandText = """
                            UPDATE print_jobs
                            SET status = @status,
                                page_count = 0,
                                render_parameters_json = @paramsJson,
                                error_code = NULL,
                                error_message = NULL
                            WHERE id = @id;
                            """;
                        updateCmd.Parameters.AddWithValue("@id", jobId.ToString("D"));
                        updateCmd.Parameters.AddWithValue("@status", PrintJobStatus.Rendering.ToString());
                        updateCmd.Parameters.AddWithValue("@paramsJson", paramsJson);
                        await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }

                    await DeletePagesForJobAsync(connection, transaction, jobId, cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task UpdateJobResultAsync(
        Guid jobId,
        PrintJobStatus status,
        IReadOnlyList<RenderedPage> pages,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);

        int pageCount = status == PrintJobStatus.Succeeded ? pages.Count : 0;

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await UpdateJobResultCoreAsync(jobId, status, pageCount, pages, errorCode, errorMessage, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task UpdateJobResultCoreAsync(
        Guid jobId,
        PrintJobStatus status,
        int pageCount,
        IReadOnlyList<RenderedPage> pages,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken)
    {
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                int affectedRows;
                var updateCmd = connection.CreateCommand();
                await using (updateCmd.ConfigureAwait(false))
                {
                    updateCmd.Transaction = transaction;
                    updateCmd.CommandText = """
                        UPDATE print_jobs
                        SET status = @status,
                            page_count = @pageCount,
                            error_code = @errorCode,
                            error_message = @errorMessage
                        WHERE id = @id;
                        """;
                    updateCmd.Parameters.AddWithValue("@id", jobId.ToString("D"));
                    updateCmd.Parameters.AddWithValue("@status", status.ToString());
                    updateCmd.Parameters.AddWithValue("@pageCount", pageCount);
                    updateCmd.Parameters.AddWithValue("@errorCode", (object?)errorCode ?? DBNull.Value);
                    updateCmd.Parameters.AddWithValue("@errorMessage", (object?)errorMessage ?? DBNull.Value);
                    affectedRows = await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                if (affectedRows == 0)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }

                await DeletePagesForJobAsync(connection, transaction, jobId, cancellationToken).ConfigureAwait(false);

                if (status == PrintJobStatus.Succeeded)
                {
                    foreach (RenderedPage page in pages.OrderBy(static p => p.PageIndex))
                    {
                        await InsertPageAsync(connection, transaction, jobId, page, cancellationToken).ConfigureAwait(false);
                    }
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<PrintJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            PrintJob? job = null;
            var cmd = connection.CreateCommand();
            await using (cmd.ConfigureAwait(false))
            {
                cmd.CommandText = """
                    SELECT id, sequence_number, received_at_utc, protocol, status,
                           payload_byte_length, raw_payload_path, page_count,
                           render_parameters_json, error_code, error_message
                    FROM print_jobs
                    WHERE id = @id;
                    """;
                cmd.Parameters.AddWithValue("@id", jobId.ToString("D"));

                var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        job = ReadJobRow(reader);
                    }
                }
            }

            if (job is null)
            {
                return null;
            }

            List<RenderedPage> pages = await ReadPagesForJobAsync(connection, jobId, cancellationToken).ConfigureAwait(false);
            return job with { Pages = pages };
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PrintJob>> ListJobsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var jobs = new List<PrintJob>();
            var cmd = connection.CreateCommand();
            await using (cmd.ConfigureAwait(false))
            {
                cmd.CommandText = """
                    SELECT id, sequence_number, received_at_utc, protocol, status,
                           payload_byte_length, raw_payload_path, page_count,
                           render_parameters_json, error_code, error_message
                    FROM print_jobs
                    ORDER BY sequence_number DESC
                    LIMIT @limit;
                    """;
                cmd.Parameters.AddWithValue("@limit", limit);

                var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        jobs.Add(ReadJobRow(reader));
                    }
                }
            }

            if (jobs.Count == 0)
            {
                return jobs;
            }

            Dictionary<Guid, List<RenderedPage>> pagesByJob = await ReadAllPagesGroupedAsync(connection, cancellationToken).ConfigureAwait(false);
            for (int i = 0; i < jobs.Count; i++)
            {
                if (pagesByJob.TryGetValue(jobs[i].Id, out List<RenderedPage>? jobPages))
                {
                    jobs[i] = jobs[i] with { Pages = jobPages };
                }
            }

            return jobs;
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> ReadRawPayloadAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        string? rawPath = null;
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var cmd = connection.CreateCommand();
            await using (cmd.ConfigureAwait(false))
            {
                cmd.CommandText = "SELECT raw_payload_path FROM print_jobs WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", jobId.ToString("D"));
                object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                rawPath = scalar as string;
            }
        }

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            throw new KeyNotFoundException($"Print job '{jobId}' was not found.");
        }

        return await File.ReadAllBytesAsync(rawPath, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> EnforceFifoLimitAsync(int maxHistoryJobs, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHistoryJobs, 1);

        List<string> evictedDirectories;

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            evictedDirectories = await SelectAndDeleteEvictedJobsAsync(maxHistoryJobs, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }

        foreach (string rawPayloadPath in evictedDirectories)
        {
            string? jobDirectory = Path.GetDirectoryName(rawPayloadPath);
            if (!string.IsNullOrWhiteSpace(jobDirectory))
            {
                TryDeleteDirectory(jobDirectory);
            }
        }

        return evictedDirectories.Count;
    }

    private async Task<List<string>> SelectAndDeleteEvictedJobsAsync(int maxHistoryJobs, CancellationToken cancellationToken)
    {
        var evictedPaths = new List<string>();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var selectCmd = connection.CreateCommand();
                await using (selectCmd.ConfigureAwait(false))
                {
                    selectCmd.Transaction = transaction;
                    selectCmd.CommandText = """
                        SELECT raw_payload_path
                        FROM print_jobs
                        WHERE id NOT IN (
                            SELECT id
                            FROM print_jobs
                            ORDER BY sequence_number DESC
                            LIMIT @keepCount
                        )
                        ORDER BY sequence_number ASC;
                        """;
                    selectCmd.Parameters.AddWithValue("@keepCount", maxHistoryJobs);

                    var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            evictedPaths.Add(reader.GetString(0));
                        }
                    }
                }

                if (evictedPaths.Count > 0)
                {
                    var deleteCmd = connection.CreateCommand();
                    await using (deleteCmd.ConfigureAwait(false))
                    {
                        deleteCmd.Transaction = transaction;
                        deleteCmd.CommandText = """
                            DELETE FROM print_jobs
                            WHERE id NOT IN (
                                SELECT id
                                FROM print_jobs
                                ORDER BY sequence_number DESC
                                LIMIT @keepCount
                            );
                            """;
                        deleteCmd.Parameters.AddWithValue("@keepCount", maxHistoryJobs);
                        await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return evictedPaths;
    }

    /// <summary>
    /// Releases synchronization resources held by the repository.
    /// </summary>
    public void Dispose()
    {
        _writeLock.Dispose();
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var pragmaCmd = connection.CreateCommand();
        await using (pragmaCmd.ConfigureAwait(false))
        {
            pragmaCmd.CommandText = "PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
            await pragmaCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection;
    }

    private static async Task<long> GetNextSequenceNumberAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        var cmd = connection.CreateCommand();
        await using (cmd.ConfigureAwait(false))
        {
            cmd.Transaction = transaction;
            cmd.CommandText = "SELECT COALESCE(MAX(sequence_number), 0) + 1 FROM print_jobs;";
            object? result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return Convert.ToInt64(result, CultureInfo.InvariantCulture);
        }
    }

    private static async Task DeletePagesForJobAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var cmd = connection.CreateCommand();
        await using (cmd.ConfigureAwait(false))
        {
            cmd.Transaction = transaction;
            cmd.CommandText = "DELETE FROM job_pages WHERE job_id = @id;";
            cmd.Parameters.AddWithValue("@id", jobId.ToString("D"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task InsertPageAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Guid jobId,
        RenderedPage page,
        CancellationToken cancellationToken)
    {
        var cmd = connection.CreateCommand();
        await using (cmd.ConfigureAwait(false))
        {
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO job_pages (job_id, page_index, image_path, pixel_width, pixel_height)
                VALUES (@jobId, @pageIndex, @imagePath, @width, @height);
                """;
            cmd.Parameters.AddWithValue("@jobId", jobId.ToString("D"));
            cmd.Parameters.AddWithValue("@pageIndex", page.PageIndex);
            cmd.Parameters.AddWithValue("@imagePath", page.ImagePath);
            cmd.Parameters.AddWithValue("@width", page.PixelWidth);
            cmd.Parameters.AddWithValue("@height", page.PixelHeight);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<List<RenderedPage>> ReadPagesForJobAsync(
        SqliteConnection connection,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var pages = new List<RenderedPage>();
        var cmd = connection.CreateCommand();
        await using (cmd.ConfigureAwait(false))
        {
            cmd.CommandText = """
                SELECT job_id, page_index, image_path, pixel_width, pixel_height
                FROM job_pages
                WHERE job_id = @id
                ORDER BY page_index ASC;
                """;
            cmd.Parameters.AddWithValue("@id", jobId.ToString("D"));

            var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    pages.Add(ReadPageRow(reader));
                }
            }
        }

        return pages;
    }

    private static async Task<Dictionary<Guid, List<RenderedPage>>> ReadAllPagesGroupedAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var grouped = new Dictionary<Guid, List<RenderedPage>>();
        var cmd = connection.CreateCommand();
        await using (cmd.ConfigureAwait(false))
        {
            cmd.CommandText = """
                SELECT job_id, page_index, image_path, pixel_width, pixel_height
                FROM job_pages
                ORDER BY job_id ASC, page_index ASC;
                """;

            var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    RenderedPage page = ReadPageRow(reader);
                    if (!grouped.TryGetValue(page.JobId, out List<RenderedPage>? list))
                    {
                        list = [];
                        grouped[page.JobId] = list;
                    }

                    list.Add(page);
                }
            }
        }

        return grouped;
    }

    private static PrintJob ReadJobRow(SqliteDataReader reader)
    {
        Guid id = Guid.Parse(reader.GetString(0));
        long sequenceNumber = reader.GetInt64(1);
        DateTimeOffset receivedAt = DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        DetectedProtocol protocol = Enum.Parse<DetectedProtocol>(reader.GetString(3));
        PrintJobStatus status = Enum.Parse<PrintJobStatus>(reader.GetString(4));
        long byteLength = reader.GetInt64(5);
        string rawPath = reader.GetString(6);
        int pageCount = reader.GetInt32(7);
        RenderParameters renderParameters = JsonSerializer.Deserialize<RenderParameters>(reader.GetString(8), JsonOptions) ?? new RenderParameters();
        string? errorCode = reader.IsDBNull(9) ? null : reader.GetString(9);
        string? errorMessage = reader.IsDBNull(10) ? null : reader.GetString(10);

        return new PrintJob
        {
            Id = id,
            SequenceNumber = sequenceNumber,
            ReceivedAtUtc = receivedAt,
            Protocol = protocol,
            Status = status,
            PayloadByteLength = byteLength,
            RawPayloadPath = rawPath,
            PageCount = pageCount,
            RenderParameters = renderParameters,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage,
            Pages = [],
        };
    }

    private static RenderedPage ReadPageRow(SqliteDataReader reader)
        => new(
            Guid.Parse(reader.GetString(0)),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetInt32(4));

    private void TryDeleteDirectory(string directoryPath)
    {
        try
        {
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
        catch (IOException ex)
        {
            LogDeleteDirectoryFailed(_logger, directoryPath, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogDeleteDirectoryFailed(_logger, directoryPath, ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Failed to delete job artifact directory {JobDirectory}")]
    private static partial void LogDeleteDirectoryFailed(ILogger logger, string jobDirectory, Exception exception);
}

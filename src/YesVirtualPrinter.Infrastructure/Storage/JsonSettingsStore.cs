using System.Text.Json;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.Infrastructure.Storage;

/// <summary>
/// Atomic JSON file store for <see cref="AppSettings"/>.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private const int MinListenPort = 1;
    private const int MaxListenPort = 65535;
    private const int MinIdleFrameTimeoutMs = 50;
    private const int MaxIdleFrameTimeoutMs = 30_000;
    private const long MinMaxPayloadBytes = 1024;
    private const long MaxMaxPayloadBytes = 268_435_456;
    private const int MinMaxHistoryJobs = 1;
    private const int MaxMaxHistoryJobs = 1000;
    private const int MinPostScriptDpi = 72;
    private const int MaxPostScriptDpi = 600;
    private static readonly TimeSpan MinPostScriptTimeout = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan MaxPostScriptTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MinLabelaryPageTimeout = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan MaxLabelaryPageTimeout = TimeSpan.FromMinutes(2);
    private static readonly AppSettings Defaults = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _dataDirectory;
    private readonly string _settingsFilePath;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonSettingsStore"/> class.
    /// </summary>
    /// <param name="dataDirectory">Root persistence directory.</param>
    public JsonSettingsStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _dataDirectory = dataDirectory;
        _settingsFilePath = Path.Combine(dataDirectory, "settings.json");
    }

    /// <inheritdoc />
    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_settingsFilePath))
        {
            return new AppSettings();
        }

        var stream = new FileStream(
            _settingsFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            AppSettings? loaded = await JsonSerializer
                .DeserializeAsync<AppSettings>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            return loaded is null ? new AppSettings() : Sanitize(loaded);
        }
    }

    private static AppSettings Sanitize(AppSettings settings) => settings with
    {
        ListenPort = settings.ListenPort is >= MinListenPort and <= MaxListenPort
            ? settings.ListenPort
            : Defaults.ListenPort,
        IdleFrameTimeoutMs = ClampInt(
            settings.IdleFrameTimeoutMs,
            MinIdleFrameTimeoutMs,
            MaxIdleFrameTimeoutMs,
            Defaults.IdleFrameTimeoutMs),
        MaxPayloadBytes = ClampLong(
            settings.MaxPayloadBytes,
            MinMaxPayloadBytes,
            MaxMaxPayloadBytes,
            Defaults.MaxPayloadBytes),
        MaxHistoryJobs = ClampInt(
            settings.MaxHistoryJobs,
            MinMaxHistoryJobs,
            MaxMaxHistoryJobs,
            Defaults.MaxHistoryJobs),
        DefaultPostScriptDpi = ClampInt(
            settings.DefaultPostScriptDpi,
            MinPostScriptDpi,
            MaxPostScriptDpi,
            Defaults.DefaultPostScriptDpi),
        DefaultZplDpmm = settings.DefaultZplDpmm is 6 or 8 or 12 or 24
            ? settings.DefaultZplDpmm
            : Defaults.DefaultZplDpmm,
        DefaultEscPosPaperWidthMm = settings.DefaultEscPosPaperWidthMm is 58 or 80
            ? settings.DefaultEscPosPaperWidthMm
            : Defaults.DefaultEscPosPaperWidthMm,
        PostScriptTimeout = ClampTimeout(
            settings.PostScriptTimeout,
            MinPostScriptTimeout,
            MaxPostScriptTimeout,
            Defaults.PostScriptTimeout),
        LabelaryPageTimeout = ClampTimeout(
            settings.LabelaryPageTimeout,
            MinLabelaryPageTimeout,
            MaxLabelaryPageTimeout,
            Defaults.LabelaryPageTimeout),
        SkippedUpdateVersion = SemanticVersion.TryParse(settings.SkippedUpdateVersion, out SemanticVersion? skipped) && skipped is not null
            ? skipped.NormalizedVersion
            : null,
    };

    private static int ClampInt(int value, int min, int max, int fallback)
        => value <= 0 ? fallback : Math.Clamp(value, min, max);

    private static long ClampLong(long value, long min, long max, long fallback)
        => value <= 0 ? fallback : Math.Clamp(value, min, max);

    private static TimeSpan ClampTimeout(TimeSpan value, TimeSpan min, TimeSpan max, TimeSpan fallback)
    {
        if (value <= TimeSpan.Zero)
        {
            return fallback;
        }

        if (value < min)
        {
            return min;
        }

        return value > max ? max : value;
    }

    /// <inheritdoc />
    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Directory.CreateDirectory(_dataDirectory);
        string tempPath = Path.Combine(_dataDirectory, $"settings.{Guid.NewGuid():N}.tmp");

        try
        {
            var stream = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer
                    .SerializeAsync(stream, settings, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, _settingsFilePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }
    }
}

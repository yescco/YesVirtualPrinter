using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YesVirtualPrinter.Core.Rendering;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// View model for inspecting raw print payloads in Hex or decoded Text mode and triggering replay/export.
/// </summary>
public sealed class RawPayloadViewModel : ObservableObject
{
    private const int MaxHexPreviewBytes = 65_536;
    private const int MaxTextPreviewBytes = 262_144;

    private byte[]? _rawBytes;
    private bool _isHexMode = true;
    private string _selectedEncodingName = "GB18030";
    private string _formattedContent = string.Empty;
    private Guid? _currentJobId;
    private bool _hasPayload;

    /// <summary>
    /// Initializes a new instance of the <see cref="RawPayloadViewModel"/> class.
    /// </summary>
    public RawPayloadViewModel()
    {
        ToggleHexModeCommand = new RelayCommand(() => IsHexMode = !IsHexMode);
        SetModeCommand = new RelayCommand<bool>(mode => IsHexMode = mode);
        ReplayCommand = new AsyncRelayCommand(() => InvokeCallbackAsync(ReplayRequested), CanExecuteJobAction);
        ExportPngCommand = new AsyncRelayCommand(() => InvokeCallbackAsync(ExportPngRequested), CanExecuteJobAction);
        ExportPrnCommand = new AsyncRelayCommand(() => InvokeCallbackAsync(ExportPrnRequested), CanExecuteJobAction);
    }

    /// <summary>Raised when the user requests replaying the inspected job.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Guid, Task>? ReplayRequested;

    /// <summary>Raised when the user requests exporting rendered PNG pages.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Guid, Task>? ExportPngRequested;

    /// <summary>Raised when the user requests exporting the raw <c>.prn</c> payload.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Guid, Task>? ExportPrnRequested;

    /// <summary>Gets or sets a value indicating whether Hex view mode is active.</summary>
    public bool IsHexMode
    {
        get => _isHexMode;
        set
        {
            if (SetProperty(ref _isHexMode, value))
            {
                OnPropertyChanged(nameof(IsTextMode));
                RefreshFormattedContent();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether Text view mode is active.</summary>
    public bool IsTextMode
    {
        get => !_isHexMode;
        set => IsHexMode = !value;
    }

    /// <summary>Gets or sets the active text decoding name (<c>GB18030</c> or <c>UTF-8</c>).</summary>
    public string SelectedEncodingName
    {
        get => _selectedEncodingName;
        set
        {
            string normalized = string.IsNullOrWhiteSpace(value) ? "GB18030" : value;
            if (SetProperty(ref _selectedEncodingName, normalized))
            {
                RefreshFormattedContent();
            }
        }
    }

    /// <summary>Gets the supported text encoding choices.</summary>
    public IReadOnlyList<string> AvailableEncodings { get; } = ["GB18030", "UTF-8"];

    /// <summary>Gets the formatted Hex or Text representation of the payload.</summary>
    public string FormattedContent
    {
        get => _formattedContent;
        private set => SetProperty(ref _formattedContent, value);
    }

    /// <summary>Gets the currently loaded job identifier.</summary>
    public Guid? CurrentJobId
    {
        get => _currentJobId;
        private set => SetProperty(ref _currentJobId, value);
    }

    /// <summary>Gets a value indicating whether a non-empty payload is loaded.</summary>
    public bool HasPayload
    {
        get => _hasPayload;
        private set
        {
            if (SetProperty(ref _hasPayload, value))
            {
                ReplayCommand.NotifyCanExecuteChanged();
                ExportPngCommand.NotifyCanExecuteChanged();
                ExportPrnCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the command toggling between Hex and Text modes.</summary>
    public IRelayCommand ToggleHexModeCommand { get; }

    /// <summary>Gets the command setting Hex (<see langword="true"/>) or Text (<see langword="false"/>) mode.</summary>
    public IRelayCommand<bool> SetModeCommand { get; }

    /// <summary>Gets the replay job command.</summary>
    public IAsyncRelayCommand ReplayCommand { get; }

    /// <summary>Gets the export PNG command.</summary>
    public IAsyncRelayCommand ExportPngCommand { get; }

    /// <summary>Gets the export PRN command.</summary>
    public IAsyncRelayCommand ExportPrnCommand { get; }

    /// <summary>
    /// Loads raw payload bytes for a print job into the inspector.
    /// </summary>
    /// <param name="jobId">Selected job identifier, or <see langword="null"/> to clear.</param>
    /// <param name="rawBytes">Raw payload bytes, or <see langword="null"/> to clear.</param>
    public void LoadPayload(Guid? jobId, byte[]? rawBytes)
    {
        CurrentJobId = jobId;
        _rawBytes = rawBytes is { Length: > 0 } ? [.. rawBytes] : null;
        HasPayload = CurrentJobId.HasValue && _rawBytes is { Length: > 0 };
        RefreshFormattedContent();
    }

    private bool CanExecuteJobAction()
        => HasPayload && CurrentJobId.HasValue;

    private async Task InvokeCallbackAsync(Func<Guid, Task>? callback)
    {
        if (CurrentJobId is Guid jobId && callback is not null)
        {
            await callback(jobId).ConfigureAwait(false);
        }
    }

    private void RefreshFormattedContent()
    {
        if (_rawBytes is not { Length: > 0 } bytes)
        {
            FormattedContent = string.Empty;
            return;
        }

        FormattedContent = IsHexMode
            ? FormatHexDump(bytes)
            : FormatTextDump(bytes, SelectedEncodingName);
    }

    private static string FormatHexDump(byte[] bytes)
    {
        int length = Math.Min(bytes.Length, MaxHexPreviewBytes);
        var sb = new StringBuilder(length * 4);

        for (int offset = 0; offset < length; offset += 16)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{offset:X8}: ");
            int lineCount = Math.Min(16, length - offset);

            for (int i = 0; i < 16; i++)
            {
                if (i == 8)
                {
                    sb.Append(' ');
                }

                if (i < lineCount)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"{bytes[offset + i]:X2} ");
                }
                else
                {
                    sb.Append("   ");
                }
            }

            sb.Append(" | ");
            for (int i = 0; i < lineCount; i++)
            {
                byte b = bytes[offset + i];
                sb.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
            }

            sb.Append(" |");
            if (offset + 16 < length)
            {
                sb.AppendLine();
            }
        }

        if (bytes.Length > MaxHexPreviewBytes)
        {
            sb.AppendLine();
            sb.Append(CultureInfo.InvariantCulture, $"... (已截断，仅显示前 {MaxHexPreviewBytes} / 共 {bytes.Length} 字节)");
        }

        return sb.ToString();
    }

    private static string FormatTextDump(byte[] bytes, string encodingName)
    {
        Encoding encoding = FontFallbackProvider.ResolveEncoding(encodingName);
        int length = Math.Min(bytes.Length, MaxTextPreviewBytes);
        string decoded = encoding.GetString(bytes, 0, length);

        if (bytes.Length > MaxTextPreviewBytes)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{decoded}\n... (已截断，仅显示前 {MaxTextPreviewBytes} / 共 {bytes.Length} 字节)");
        }

        return decoded;
    }
}

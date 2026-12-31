using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// Observable view-model wrapper for a persisted <see cref="PrintJob"/> entry in the history list.
/// </summary>
public sealed class PrintJobItemViewModel : ObservableObject
{
    private PrintJob _job;
    private PrintJobStatus _status;
    private string _statusDisplay = string.Empty;
    private int _pageCount;
    private string? _errorCode;
    private string? _errorMessage;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrintJobItemViewModel"/> class.
    /// </summary>
    /// <param name="job">Underlying print job record.</param>
    public PrintJobItemViewModel(PrintJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _job = job;
        Id = job.Id;
        SequenceNumber = job.SequenceNumber;
        ReceivedAtLocalText = job.ReceivedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        Protocol = job.Protocol;
        ProtocolDisplay = FormatProtocol(job.Protocol);
        PayloadByteLength = job.PayloadByteLength;
        SizeDisplay = FormatByteLength(job.PayloadByteLength);
        ApplySnapshot(job);
    }

    /// <summary>Gets the unique job identifier.</summary>
    public Guid Id { get; }

    /// <summary>Gets the monotonic sequence number.</summary>
    public long SequenceNumber { get; }

    /// <summary>Gets the formatted local reception timestamp.</summary>
    public string ReceivedAtLocalText { get; }

    /// <summary>Gets the detected protocol.</summary>
    public DetectedProtocol Protocol { get; }

    /// <summary>Gets the display label for the detected protocol.</summary>
    public string ProtocolDisplay { get; }

    /// <summary>Gets the immutable raw payload length in bytes.</summary>
    public long PayloadByteLength { get; }

    /// <summary>Gets the formatted payload size string.</summary>
    public string SizeDisplay { get; }

    /// <summary>Gets the underlying <see cref="PrintJob"/> snapshot.</summary>
    public PrintJob Job
    {
        get => _job;
        private set => SetProperty(ref _job, value);
    }

    /// <summary>Gets the current job status.</summary>
    public PrintJobStatus Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>Gets the formatted status display text.</summary>
    public string StatusDisplay
    {
        get => _statusDisplay;
        private set => SetProperty(ref _statusDisplay, value);
    }

    /// <summary>Gets the rendered page count.</summary>
    public int PageCount
    {
        get => _pageCount;
        private set => SetProperty(ref _pageCount, value);
    }

    /// <summary>Gets the optional failure error code.</summary>
    public string? ErrorCode
    {
        get => _errorCode;
        private set => SetProperty(ref _errorCode, value);
    }

    /// <summary>Gets the optional failure diagnostic message.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>
    /// Updates observable properties from a newer <see cref="PrintJob"/> snapshot.
    /// </summary>
    /// <param name="updatedJob">Updated print job snapshot.</param>
    public void Update(PrintJob updatedJob)
    {
        ArgumentNullException.ThrowIfNull(updatedJob);
        ApplySnapshot(updatedJob);
    }

    private void ApplySnapshot(PrintJob snapshot)
    {
        Job = snapshot;
        Status = snapshot.Status;
        StatusDisplay = snapshot.Status switch
        {
            PrintJobStatus.Queued => "排队中",
            PrintJobStatus.Rendering => "渲染中...",
            PrintJobStatus.Succeeded => string.Create(CultureInfo.InvariantCulture, $"已完成 ({snapshot.PageCount}页)"),
            PrintJobStatus.Failed => string.IsNullOrWhiteSpace(snapshot.ErrorCode) ? "失败" : $"失败 ({snapshot.ErrorCode})",
            _ => snapshot.Status.ToString(),
        };
        PageCount = snapshot.PageCount;
        ErrorCode = snapshot.ErrorCode;
        ErrorMessage = snapshot.ErrorMessage;
    }

    private static string FormatProtocol(DetectedProtocol protocol)
        => protocol switch
        {
            DetectedProtocol.PostScript => "PostScript",
            DetectedProtocol.Zpl => "ZPL",
            DetectedProtocol.EscPos => "ESC/POS",
            DetectedProtocol.Cpcl => "CPCL",
            DetectedProtocol.PlainText => "纯文本",
            _ => protocol.ToString(),
        };

    private static string FormatByteLength(long byteLength)
    {
        if (byteLength >= 1_048_576)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{byteLength / 1_048_576.0:0.00} MB");
        }

        if (byteLength >= 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{byteLength / 1024.0:0.0} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{byteLength} B");
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Protocol;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// View model for protocol-adaptive re-render parameter editing and validation.
/// </summary>
public sealed class ReRenderPanelViewModel : ObservableObject
{
    private const int MinPostScriptDpi = 72;
    private const int MaxPostScriptDpi = 600;
    private const double MinZplInchesExclusive = 0.10;
    private const double MaxZplInchesInclusive = 15.00;
    private const int MinCpclWidthDots = 100;

    private DetectedProtocol _protocol = DetectedProtocol.PlainText;
    private bool _hasJob;
    private int _dpi = 203;
    private string _dpiText = "203";
    private int _selectedZplDpmm = 8;
    private string _zplWidthInchesText = string.Empty;
    private string _zplHeightInchesText = string.Empty;
    private int _escPosPaperWidthMm = 80;
    private string _textEncodingName = "GB18030";
    private string _cpclWidthOverrideText = string.Empty;
    private string? _validationError;
    private bool _isValid;
    private bool _isZplVisible;
    private bool _isEscPosVisible;
    private bool _isCpclVisible;
    private bool _isPostScriptVisible;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReRenderPanelViewModel"/> class.
    /// </summary>
    public ReRenderPanelViewModel()
    {
        ReRenderCommand = new AsyncRelayCommand(SubmitAsync, () => HasJob && IsValid);
    }

    /// <summary>Raised when the user submits valid updated <see cref="RenderParameters"/>.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<RenderParameters, Task>? ReRenderRequested;

    /// <summary>Gets the active job protocol.</summary>
    public DetectedProtocol Protocol
    {
        get => _protocol;
        private set
        {
            if (SetProperty(ref _protocol, value))
            {
                OnPropertyChanged(nameof(ProtocolDisplay));
            }
        }
    }

    /// <summary>Gets the localized display label for the active job protocol.</summary>
    public string ProtocolDisplay => _protocol switch
    {
        DetectedProtocol.PostScript => "PostScript",
        DetectedProtocol.Zpl => "ZPL",
        DetectedProtocol.EscPos => "ESC/POS",
        DetectedProtocol.Cpcl => "CPCL",
        DetectedProtocol.PlainText => "纯文本",
        _ => _protocol.ToString(),
    };

    /// <summary>Gets a value indicating whether a job is currently selected.</summary>
    public bool HasJob
    {
        get => _hasJob;
        private set
        {
            if (SetProperty(ref _hasJob, value))
            {
                ReRenderCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the target DPI.</summary>
    public int Dpi
    {
        get => _dpi;
        set => SetProperty(ref _dpi, value);
    }

    /// <summary>Gets or sets the editable DPI text input.</summary>
    public string DpiText
    {
        get => _dpiText;
        set
        {
            if (SetProperty(ref _dpiText, value ?? string.Empty))
            {
                ValidateInputs();
            }
        }
    }

    /// <summary>Gets or sets the selected ZPL density in dpmm.</summary>
    public int SelectedZplDpmm
    {
        get => _selectedZplDpmm;
        set
        {
            if (SetProperty(ref _selectedZplDpmm, value))
            {
                if (Protocol == DetectedProtocol.Zpl)
                {
                    Dpi = MapDpmmToDpi(value);
                }

                ValidateInputs();
            }
        }
    }

    /// <summary>Gets the supported ZPL density choices (dpmm).</summary>
    public IReadOnlyList<int> AvailableZplDpmm { get; } = [6, 8, 12, 24];

    /// <summary>Gets or sets the editable ZPL width in inches.</summary>
    public string ZplWidthInchesText
    {
        get => _zplWidthInchesText;
        set
        {
            if (SetProperty(ref _zplWidthInchesText, value ?? string.Empty))
            {
                ValidateInputs();
            }
        }
    }

    /// <summary>Gets or sets the editable ZPL height in inches.</summary>
    public string ZplHeightInchesText
    {
        get => _zplHeightInchesText;
        set
        {
            if (SetProperty(ref _zplHeightInchesText, value ?? string.Empty))
            {
                ValidateInputs();
            }
        }
    }

    /// <summary>Gets or sets the ESC/POS paper width in millimeters.</summary>
    public int EscPosPaperWidthMm
    {
        get => _escPosPaperWidthMm;
        set => SetProperty(ref _escPosPaperWidthMm, value);
    }

    /// <summary>Gets the supported ESC/POS paper widths in millimeters.</summary>
    public IReadOnlyList<int> AvailablePaperWidths { get; } = [80, 58];

    /// <summary>Gets or sets the text encoding name.</summary>
    public string TextEncodingName
    {
        get => _textEncodingName;
        set => SetProperty(ref _textEncodingName, string.IsNullOrWhiteSpace(value) ? "GB18030" : value);
    }

    /// <summary>Gets the supported text encoding choices.</summary>
    public IReadOnlyList<string> AvailableEncodings { get; } = ["GB18030", "UTF-8"];

    /// <summary>Gets or sets the optional CPCL width override text in dots.</summary>
    public string CpclWidthOverrideText
    {
        get => _cpclWidthOverrideText;
        set
        {
            if (SetProperty(ref _cpclWidthOverrideText, value ?? string.Empty))
            {
                ValidateInputs();
            }
        }
    }

    /// <summary>Gets the inline validation error message, if any.</summary>
    public string? ValidationError
    {
        get => _validationError;
        private set => SetProperty(ref _validationError, value);
    }

    /// <summary>Gets a value indicating whether current inputs are valid.</summary>
    public bool IsValid
    {
        get => _isValid;
        private set
        {
            if (SetProperty(ref _isValid, value))
            {
                ReRenderCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether ZPL options are visible.</summary>
    public bool IsZplVisible
    {
        get => _isZplVisible;
        private set => SetProperty(ref _isZplVisible, value);
    }

    /// <summary>Gets a value indicating whether ESC/POS options are visible.</summary>
    public bool IsEscPosVisible
    {
        get => _isEscPosVisible;
        private set => SetProperty(ref _isEscPosVisible, value);
    }

    /// <summary>Gets a value indicating whether CPCL options are visible.</summary>
    public bool IsCpclVisible
    {
        get => _isCpclVisible;
        private set => SetProperty(ref _isCpclVisible, value);
    }

    /// <summary>Gets a value indicating whether PostScript DPI options are visible.</summary>
    public bool IsPostScriptVisible
    {
        get => _isPostScriptVisible;
        private set => SetProperty(ref _isPostScriptVisible, value);
    }

    /// <summary>Gets the re-render submit command.</summary>
    public IAsyncRelayCommand ReRenderCommand { get; }

    /// <summary>
    /// Populates form state and protocol visibility from a selected <see cref="PrintJob"/>.
    /// </summary>
    /// <param name="job">Selected print job, or <see langword="null"/> to reset.</param>
    /// <param name="rawPayload">Optional raw payload bytes used to pre-populate estimated ZPL physical dimensions.</param>
    public void LoadFromJob(PrintJob? job, byte[]? rawPayload = null)
    {
        if (job is null)
        {
            HasJob = false;
            IsZplVisible = false;
            IsEscPosVisible = false;
            IsCpclVisible = false;
            IsPostScriptVisible = false;
            ValidationError = null;
            IsValid = false;
            return;
        }

        Protocol = job.Protocol;
        IsZplVisible = job.Protocol == DetectedProtocol.Zpl;
        IsEscPosVisible = job.Protocol == DetectedProtocol.EscPos;
        IsCpclVisible = job.Protocol == DetectedProtocol.Cpcl;
        IsPostScriptVisible = job.Protocol == DetectedProtocol.PostScript;

        RenderParameters p = job.RenderParameters;
        Dpi = Math.Clamp(p.Dpi, MinPostScriptDpi, MaxPostScriptDpi);
        _dpiText = Dpi.ToString(CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(DpiText));

        _selectedZplDpmm = MapDpiToDpmm(p.Dpi);
        OnPropertyChanged(nameof(SelectedZplDpmm));

        double? zplWidth = p.ZplWidthInches;
        double? zplHeight = p.ZplHeightInches;
        if (job.Protocol == DetectedProtocol.Zpl
            && rawPayload is { Length: > 0 }
            && (!zplWidth.HasValue || !zplHeight.HasValue))
        {
            ZplDimensions estimated = ZplDimensionEstimator.Estimate(rawPayload, p);
            zplWidth ??= estimated.WidthInches;
            zplHeight ??= estimated.HeightInches;
        }

        _zplWidthInchesText = zplWidth is double w
            ? w.ToString("0.00", CultureInfo.InvariantCulture)
            : string.Empty;
        OnPropertyChanged(nameof(ZplWidthInchesText));

        _zplHeightInchesText = zplHeight is double h
            ? h.ToString("0.00", CultureInfo.InvariantCulture)
            : string.Empty;
        OnPropertyChanged(nameof(ZplHeightInchesText));

        EscPosPaperWidthMm = p.EscPosPaperWidthMm == 58 ? 58 : 80;
        TextEncodingName = string.IsNullOrWhiteSpace(p.TextEncodingName) ? "GB18030" : p.TextEncodingName;

        _cpclWidthOverrideText = p.CpclWidthDotsOverride is int cw
            ? cw.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        OnPropertyChanged(nameof(CpclWidthOverrideText));

        HasJob = true;
        ValidateInputs();
    }

    private void ValidateInputs()
    {
        if (!HasJob)
        {
            ValidationError = null;
            IsValid = false;
            return;
        }

        string? error = Protocol switch
        {
            DetectedProtocol.PostScript => ValidatePostScriptDpi(),
            DetectedProtocol.Zpl => ValidateZplDimensions(),
            DetectedProtocol.Cpcl => ValidateCpclWidth(),
            _ => null,
        };

        ValidationError = error;
        IsValid = error is null;
        ReRenderCommand.NotifyCanExecuteChanged();
    }

    private string? ValidatePostScriptDpi()
    {
        if (!int.TryParse(DpiText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDpi)
            || parsedDpi < MinPostScriptDpi
            || parsedDpi > MaxPostScriptDpi)
        {
            return "PostScript DPI 必须为 72 到 600 之间的整数。";
        }

        Dpi = parsedDpi;
        return null;
    }

    private string? ValidateZplDimensions()
    {
        if (!ValidateOptionalInches(ZplWidthInchesText)
            || !ValidateOptionalInches(ZplHeightInchesText))
        {
            return "ZPL 宽度和高度必须留空（自动）或在 (0.10, 15.00] 英寸范围内。";
        }

        Dpi = MapDpmmToDpi(SelectedZplDpmm);
        return null;
    }

    private static bool ValidateOptionalInches(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && !double.IsNaN(value)
            && !double.IsInfinity(value)
            && value > MinZplInchesExclusive
            && value <= MaxZplInchesInclusive;
    }

    private string? ValidateCpclWidth()
    {
        if (string.IsNullOrWhiteSpace(CpclWidthOverrideText))
        {
            return null;
        }

        if (!int.TryParse(CpclWidthOverrideText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)
            || width < MinCpclWidthDots)
        {
            return "CPCL 宽度覆盖必须留空或为大于等于 100 点的整数。";
        }

        return null;
    }

    private async Task SubmitAsync()
    {
        ValidateInputs();
        if (!HasJob || !IsValid || ReRenderRequested is null)
        {
            return;
        }

        var parameters = new RenderParameters
        {
            Dpi = Protocol == DetectedProtocol.Zpl ? MapDpmmToDpi(SelectedZplDpmm) : Dpi,
            ZplWidthInches = Protocol == DetectedProtocol.Zpl ? ParseOptionalDouble(ZplWidthInchesText) : null,
            ZplHeightInches = Protocol == DetectedProtocol.Zpl ? ParseOptionalDouble(ZplHeightInchesText) : null,
            EscPosPaperWidthMm = EscPosPaperWidthMm,
            TextEncodingName = TextEncodingName,
            CpclWidthDotsOverride = Protocol == DetectedProtocol.Cpcl ? ParseOptionalInt(CpclWidthOverrideText) : null,
        };

        await ReRenderRequested(parameters).ConfigureAwait(false);
    }

    private static double? ParseOptionalDouble(string raw)
        => !string.IsNullOrWhiteSpace(raw)
           && double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : null;

    private static int? ParseOptionalInt(string raw)
        => !string.IsNullOrWhiteSpace(raw)
           && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : null;

    private static int MapDpiToDpmm(int dpi)
        => dpi switch
        {
            <= 175 => 6,
            <= 250 => 8,
            <= 450 => 12,
            _ => 24,
        };

    private static int MapDpmmToDpi(int dpmm)
        => dpmm switch
        {
            6 => 152,
            8 => 203,
            12 => 300,
            24 => 600,
            _ => 203,
        };
}

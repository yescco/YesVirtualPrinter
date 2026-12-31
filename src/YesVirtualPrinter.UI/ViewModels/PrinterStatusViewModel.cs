using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YesVirtualPrinter.Core.Models;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// View model managing listener port controls, Windows printer registration state, and Ghostscript guidance.
/// </summary>
public sealed class PrinterStatusViewModel : ObservableObject
{
    private const string DefaultInstallGuidance =
        "安装 Ghostscript：winget install ArtifexSoftware.GhostScript  |  scoop install ghostscript";

    private bool _isListening;
    private int _boundPort;
    private string _portInputText = "9100";
    private string _listenerStatusText = "已停止";
    private string _toggleListenerButtonText = "启动监听";
    private string? _listenerErrorBanner;
    private PrinterRegistrationState _registrationState = PrinterRegistrationState.Unknown;
    private bool _isPrinterRegistered;
    private string _registrationStatusText = "打印机：状态未知";
    private string _listenerAddressFooterText = "监听地址：已停止";
    private bool _isBusy;
    private bool _canTriggerPrinterAction = true;
    private string? _ghostscriptPath;
    private bool _isGhostscriptAvailable;
    private string _ghostscriptStatusText = "Ghostscript：未找到";
    private string _installGuidanceText = DefaultInstallGuidance;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrinterStatusViewModel"/> class.
    /// </summary>
    public PrinterStatusViewModel()
    {
        ToggleListenerCommand = new AsyncRelayCommand(
            () => RunBusyAsync(InvokeToggleListenerAsync),
            () => !IsBusy && (IsListening || TryGetValidPort(out _)));

        RegisterPrinterCommand = new AsyncRelayCommand(
            () => RunBusyAsync(InvokeRegisterAsync),
            () => !IsBusy && !IsPrinterRegistered);

        UnregisterPrinterCommand = new AsyncRelayCommand(
            () => RunBusyAsync(InvokeUnregisterAsync),
            () => !IsBusy && IsPrinterRegistered);

        SelectGhostscriptPathCommand = new AsyncRelayCommand(
            () => RunBusyAsync(() => InvokeCallbackAsync(SelectGhostscriptRequested)),
            () => !IsBusy);
    }

    /// <summary>Raised when the user requests registering the Windows virtual printer.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Task>? RegisterRequested;

    /// <summary>Raised when the user requests unregistering the Windows virtual printer.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Task>? UnregisterRequested;

    /// <summary>Raised when the user toggles the loopback TCP listener.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Task>? ToggleListenerRequested;

    /// <summary>Raised when the user selects a Ghostscript executable path.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Task>? SelectGhostscriptRequested;

    /// <summary>Gets or sets a value indicating whether the TCP listener is active.</summary>
    public bool IsListening
    {
        get => _isListening;
        set
        {
            if (SetProperty(ref _isListening, value))
            {
                UpdateListenerStatusText();
                ToggleListenerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the bound loopback TCP port.</summary>
    public int BoundPort
    {
        get => _boundPort;
        set
        {
            if (SetProperty(ref _boundPort, value))
            {
                UpdateListenerStatusText();
            }
        }
    }

    /// <summary>Gets or sets the editable TCP port text.</summary>
    public string PortInputText
    {
        get => _portInputText;
        set
        {
            if (SetProperty(ref _portInputText, value ?? string.Empty))
            {
                ToggleListenerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the listener status summary text.</summary>
    public string ListenerStatusText
    {
        get => _listenerStatusText;
        set => SetProperty(ref _listenerStatusText, value);
    }

    /// <summary>Gets or sets the listener toggle button label text.</summary>
    public string ToggleListenerButtonText
    {
        get => _toggleListenerButtonText;
        set => SetProperty(ref _toggleListenerButtonText, value);
    }

    /// <summary>Gets or sets the footer text showing the active loopback listen address.</summary>
    public string ListenerAddressFooterText
    {
        get => _listenerAddressFooterText;
        set => SetProperty(ref _listenerAddressFooterText, value);
    }

    /// <summary>Gets or sets the listener error banner text, if any.</summary>
    public string? ListenerErrorBanner
    {
        get => _listenerErrorBanner;
        set => SetProperty(ref _listenerErrorBanner, value);
    }

    /// <summary>Gets or sets the Windows printer registration state.</summary>
    public PrinterRegistrationState RegistrationState
    {
        get => _registrationState;
        set
        {
            if (SetProperty(ref _registrationState, value))
            {
                UpdateRegistrationDerivedState(value);
            }
        }
    }

    /// <summary>Gets a value indicating whether the Windows virtual printer is currently considered registered.</summary>
    public bool IsPrinterRegistered
    {
        get => _isPrinterRegistered;
        private set
        {
            if (SetProperty(ref _isPrinterRegistered, value))
            {
                OnPropertyChanged(nameof(ShowRegisterPrinterButton));
                OnPropertyChanged(nameof(ShowUnregisterPrinterButton));
                RegisterPrinterCommand.NotifyCanExecuteChanged();
                UnregisterPrinterCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether the register printer button should be visible.</summary>
    public bool ShowRegisterPrinterButton => !IsPrinterRegistered;

    /// <summary>Gets a value indicating whether the unregister printer button should be visible.</summary>
    public bool ShowUnregisterPrinterButton => IsPrinterRegistered;

    /// <summary>Gets or sets the formatted Windows printer registration status text.</summary>
    public string RegistrationStatusText
    {
        get => _registrationStatusText;
        set => SetProperty(ref _registrationStatusText, value);
    }

    /// <summary>Gets or sets a value indicating whether an asynchronous printer operation is in flight.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CanTriggerPrinterAction = !value;
                ToggleListenerCommand.NotifyCanExecuteChanged();
                RegisterPrinterCommand.NotifyCanExecuteChanged();
                UnregisterPrinterCommand.NotifyCanExecuteChanged();
                SelectGhostscriptPathCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether printer register/unregister actions are currently enabled.</summary>
    public bool CanTriggerPrinterAction
    {
        get => _canTriggerPrinterAction;
        private set => SetProperty(ref _canTriggerPrinterAction, value);
    }

    /// <summary>Gets or sets the resolved Ghostscript executable path, if configured or detected.</summary>
    public string? GhostscriptPath
    {
        get => _ghostscriptPath;
        set
        {
            if (SetProperty(ref _ghostscriptPath, value))
            {
                bool available = !string.IsNullOrWhiteSpace(value);
                IsGhostscriptAvailable = available;
                GhostscriptStatusText = available
                    ? string.Create(CultureInfo.InvariantCulture, $"Ghostscript：{value}")
                    : "Ghostscript：未找到";
                InstallGuidanceText = available ? string.Empty : DefaultInstallGuidance;
            }
        }
    }

    /// <summary>Gets a value indicating whether Ghostscript is available.</summary>
    public bool IsGhostscriptAvailable
    {
        get => _isGhostscriptAvailable;
        private set => SetProperty(ref _isGhostscriptAvailable, value);
    }

    /// <summary>Gets or sets the Ghostscript availability status text.</summary>
    public string GhostscriptStatusText
    {
        get => _ghostscriptStatusText;
        set => SetProperty(ref _ghostscriptStatusText, value);
    }

    /// <summary>Gets or sets the Ghostscript installation commands guidance text.</summary>
    public string InstallGuidanceText
    {
        get => _installGuidanceText;
        set => SetProperty(ref _installGuidanceText, value);
    }

    /// <summary>Gets the command toggling the loopback TCP listener.</summary>
    public IAsyncRelayCommand ToggleListenerCommand { get; }

    /// <summary>Gets the command registering the Windows virtual printer.</summary>
    public IAsyncRelayCommand RegisterPrinterCommand { get; }

    /// <summary>Gets the command unregistering the Windows virtual printer.</summary>
    public IAsyncRelayCommand UnregisterPrinterCommand { get; }

    /// <summary>Gets the command selecting a Ghostscript executable path manually.</summary>
    public IAsyncRelayCommand SelectGhostscriptPathCommand { get; }

    /// <summary>
    /// Attempts to parse <see cref="PortInputText"/> as a valid TCP port in the range 1..65535.
    /// </summary>
    /// <param name="port">The parsed TCP port when valid.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public bool TryGetValidPort(out int port)
        => int.TryParse(PortInputText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)
           && port is >= 1 and <= 65535;

    private async Task InvokeToggleListenerAsync()
    {
        if (!IsListening && !TryGetValidPort(out _))
        {
            return;
        }

        await InvokeCallbackAsync(ToggleListenerRequested).ConfigureAwait(false);
    }

    private Task InvokeRegisterAsync()
        => IsPrinterRegistered ? Task.CompletedTask : InvokeCallbackAsync(RegisterRequested);

    private Task InvokeUnregisterAsync()
        => !IsPrinterRegistered ? Task.CompletedTask : InvokeCallbackAsync(UnregisterRequested);

    private static Task InvokeCallbackAsync(Func<Task>? callback)
        => callback is not null ? callback() : Task.CompletedTask;

    private async Task RunBusyAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                IsBusy = false;
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(() => IsBusy = false);
            }
        }
    }

    private void UpdateListenerStatusText()
    {
        ListenerStatusText = IsListening
            ? string.Create(CultureInfo.InvariantCulture, $"监听中 127.0.0.1:{BoundPort}")
            : "已停止";
        ListenerAddressFooterText = IsListening && BoundPort > 0
            ? string.Create(CultureInfo.InvariantCulture, $"监听地址：127.0.0.1:{BoundPort}")
            : "监听地址：已停止";
        ToggleListenerButtonText = IsListening ? "停止监听" : "启动监听";
    }

    private void UpdateRegistrationDerivedState(PrinterRegistrationState state)
    {
        bool nextRegistered = state switch
        {
            PrinterRegistrationState.Registered => true,
            PrinterRegistrationState.NotRegistered
                or PrinterRegistrationState.Unknown
                or PrinterRegistrationState.ProtectedPrintModeBlocked => false,
            _ => _isPrinterRegistered,
        };

        IsPrinterRegistered = nextRegistered;
        RegistrationStatusText = FormatRegistrationStatus(state, nextRegistered);
    }

    private static string FormatRegistrationStatus(PrinterRegistrationState state, bool isRegistered)
        => state switch
        {
            PrinterRegistrationState.Registered => "打印机：已注册 (Raw 9100)",
            PrinterRegistrationState.NotRegistered => "打印机：未注册",
            PrinterRegistrationState.ProtectedPrintModeBlocked => "已被 Windows 受保护打印模式 (WPP) 阻止",
            PrinterRegistrationState.ElevationCancelled => "已取消 UAC 管理员授权",
            PrinterRegistrationState.Error => isRegistered ? "打印机注销失败" : "打印机注册失败",
            _ => "打印机：状态未知",
        };
}

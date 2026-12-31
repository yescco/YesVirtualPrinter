using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Updating;

namespace YesVirtualPrinter.UI.ViewModels;

/// <summary>
/// View model driving footer update controls and the non-blocking update banner.
/// </summary>
public sealed class AppUpdateViewModel : ObservableObject
{
    private string _currentVersionText = "v1.0.0";
    private string? _footerStatusText;
    private bool _isChecking;
    private AppUpdateBannerState _state = AppUpdateBannerState.Hidden;
    private AppUpdateInfo? _availableUpdate;
    private string? _verifiedInstallerPath;
    private Uri _targetReleasePageUri = UpdateUrlPolicy.ReleasesPageUri;
    private string _bannerBadgeText = "新版本";
    private string _bannerHeadlineText = string.Empty;
    private string _releaseNotesText = string.Empty;
    private bool _isReleaseNotesExpanded;
    private bool _isProgressIndeterminate = true;
    private double _downloadProgressPercent;
    private string _progressDetailText = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="AppUpdateViewModel"/> class.
    /// </summary>
    public AppUpdateViewModel()
    {
        CheckForUpdatesCommand = new AsyncRelayCommand(
            () => InvokeAsync(CheckForUpdatesRequested),
            () => !IsChecking && State is not (AppUpdateBannerState.Downloading or AppUpdateBannerState.Installing));

        DownloadUpdateCommand = new AsyncRelayCommand(
            () => AvailableUpdate is { } update ? InvokeDownloadAsync(update) : Task.CompletedTask,
            () => AvailableUpdate is not null && State is AppUpdateBannerState.Available or AppUpdateBannerState.Error);

        CancelDownloadCommand = new RelayCommand(
            () => CancelDownloadRequested?.Invoke(),
            () => State == AppUpdateBannerState.Downloading);

        RestartAndInstallCommand = new AsyncRelayCommand(
            () => !string.IsNullOrWhiteSpace(VerifiedInstallerPath)
                ? InvokeInstallAsync(VerifiedInstallerPath)
                : Task.CompletedTask,
            () => CanRestartAndInstall);

        SkipVersionCommand = new AsyncRelayCommand(
            () => AvailableUpdate is { } update ? InvokeSkipAsync(update) : Task.CompletedTask,
            () => AvailableUpdate is not null && State is AppUpdateBannerState.Available or AppUpdateBannerState.ReadyToInstall);

        DismissBannerCommand = new RelayCommand(HideBanner, () => ShowDismissButton);
        OpenReleasePageCommand = new RelayCommand(() => OpenReleasePageRequested?.Invoke(TargetReleasePageUri));
        ToggleReleaseNotesCommand = new RelayCommand(ToggleReleaseNotes, () => HasReleaseNotes);
    }

    /// <summary>Raised when the user requests a manual update check.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<Task>? CheckForUpdatesRequested;

    /// <summary>Raised when the user requests downloading and verifying an available update.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<AppUpdateInfo, Task>? DownloadUpdateRequested;

    /// <summary>Raised when the user cancels an active update download.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "UI callback contract for MVVM command delegation.")]
    public event Action? CancelDownloadRequested;

    /// <summary>Raised when the user confirms restarting to run the verified MSI installer.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<string, Task>? RestartAndInstallRequested;

    /// <summary>Raised when the user chooses to skip the currently offered release version.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "Async UI callback contract for MVVM command delegation.")]
    public event Func<AppUpdateInfo, Task>? SkipVersionRequested;

    /// <summary>Raised when the user requests opening the GitHub Releases page in a browser.</summary>
    [SuppressMessage("Design", "MA0046:Use EventHandler<TEventArgs>", Justification = "UI callback contract for MVVM command delegation.")]
    public event Action<Uri>? OpenReleasePageRequested;

    /// <summary>Gets or sets the running application display version text.</summary>
    public string CurrentVersionText
    {
        get => _currentVersionText;
        set => SetProperty(ref _currentVersionText, value ?? string.Empty);
    }

    /// <summary>Gets or sets the compact footer status text beside the version indicator.</summary>
    public string? FooterStatusText
    {
        get => _footerStatusText;
        private set
        {
            if (SetProperty(ref _footerStatusText, value))
            {
                OnPropertyChanged(nameof(HasFooterStatus));
            }
        }
    }

    /// <summary>Gets a value indicating whether <see cref="FooterStatusText"/> should be displayed.</summary>
    public bool HasFooterStatus => !string.IsNullOrWhiteSpace(FooterStatusText);

    /// <summary>Gets a value indicating whether an update check is currently in flight.</summary>
    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (SetProperty(ref _isChecking, value))
            {
                CheckForUpdatesCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the current update banner state.</summary>
    public AppUpdateBannerState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                NotifyStateDerivedProperties();
            }
        }
    }

    /// <summary>Gets the currently offered update metadata, if any.</summary>
    public AppUpdateInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set
        {
            if (SetProperty(ref _availableUpdate, value))
            {
                NotifyStateDerivedProperties();
            }
        }
    }

    /// <summary>Gets the local path to the SHA-256 verified MSI installer when ready.</summary>
    public string? VerifiedInstallerPath
    {
        get => _verifiedInstallerPath;
        private set
        {
            if (SetProperty(ref _verifiedInstallerPath, value))
            {
                OnPropertyChanged(nameof(CanRestartAndInstall));
                RestartAndInstallCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the release page URI opened by the browser fallback button.</summary>
    public Uri TargetReleasePageUri
    {
        get => _targetReleasePageUri;
        private set => SetProperty(ref _targetReleasePageUri, value);
    }

    /// <summary>Gets a value indicating whether the update banner is visible.</summary>
    public bool IsBannerVisible => State != AppUpdateBannerState.Hidden;

    /// <summary>Gets a value indicating whether the banner should display error styling.</summary>
    public bool IsErrorState => State == AppUpdateBannerState.Error;

    /// <summary>Gets the short badge label shown at the left of the update banner.</summary>
    public string BannerBadgeText
    {
        get => _bannerBadgeText;
        private set => SetProperty(ref _bannerBadgeText, value);
    }

    /// <summary>Gets the main headline text shown in the update banner.</summary>
    public string BannerHeadlineText
    {
        get => _bannerHeadlineText;
        private set => SetProperty(ref _bannerHeadlineText, value);
    }

    /// <summary>Gets the formatted release notes text.</summary>
    public string ReleaseNotesText
    {
        get => _releaseNotesText;
        private set
        {
            if (SetProperty(ref _releaseNotesText, value))
            {
                OnPropertyChanged(nameof(HasReleaseNotes));
                OnPropertyChanged(nameof(ShowReleaseNotesToggleButton));
                ToggleReleaseNotesCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether release notes text is available.</summary>
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotesText);

    /// <summary>Gets or sets a value indicating whether the release notes drawer is expanded.</summary>
    public bool IsReleaseNotesExpanded
    {
        get => _isReleaseNotesExpanded;
        set
        {
            if (SetProperty(ref _isReleaseNotesExpanded, value))
            {
                OnPropertyChanged(nameof(ToggleReleaseNotesButtonText));
            }
        }
    }

    /// <summary>Gets the label for the release notes expand/collapse toggle button.</summary>
    public string ToggleReleaseNotesButtonText => IsReleaseNotesExpanded ? "收起说明" : "更新说明";

    /// <summary>Gets a value indicating whether the download/install progress bar is visible.</summary>
    public bool IsProgressVisible => State is AppUpdateBannerState.Downloading or AppUpdateBannerState.Installing;

    /// <summary>Gets a value indicating whether the progress bar renders in indeterminate mode.</summary>
    public bool IsProgressIndeterminate
    {
        get => _isProgressIndeterminate;
        private set => SetProperty(ref _isProgressIndeterminate, value);
    }

    /// <summary>Gets the download progress percentage in the range 0..100.</summary>
    public double DownloadProgressPercent
    {
        get => _downloadProgressPercent;
        private set => SetProperty(ref _downloadProgressPercent, value);
    }

    /// <summary>Gets the monospace progress detail text.</summary>
    public string ProgressDetailText
    {
        get => _progressDetailText;
        private set => SetProperty(ref _progressDetailText, value);
    }

    /// <summary>Gets a value indicating whether the download/retry button should be visible.</summary>
    public bool ShowDownloadButton =>
        AvailableUpdate is not null && State is AppUpdateBannerState.Available or AppUpdateBannerState.Error;

    /// <summary>Gets the label for the download button.</summary>
    public string DownloadButtonText => State == AppUpdateBannerState.Error ? "重试下载" : "下载更新";

    /// <summary>Gets a value indicating whether the cancel download button should be visible.</summary>
    public bool ShowCancelDownloadButton => State == AppUpdateBannerState.Downloading;

    /// <summary>Gets a value indicating whether the restart-and-install CTA button should be visible.</summary>
    public bool ShowRestartAndInstallButton => State == AppUpdateBannerState.ReadyToInstall;

    /// <summary>Gets a value indicating whether the skip-version button should be visible.</summary>
    public bool ShowSkipVersionButton =>
        AvailableUpdate is not null && State is AppUpdateBannerState.Available or AppUpdateBannerState.ReadyToInstall;

    /// <summary>Gets a value indicating whether the dismiss button should be visible.</summary>
    public bool ShowDismissButton =>
        State is AppUpdateBannerState.Available or AppUpdateBannerState.ReadyToInstall or AppUpdateBannerState.Error;

    /// <summary>Gets a value indicating whether the release notes toggle button should be visible.</summary>
    public bool ShowReleaseNotesToggleButton => HasReleaseNotes && State != AppUpdateBannerState.Hidden;

    /// <summary>Gets a value indicating whether the restart-and-install command can execute.</summary>
    public bool CanRestartAndInstall =>
        State == AppUpdateBannerState.ReadyToInstall && !string.IsNullOrWhiteSpace(VerifiedInstallerPath);

    /// <summary>Gets the command triggering a manual update check.</summary>
    public IAsyncRelayCommand CheckForUpdatesCommand { get; }

    /// <summary>Gets the command downloading and verifying the offered MSI update.</summary>
    public IAsyncRelayCommand DownloadUpdateCommand { get; }

    /// <summary>Gets the command cancelling the active update download.</summary>
    public IRelayCommand CancelDownloadCommand { get; }

    /// <summary>Gets the command draining active jobs, launching the installer handoff, and exiting.</summary>
    public IAsyncRelayCommand RestartAndInstallCommand { get; }

    /// <summary>Gets the command skipping the currently offered version.</summary>
    public IAsyncRelayCommand SkipVersionCommand { get; }

    /// <summary>Gets the command collapsing the update banner for now.</summary>
    public IRelayCommand DismissBannerCommand { get; }

    /// <summary>Gets the command opening the GitHub Releases page in the system browser.</summary>
    public IRelayCommand OpenReleasePageCommand { get; }

    /// <summary>Gets the command expanding or collapsing release notes.</summary>
    public IRelayCommand ToggleReleaseNotesCommand { get; }

    /// <summary>Updates checking state and footer indicator.</summary>
    /// <param name="isChecking">Whether a check request is active.</param>
    public void SetChecking(bool isChecking)
    {
        IsChecking = isChecking;
        if (isChecking)
        {
            FooterStatusText = "检查中…";
        }
    }

    /// <summary>Updates the compact footer status text.</summary>
    /// <param name="text">Status text, or <see langword="null"/> to clear.</param>
    public void SetFooterStatus(string? text)
    {
        FooterStatusText = text;
    }

    /// <summary>Displays the banner for a newly discovered eligible update.</summary>
    /// <param name="update">Update metadata.</param>
    public void ShowUpdateAvailable(AppUpdateInfo update)
    {
        ArgumentNullException.ThrowIfNull(update);
        AvailableUpdate = update;
        VerifiedInstallerPath = null;
        TargetReleasePageUri = update.ReleasePageUri;
        ReleaseNotesText = update.ReleaseNotes;
        BannerBadgeText = update.IsPrerelease ? "预发布" : "新版本";
        BannerHeadlineText = BuildAvailableHeadline(update);
        ProgressDetailText = string.Empty;
        DownloadProgressPercent = 0;
        IsProgressIndeterminate = true;
        FooterStatusText = $"发现 {update.TagName}";
        State = AppUpdateBannerState.Available;
    }

    /// <summary>Transitions the banner into active download mode.</summary>
    /// <param name="update">Target update metadata.</param>
    public void ShowDownloading(AppUpdateInfo update)
    {
        ArgumentNullException.ThrowIfNull(update);
        AvailableUpdate = update;
        VerifiedInstallerPath = null;
        TargetReleasePageUri = update.ReleasePageUri;
        ReleaseNotesText = update.ReleaseNotes;
        BannerBadgeText = "下载中";
        BannerHeadlineText = $"正在下载 {update.TagName} 安装包…";
        DownloadProgressPercent = 0;
        IsProgressIndeterminate = true;
        ProgressDetailText = "正在获取 SHA256SUMS.txt 校验文件…";
        State = AppUpdateBannerState.Downloading;
    }

    /// <summary>Applies a streamed download or checksum verification progress snapshot.</summary>
    /// <param name="progress">Progress snapshot.</param>
    public void ApplyDownloadProgress(UpdateDownloadProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        switch (progress.Stage)
        {
            case UpdateDownloadStage.DownloadingChecksum:
                IsProgressIndeterminate = true;
                DownloadProgressPercent = 0;
                ProgressDetailText = "正在获取 SHA256SUMS.txt 校验文件…";
                break;

            case UpdateDownloadStage.DownloadingInstaller:
                ApplyInstallerDownloadProgress(progress.BytesReceived, progress.TotalBytes);
                break;

            case UpdateDownloadStage.VerifyingChecksum:
                IsProgressIndeterminate = true;
                DownloadProgressPercent = 100;
                ProgressDetailText = "正在校验 SHA-256 哈希…";
                break;
        }
    }

    /// <summary>Transitions the banner into ready-to-install state after SHA-256 verification succeeds.</summary>
    /// <param name="update">Verified update metadata.</param>
    /// <param name="verifiedInstallerPath">Absolute local path to the verified MSI installer.</param>
    public void ShowReadyToInstall(AppUpdateInfo update, string verifiedInstallerPath)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedInstallerPath);

        AvailableUpdate = update;
        VerifiedInstallerPath = verifiedInstallerPath;
        TargetReleasePageUri = update.ReleasePageUri;
        ReleaseNotesText = update.ReleaseNotes;
        BannerBadgeText = "已就绪";
        BannerHeadlineText = $"{update.TagName} 已下载并通过 SHA-256 校验，点击“重启并安装”完成升级。";
        ProgressDetailText = string.Empty;
        FooterStatusText = $"{update.TagName} 已就绪";
        State = AppUpdateBannerState.ReadyToInstall;
    }

    /// <summary>Transitions the banner into installing/draining state before application shutdown.</summary>
    /// <param name="update">Target update metadata, if available.</param>
    /// <param name="detailText">Status detail displayed beneath the indeterminate progress bar.</param>
    public void ShowInstalling(AppUpdateInfo? update, string detailText)
    {
        if (update is not null)
        {
            AvailableUpdate = update;
            TargetReleasePageUri = update.ReleasePageUri;
        }

        BannerBadgeText = "升级中";
        BannerHeadlineText = update is not null
            ? $"正在准备安装 {update.TagName}…"
            : "正在准备安装更新…";
        IsProgressIndeterminate = true;
        DownloadProgressPercent = 0;
        ProgressDetailText = detailText;
        State = AppUpdateBannerState.Installing;
    }

    /// <summary>Displays an error banner while keeping browser fallback accessible.</summary>
    /// <param name="headline">User-facing failure description.</param>
    /// <param name="releasePageUri">Optional GitHub Releases fallback URI.</param>
    /// <param name="retainedUpdate">Optional update metadata retained so the user can retry download.</param>
    public void ShowError(string headline, Uri? releasePageUri, AppUpdateInfo? retainedUpdate = null)
    {
        AvailableUpdate = retainedUpdate;
        if (retainedUpdate is null)
        {
            VerifiedInstallerPath = null;
            ReleaseNotesText = string.Empty;
            IsReleaseNotesExpanded = false;
        }
        else
        {
            ReleaseNotesText = retainedUpdate.ReleaseNotes;
        }

        TargetReleasePageUri = releasePageUri ?? UpdateUrlPolicy.ReleasesPageUri;
        BannerBadgeText = "更新失败";
        BannerHeadlineText = headline;
        ProgressDetailText = string.Empty;
        FooterStatusText = "检查失败";
        State = AppUpdateBannerState.Error;
    }

    /// <summary>Restores the banner after the user cancels an active download.</summary>
    public void RestoreAfterDownloadCancelled()
    {
        if (AvailableUpdate is { } update)
        {
            ShowUpdateAvailable(update);
            FooterStatusText = "已取消下载";
            return;
        }

        HideBanner();
    }

    /// <summary>Collapses the update banner.</summary>
    public void HideBanner()
    {
        IsReleaseNotesExpanded = false;
        ProgressDetailText = string.Empty;
        State = AppUpdateBannerState.Hidden;
    }

    private void ToggleReleaseNotes()
    {
        if (HasReleaseNotes)
        {
            IsReleaseNotesExpanded = !IsReleaseNotesExpanded;
        }
    }

    private void ApplyInstallerDownloadProgress(long bytesReceived, long? totalBytes)
    {
        if (totalBytes is > 0)
        {
            IsProgressIndeterminate = false;
            double percent = Math.Clamp((double)bytesReceived / totalBytes.Value * 100.0, 0.0, 100.0);
            DownloadProgressPercent = percent;
            ProgressDetailText = string.Create(
                CultureInfo.InvariantCulture,
                $"{FormatMegabytes(bytesReceived)} / {FormatMegabytes(totalBytes.Value)} MB ({percent:0}%)");
            return;
        }

        IsProgressIndeterminate = true;
        DownloadProgressPercent = 0;
        ProgressDetailText = string.Create(CultureInfo.InvariantCulture, $"已下载 {FormatMegabytes(bytesReceived)} MB");
    }

    private static string BuildAvailableHeadline(AppUpdateInfo update)
    {
        string sizeSuffix = update.InstallerSizeBytes is > 0
            ? string.Create(CultureInfo.InvariantCulture, $"（{FormatMegabytes(update.InstallerSizeBytes.Value)} MB）")
            : string.Empty;
        return update.IsPrerelease
            ? $"发现预发布版本 {update.TagName}{sizeSuffix}"
            : $"发现新版本 {update.TagName}{sizeSuffix}";
    }

    private static string FormatMegabytes(long bytes)
        => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_048_576.0:0.0}");

    private void NotifyStateDerivedProperties()
    {
        OnPropertyChanged(nameof(IsBannerVisible));
        OnPropertyChanged(nameof(IsErrorState));
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(ShowDownloadButton));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(ShowCancelDownloadButton));
        OnPropertyChanged(nameof(ShowRestartAndInstallButton));
        OnPropertyChanged(nameof(ShowSkipVersionButton));
        OnPropertyChanged(nameof(ShowDismissButton));
        OnPropertyChanged(nameof(ShowReleaseNotesToggleButton));
        OnPropertyChanged(nameof(CanRestartAndInstall));

        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        DownloadUpdateCommand.NotifyCanExecuteChanged();
        CancelDownloadCommand.NotifyCanExecuteChanged();
        RestartAndInstallCommand.NotifyCanExecuteChanged();
        SkipVersionCommand.NotifyCanExecuteChanged();
        DismissBannerCommand.NotifyCanExecuteChanged();
        ToggleReleaseNotesCommand.NotifyCanExecuteChanged();
    }

    private static Task InvokeAsync(Func<Task>? callback)
        => callback is not null ? callback() : Task.CompletedTask;

    private Task InvokeDownloadAsync(AppUpdateInfo update)
        => DownloadUpdateRequested is { } handler ? handler(update) : Task.CompletedTask;

    private Task InvokeInstallAsync(string installerPath)
        => RestartAndInstallRequested is { } handler ? handler(installerPath) : Task.CompletedTask;

    private Task InvokeSkipAsync(AppUpdateInfo update)
        => SkipVersionRequested is { } handler ? handler(update) : Task.CompletedTask;
}

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using LeLo.Core;
using LeLo.Core.Models;
using LeLo.Core.Services;
using LeLo.Core.Utilities;

namespace LeLo.App.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private bool _isRunning;

    public AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_isRunning && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _isRunning = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute(parameter);
        }
        finally
        {
            _isRunning = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class AssetItemViewModel
{
    public ClassifiedAsset Classified { get; }
    public ReleaseAsset Asset => Classified.Asset;

    public string Name => Asset.Name;
    public string DownloadUrl => Asset.BrowserDownloadUrl;
    public string SizeText => ByteFormatter.FormatSize(Asset.Size);
    public string DownloadsText => $"{ByteFormatter.FormatCount(Asset.DownloadCount)} downloads";
    public string FormatLabel => Classified.FormatLabel;
    public string ArchLabel => Classified.ArchitectureLabel;
    public string PlatformLabel => Classified.PlatformLabel;
    public string KindLabel => Classified.KindLabel;
    public string Note => Classified.ClassificationNote;
    public bool IsCompatible => Classified.IsCompatibleWithHost;
    public bool IsWindows => Classified.Platform == AssetPlatform.Windows;
    public bool IsMetadata => Classified.Kind is AssetKind.ChecksumOrMetadata or AssetKind.Source;
    public bool IsChecksum => Classified.Kind == AssetKind.ChecksumOrMetadata;

    public AssetItemViewModel(ClassifiedAsset classified)
    {
        Classified = classified;
    }
}

public enum FallbackFilter
{
    All,
    WindowsOnly,
    NoMetadata
}

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly GitHubReleaseClient _fetcherClient = new();
    private readonly AutoUpdateService _updateService;
    private readonly SystemProfile _system;
    private CancellationTokenSource? _fetchCts;
    private readonly CancellationTokenSource _updateCts = new();
    private List<AssetItemViewModel> _allFallbackAssets = [];

    private string _repoInput = string.Empty;
    private bool _isFetching;
    private ReleaseInfo? _release;
    private AssetItemViewModel? _primaryInstaller;
    private AssetItemViewModel? _secondaryPortable;
    private string? _recommendationNote;
    private FallbackFilter _activeFilter = FallbackFilter.All;

    private FetchErrorKind _errorKind = FetchErrorKind.None;
    private string _errorTitle = string.Empty;
    private string _errorMessage = string.Empty;
    private string? _errorHint;
    private string? _errorReleasesUrl;

    private string? _postUpdateMessage;
    private string _updateButtonText = "Check for Updates";
    private string _updateButtonToolTip = "Check GitHub for a newer version of LeLo";
    private bool _isUpdateReady;
    private bool _isUpdateBusy;
    private bool _showUpdateStatusBar;
    private string _updateStatusTone = "Info"; // Info, Success, Warning, Error
    private string _updateStatusMessage = string.Empty;

    private string? _toastMessage;
    private bool _isToastVisible;
    private CancellationTokenSource? _toastCts;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? RequestCloseForUpdate;

    public SystemProfile SystemProfile => _system;
    public string AppTitle => AppConstants.AppName;
    public string CurrentTag => _updateService.CurrentTag;
    public string SystemDisplayLabel => _system.DisplayLabel;
    public string InstallModeLabel => _system.InstallModeLabel;
    public string OfficialRepoUrl => AppConstants.OfficialRepoUrl;
    public string OfficialRepoFullName => AppConstants.OfficialRepoFullName;

    public IReadOnlyList<string> ExampleRepos { get; } =
    [
        "ShareX/ShareX",
        "localsend/localsend",
        "rustdesk/rustdesk",
        "obsproject/obs-studio"
    ];

    public ObservableCollection<AssetItemViewModel> FilteredFallbackAssets { get; } = [];

    public ICommand FetchCommand { get; }
    public ICommand QuickFetchCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand DownloadAssetCommand { get; }
    public ICommand OpenUrlCommand { get; }
    public ICommand SetFilterCommand { get; }
    public ICommand UpdateActionCommand { get; }
    public ICommand DismissPostUpdateCommand { get; }
    public ICommand DismissUpdateBarCommand { get; }

    public MainViewModel(string[]? commandLineArgs = null)
    {
        _system = SystemDetector.Detect();
        _updateService = new AutoUpdateService(_system);
        _updateService.StateChanged += OnUpdateStateChanged;

        // Check whether this launch followed an automatic update
        var postUpdate = _updateService.ConsumePostUpdateConfirmation(commandLineArgs);
        if (postUpdate is not null)
        {
            _postUpdateMessage = postUpdate.Message;
        }

        FetchCommand = new AsyncRelayCommand(_ => FetchAsync());
        QuickFetchCommand = new AsyncRelayCommand(async p =>
        {
            if (p is string repo && !string.IsNullOrWhiteSpace(repo))
            {
                RepoInput = repo;
                await FetchAsync();
            }
        });
        ClearSearchCommand = new RelayCommand(_ =>
        {
            RepoInput = string.Empty;
            ClearError();
            Release = null;
        });
        DownloadAssetCommand = new RelayCommand(p =>
        {
            if (p is AssetItemViewModel item)
            {
                OpenInDefaultBrowser(item.DownloadUrl, $"Opened direct download for {item.Name} in your browser.");
            }
            else if (p is string url && !string.IsNullOrWhiteSpace(url))
            {
                OpenInDefaultBrowser(url, "Opened direct download link in your browser.");
            }
        });
        OpenUrlCommand = new RelayCommand(p =>
        {
            if (p is string url && !string.IsNullOrWhiteSpace(url))
            {
                OpenInDefaultBrowser(url);
            }
        });
        SetFilterCommand = new RelayCommand(p =>
        {
            if (p is string name && Enum.TryParse<FallbackFilter>(name, true, out var filter))
            {
                ActiveFilter = filter;
            }
        });
        UpdateActionCommand = new RelayCommand(_ => HandleUpdateButtonClick());
        DismissPostUpdateCommand = new RelayCommand(_ => PostUpdateMessage = null);
        DismissUpdateBarCommand = new RelayCommand(_ => ShowUpdateStatusBar = false);
    }

    public string RepoInput
    {
        get => _repoInput;
        set
        {
            if (SetField(ref _repoInput, value))
            {
                OnPropertyChanged(nameof(HasRepoInput));
            }
        }
    }

    public bool HasRepoInput => !string.IsNullOrWhiteSpace(RepoInput);

    public bool IsFetching
    {
        get => _isFetching;
        private set
        {
            if (SetField(ref _isFetching, value))
            {
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(FetchButtonText));
            }
        }
    }

    public string FetchButtonText => IsFetching ? "Fetching..." : "Fetch Release";

    public ReleaseInfo? Release
    {
        get => _release;
        private set
        {
            if (SetField(ref _release, value))
            {
                OnPropertyChanged(nameof(HasRelease));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(ReleaseRepoFullName));
                OnPropertyChanged(nameof(ReleaseRepoUrl));
                OnPropertyChanged(nameof(ReleaseTag));
                OnPropertyChanged(nameof(ReleaseTitle));
                OnPropertyChanged(nameof(ReleasePublishedText));
                OnPropertyChanged(nameof(ReleaseExactDate));
                OnPropertyChanged(nameof(ReleaseHtmlUrl));
                OnPropertyChanged(nameof(TotalAssetsLabel));
                OnPropertyChanged(nameof(HasDistinctReleaseTitle));
            }
        }
    }

    public bool HasRelease => Release is not null;
    public bool ShowEmptyState => !IsFetching && !HasRelease && !HasError;

    public string ReleaseRepoFullName => Release?.Repo.FullName ?? string.Empty;
    public string ReleaseRepoUrl => Release?.Repo.HtmlUrl ?? string.Empty;
    public string ReleaseTag => Release?.TagName ?? string.Empty;
    public string ReleaseTitle => Release?.DisplayTitle ?? string.Empty;
    public bool HasDistinctReleaseTitle => Release is not null && !string.Equals(Release.DisplayTitle.Trim(), Release.TagName.Trim(), StringComparison.OrdinalIgnoreCase);
    public string ReleasePublishedText => ByteFormatter.FormatRelativeDate(Release?.PublishedAt);
    public string ReleaseExactDate => Release?.PublishedAt?.ToLocalTime().ToString("MMM d, yyyy 'at' h:mm tt") ?? "Unknown date";
    public string ReleaseHtmlUrl => Release?.HtmlUrl ?? string.Empty;
    public string TotalAssetsLabel => Release is null ? string.Empty : $"{Release.Assets.Count} {(Release.Assets.Count == 1 ? "asset" : "assets")}";

    public AssetItemViewModel? PrimaryInstaller
    {
        get => _primaryInstaller;
        private set
        {
            if (SetField(ref _primaryInstaller, value))
            {
                OnPropertyChanged(nameof(HasPrimaryInstaller));
            }
        }
    }

    public bool HasPrimaryInstaller => PrimaryInstaller is not null;

    public AssetItemViewModel? SecondaryPortable
    {
        get => _secondaryPortable;
        private set
        {
            if (SetField(ref _secondaryPortable, value))
            {
                OnPropertyChanged(nameof(HasSecondaryPortable));
            }
        }
    }

    public bool HasSecondaryPortable => SecondaryPortable is not null;

    public string? RecommendationNote
    {
        get => _recommendationNote;
        private set => SetField(ref _recommendationNote, value);
    }

    public int AllFallbackCount => _allFallbackAssets.Count;
    public bool HasAnyFallbackAssets => _allFallbackAssets.Count > 0;
    public bool HasFilteredFallbackAssets => FilteredFallbackAssets.Count > 0;

    public string FallbackHeaderText =>
        _activeFilter == FallbackFilter.All
            ? $"Other Assets ({_allFallbackAssets.Count})"
            : $"Other Assets ({FilteredFallbackAssets.Count} of {_allFallbackAssets.Count})";

    public FallbackFilter ActiveFilter
    {
        get => _activeFilter;
        set
        {
            if (SetField(ref _activeFilter, value))
            {
                ApplyFallbackFilter();
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterWindows));
                OnPropertyChanged(nameof(IsFilterNoMetadata));
            }
        }
    }

    public bool IsFilterAll => ActiveFilter == FallbackFilter.All;
    public bool IsFilterWindows => ActiveFilter == FallbackFilter.WindowsOnly;
    public bool IsFilterNoMetadata => ActiveFilter == FallbackFilter.NoMetadata;

    public bool HasError => _errorKind != FetchErrorKind.None;
    public bool ErrorIsRateLimited => _errorKind == FetchErrorKind.RateLimited;
    public bool ErrorIsOnlyPrereleases => _errorKind == FetchErrorKind.OnlyPrereleases;
    public bool ErrorHasReleasesLink => !string.IsNullOrWhiteSpace(_errorReleasesUrl) &&
                                        _errorKind is FetchErrorKind.OnlyPrereleases or FetchErrorKind.NoReleases;

    public string ErrorTitle
    {
        get => _errorTitle;
        private set => SetField(ref _errorTitle, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetField(ref _errorMessage, value);
    }

    public string? ErrorHint
    {
        get => _errorHint;
        private set => SetField(ref _errorHint, value);
    }

    public string? ErrorReleasesUrl
    {
        get => _errorReleasesUrl;
        private set
        {
            if (SetField(ref _errorReleasesUrl, value))
            {
                OnPropertyChanged(nameof(ErrorHasReleasesLink));
            }
        }
    }

    public string? PostUpdateMessage
    {
        get => _postUpdateMessage;
        private set => SetField(ref _postUpdateMessage, value);
    }

    public string UpdateButtonText
    {
        get => _updateButtonText;
        private set => SetField(ref _updateButtonText, value);
    }

    public string UpdateButtonToolTip
    {
        get => _updateButtonToolTip;
        private set => SetField(ref _updateButtonToolTip, value);
    }

    public bool IsUpdateReady
    {
        get => _isUpdateReady;
        private set => SetField(ref _isUpdateReady, value);
    }

    public bool IsUpdateBusy
    {
        get => _isUpdateBusy;
        private set => SetField(ref _isUpdateBusy, value);
    }

    public bool ShowUpdateStatusBar
    {
        get => _showUpdateStatusBar;
        private set => SetField(ref _showUpdateStatusBar, value);
    }

    public string UpdateStatusTone
    {
        get => _updateStatusTone;
        private set => SetField(ref _updateStatusTone, value);
    }

    public string UpdateStatusMessage
    {
        get => _updateStatusMessage;
        private set => SetField(ref _updateStatusMessage, value);
    }

    public string? ToastMessage
    {
        get => _toastMessage;
        private set => SetField(ref _toastMessage, value);
    }

    public bool IsToastVisible
    {
        get => _isToastVisible;
        private set => SetField(ref _isToastVisible, value);
    }

    /// <summary>
    /// Fires a completely non-blocking background update check against tombytee-lab/LeLo-Lab.
    /// </summary>
    public void StartBackgroundUpdateCheck()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await _updateService.CheckAndAutoDownloadAsync(isBackgroundCheck: true, _updateCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Background update check must never crash or interfere with the main fetcher
            }
        });
    }

    public void TryInstallPendingUpdateOnClose()
    {
        if (_updateService.IsReadyToInstall && !_updateService.HasLaunchedInstaller)
        {
            _updateService.TryLaunchPendingInstall(relaunchAfterInstall: false);
        }
    }

    private void HandleUpdateButtonClick()
    {
        if (_updateService.IsReadyToInstall)
        {
            if (_updateService.TryLaunchPendingInstall(relaunchAfterInstall: true))
            {
                RequestCloseForUpdate?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        if (_isUpdateBusy) return;

        _ = Task.Run(async () =>
        {
            await _updateService.CheckAndAutoDownloadAsync(isBackgroundCheck: false, _updateCts.Token).ConfigureAwait(false);
        });
    }

    private void OnUpdateStateChanged(object? sender, UpdateState state)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => ApplyUpdateState(state));
        }
        else
        {
            ApplyUpdateState(state);
        }
    }

    private void ApplyUpdateState(UpdateState state)
    {
        switch (state.Status)
        {
            case UpdateStatus.Checking:
                IsUpdateBusy = true;
                IsUpdateReady = false;
                UpdateButtonText = "Checking...";
                UpdateButtonToolTip = "Checking GitHub for the latest LeLo release";
                if (!state.IsSilentError)
                {
                    UpdateStatusTone = "Info";
                    UpdateStatusMessage = state.Message;
                    ShowUpdateStatusBar = false;
                }
                break;

            case UpdateStatus.Downloading:
                IsUpdateBusy = true;
                IsUpdateReady = false;
                UpdateButtonText = string.IsNullOrWhiteSpace(state.LatestTag)
                    ? "Downloading..."
                    : $"Downloading {state.LatestTag}...";
                UpdateButtonToolTip = state.Message;
                UpdateStatusTone = "Info";
                UpdateStatusMessage = state.Message;
                ShowUpdateStatusBar = true;
                break;

            case UpdateStatus.ReadyToInstall:
                IsUpdateBusy = false;
                IsUpdateReady = true;
                UpdateButtonText = "Install Update";
                UpdateButtonToolTip = $"Install LeLo {state.LatestTag} now (also installs automatically when you close LeLo)";
                UpdateStatusTone = "Success";
                UpdateStatusMessage = state.Message;
                ShowUpdateStatusBar = true;
                break;

            case UpdateStatus.Installing:
                IsUpdateBusy = true;
                IsUpdateReady = true;
                UpdateButtonText = "Installing...";
                UpdateStatusTone = "Success";
                UpdateStatusMessage = state.Message;
                ShowUpdateStatusBar = true;
                break;

            case UpdateStatus.UpToDate:
                IsUpdateBusy = false;
                IsUpdateReady = false;
                UpdateButtonText = "Check for Updates";
                UpdateButtonToolTip = $"LeLo {state.CurrentTag} is up to date";
                UpdateStatusTone = "Success";
                UpdateStatusMessage = state.Message;
                ShowUpdateStatusBar = true;
                break;

            case UpdateStatus.NoReleaseYet:
                IsUpdateBusy = false;
                IsUpdateReady = false;
                UpdateButtonText = "Check for Updates";
                UpdateButtonToolTip = state.Message;
                UpdateStatusTone = "Warning";
                UpdateStatusMessage = state.Message;
                // Show subtly on manual check or first bootstrap startup
                ShowUpdateStatusBar = !state.IsSilentError;
                break;

            case UpdateStatus.Error:
                IsUpdateBusy = false;
                IsUpdateReady = false;
                UpdateButtonText = "Check for Updates";
                UpdateButtonToolTip = state.Message;
                UpdateStatusTone = "Error";
                UpdateStatusMessage = state.Message;
                ShowUpdateStatusBar = !state.IsSilentError;
                break;

            default:
                IsUpdateBusy = false;
                IsUpdateReady = false;
                UpdateButtonText = "Check for Updates";
                break;
        }
    }

    public async Task FetchAsync()
    {
        if (!RepoUrlParser.TryParse(RepoInput, out var repo, out var validationError) || repo is null)
        {
            Release = null;
            PrimaryInstaller = null;
            SecondaryPortable = null;
            _allFallbackAssets = [];
            FilteredFallbackAssets.Clear();
            SetError(
                FetchErrorKind.InvalidInput,
                "Invalid repository URL or name",
                validationError,
                "Accepted formats: owner/repo or https://github.com/owner/repo",
                null);
            return;
        }

        _fetchCts?.Cancel();
        _fetchCts?.Dispose();
        _fetchCts = new CancellationTokenSource();
        var ct = _fetchCts.Token;

        ClearError();
        IsFetching = true;

        try
        {
            var result = await _fetcherClient.FetchLatestReleaseAsync(repo, ct);
            if (ct.IsCancellationRequested) return;

            if (!result.IsSuccess || result.Release is null)
            {
                Release = null;
                PrimaryInstaller = null;
                SecondaryPortable = null;
                _allFallbackAssets = [];
                FilteredFallbackAssets.Clear();
                OnPropertyChanged(nameof(AllFallbackCount));
                OnPropertyChanged(nameof(HasAnyFallbackAssets));
                OnPropertyChanged(nameof(HasFilteredFallbackAssets));
                OnPropertyChanged(nameof(FallbackHeaderText));

                SetError(
                    result.ErrorKind,
                    result.ErrorTitle,
                    result.ErrorMessage,
                    result.ActionHint,
                    result.Repo?.ReleasesUrl);
                return;
            }

            var prioritized = AssetClassifier.Prioritize(result.Release.Assets, _system);
            PrimaryInstaller = prioritized.PrimaryInstaller is not null
                ? new AssetItemViewModel(prioritized.PrimaryInstaller)
                : null;
            SecondaryPortable = prioritized.SecondaryPortable is not null
                ? new AssetItemViewModel(prioritized.SecondaryPortable)
                : null;
            RecommendationNote = prioritized.RecommendationNote;

            _allFallbackAssets = prioritized.FallbackAssets
                .Select(a => new AssetItemViewModel(a))
                .ToList();

            _activeFilter = FallbackFilter.All;
            OnPropertyChanged(nameof(IsFilterAll));
            OnPropertyChanged(nameof(IsFilterWindows));
            OnPropertyChanged(nameof(IsFilterNoMetadata));
            ApplyFallbackFilter();

            Release = result.Release;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsFetching = false;
            }
        }
    }

    private void ApplyFallbackFilter()
    {
        IEnumerable<AssetItemViewModel> query = _activeFilter switch
        {
            FallbackFilter.WindowsOnly => _allFallbackAssets.Where(a => a.IsWindows),
            FallbackFilter.NoMetadata => _allFallbackAssets.Where(a => !a.IsMetadata),
            _ => _allFallbackAssets
        };

        FilteredFallbackAssets.Clear();
        foreach (var item in query)
        {
            FilteredFallbackAssets.Add(item);
        }

        OnPropertyChanged(nameof(AllFallbackCount));
        OnPropertyChanged(nameof(HasAnyFallbackAssets));
        OnPropertyChanged(nameof(HasFilteredFallbackAssets));
        OnPropertyChanged(nameof(FallbackHeaderText));
    }

    private void SetError(FetchErrorKind kind, string title, string message, string? hint, string? releasesUrl)
    {
        _errorKind = kind;
        ErrorTitle = title;
        ErrorMessage = message;
        ErrorHint = hint;
        ErrorReleasesUrl = releasesUrl;
        RaiseErrorProperties();
    }

    private void ClearError()
    {
        _errorKind = FetchErrorKind.None;
        ErrorTitle = string.Empty;
        ErrorMessage = string.Empty;
        ErrorHint = null;
        ErrorReleasesUrl = null;
        RaiseErrorProperties();
    }

    private void RaiseErrorProperties()
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ErrorIsRateLimited));
        OnPropertyChanged(nameof(ErrorIsOnlyPrereleases));
        OnPropertyChanged(nameof(ErrorHasReleasesLink));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    private void OpenInDefaultBrowser(string url, string? toast = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });

            if (!string.IsNullOrWhiteSpace(toast))
            {
                ShowToast(toast);
            }
        }
        catch (Exception ex)
        {
            ShowToast($"Could not open browser: {ex.Message}");
        }
    }

    private async void ShowToast(string message)
    {
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _toastCts = new CancellationTokenSource();
        var ct = _toastCts.Token;

        ToastMessage = message;
        IsToastVisible = true;

        try
        {
            await Task.Delay(3200, ct);
            if (!ct.IsCancellationRequested)
            {
                IsToastVisible = false;
            }
        }
        catch (TaskCanceledException)
        {
            // Replaced by newer toast
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        _fetchCts?.Cancel();
        _fetchCts?.Dispose();
        _updateCts.Cancel();
        _updateCts.Dispose();
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _updateService.StateChanged -= OnUpdateStateChanged;
        _updateService.Dispose();
        _fetcherClient.Dispose();
    }
}

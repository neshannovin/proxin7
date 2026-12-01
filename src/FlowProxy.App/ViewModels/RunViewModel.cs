using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.App.Services;
using FlowProxy.Core.Data;
using FlowProxy.Core.Events;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Models;
using FlowProxy.Core.Runner;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// ViewModel for the main Run Dashboard with live KPIs, progress bar, and execution controls.
/// </summary>
public sealed partial class RunViewModel : ObservableObject
{
    private readonly Db _db;
    private readonly Orchestrator _orchestrator;
    private readonly EventBus _eventBus;
    private readonly ToastService _toastService;
    private CancellationTokenSource? _runCts;

    [ObservableProperty]
    private FlowTemplate? _selectedFlow;

    [ObservableProperty]
    private int _proxyCount = 10;

    [ObservableProperty]
    private int _concurrency = 6;

    [ObservableProperty]
    private EngineKind _selectedEngine = EngineKind.B;

    [ObservableProperty]
    private double _behaviourIntensity = 1.0;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private int _completedCount;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _succeededCount;

    [ObservableProperty]
    private int _failedCount;

    [ObservableProperty]
    private int _activeWorkers;

    [ObservableProperty]
    private int _readyProxiesCount;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _statusMessage = "سناریو را انتخاب کرده و روی «شروع اجرا» کلیک کنید";

    /// <summary>Available flows.</summary>
    public ObservableCollection<FlowTemplate> Flows { get; } = [];

    /// <summary>Available engines.</summary>
    public IReadOnlyList<EngineKind> AvailableEngines { get; } = Enum.GetValues<EngineKind>();

    /// <summary>Initializes a new <see cref="RunViewModel"/>.</summary>
    public RunViewModel(Db db, Orchestrator orchestrator, EventBus eventBus, ToastService toastService)
    {
        _db = db;
        _orchestrator = orchestrator;
        _eventBus = eventBus;
        _toastService = toastService;

        _eventBus.Subscribe<PoolUpdatedEvent>(ev =>
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (ev.ReadyCount > 0)
                {
                    ReadyProxiesCount = ev.ReadyCount;
                }
            });
        });

        _eventBus.Subscribe<RunProgressEvent>(ev =>
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                CompletedCount = ev.Completed;
                TotalCount = ev.Total;
                SucceededCount = ev.Succeeded;
                FailedCount = ev.Failed;
                ActiveWorkers = ev.ActiveWorkers;
                ProgressPercent = ev.Total > 0 ? (double)ev.Completed / ev.Total * 100.0 : 0;
            });
        });

        _eventBus.Subscribe<RunCompletedEvent>(ev =>
        {
            _toastService.Notify("اجرای جریان پایان یافت", $"موفق: {ev.Succeeded} | ناموفق: {ev.Failed}");
        });

        _eventBus.Subscribe<PoolCollapsedEvent>(ev =>
        {
            _toastService.Notify("هشدار کاهش استخر پروکسی", $"تعداد پروکسی آماده ({ev.ReadyCount}) کمتر از آستانه ({ev.Threshold}) است.");
        });
    }

    /// <summary>Loads available flows and ready proxy count from SQLite.</summary>
    [RelayCommand]
    public async Task LoadFlowsAsync()
    {
        List<FlowTemplate> list = await _db.GetFlowsAsync();
        Flows.Clear();
        foreach (FlowTemplate f in list)
        {
            Flows.Add(f);
        }
        SelectedFlow ??= Flows.FirstOrDefault();

        List<ProxyEntry> ready = await _db.GetProxiesAsync(ProxyState.Ready, 50000);
        ReadyProxiesCount = ready.Count;
    }

    /// <summary>Starts batch execution on a background task.</summary>
    [RelayCommand]
    public async Task StartAsync()
    {
        if (IsRunning || SelectedFlow is null)
        {
            return;
        }

        IsRunning = true;
        IsPaused = false;
        CompletedCount = 0;
        SucceededCount = 0;
        FailedCount = 0;
        ProgressPercent = 0;
        TotalCount = ProxyCount;
        StatusMessage = "در حال اجرا با پروفایل‌های مجزا و رفتار انسانی...";
        _runCts = new CancellationTokenSource();

        try
        {
            RunSession session = await Task.Run(() =>
                _orchestrator.RunBatchAsync(SelectedFlow, ProxyCount, Concurrency, SelectedEngine, BehaviourIntensity, _runCts.Token));
            StatusMessage = $"اجرا پایان یافت ({session.Status}) — موفق: {SucceededCount} | ناموفق: {FailedCount}";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "اجرا توسط کاربر لغو شد.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"خطا: {ex.Message}";
        }
        finally
        {
            IsRunning = false;
            IsPaused = false;
        }
    }

    /// <summary>Toggles pause/resume on the orchestrator.</summary>
    [RelayCommand]
    public void TogglePause()
    {
        if (!IsRunning)
        {
            return;
        }

        if (IsPaused)
        {
            _orchestrator.Resume();
            IsPaused = false;
            StatusMessage = "در حال ادامه اجرا...";
        }
        else
        {
            _orchestrator.Pause();
            IsPaused = true;
            StatusMessage = "متوقف شده (مکث)";
        }
    }

    /// <summary>Cancels the running batch gracefully.</summary>
    [RelayCommand]
    public void Cancel()
    {
        _orchestrator.Resume();
        _runCts?.Cancel();
        StatusMessage = "در حال لغو...";
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using MiBudsController.Core.Protocol;
using MiBudsController.Core.Services;

namespace MiBudsController.ViewModels;

/// <summary>
/// 查找耳机视图模型：使用耳机内置响铃（Config 0x09）查找左耳、右耳或双耳。
/// 响铃 30 秒后自动停止，可手动停止；自动停止失败时每秒重试，断开连接后只重置状态不再发送指令。
/// 真正的“开始响铃”必须先经过界面的听力安全确认。
/// </summary>
public partial class FindEarbudsViewModel : ObservableObject
{
    private readonly EarbudsClient _client;
    private readonly LogService _logs;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private EarbudSide? _ringingSide;
    private int _remainingSeconds;
    private bool _isConnected;
    private bool _starting;
    private bool _stopping;
    private bool _stopRequested;
    private string? _startError;
    private string? _lastStopError;

    /// <summary>创建计时器并订阅连接变化，初始为未连接状态。</summary>
    public FindEarbudsViewModel(EarbudsClient client, LogService logs)
    {
        _client = client;
        _logs = logs;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _isConnected = client.IsConnected;

        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += OnTimerTick;

        _client.Connected += () => _dispatcher.TryEnqueue(OnConnected);
        _client.Disconnected += reason => _dispatcher.TryEnqueue(() => OnDisconnected(reason));
        UpdateState();
    }

    /// <summary>查找状态说明（准备、正在响铃、倒计时、停止中或失败重试）。</summary>
    [ObservableProperty]
    private string _statusText = "连接耳机后可使用查找功能。";

    /// <summary>是否可以开始新的查找响铃。</summary>
    [ObservableProperty]
    private bool _canStartFind;

    /// <summary>是否可以手动停止当前响铃。</summary>
    [ObservableProperty]
    private bool _canStopFind;

    /// <summary>当前是否处于响铃流程中（含正在停止/重试）。</summary>
    [ObservableProperty]
    private bool _isRinging;

    /// <summary>距离自动停止的剩余秒数（0-30）。</summary>
    public int RemainingSeconds => _remainingSeconds;

    /// <summary>获取侧别的中文名称。</summary>
    public static string GetSideLabel(EarbudSide side) => side switch
    {
        EarbudSide.Left => "左耳",
        EarbudSide.Right => "右耳",
        EarbudSide.Both => "双耳",
        _ => side.ToString(),
    };

    /// <summary>
    /// 开始查找指定侧别的耳机。调用方（界面）必须先完成听力安全确认；
    /// 写入成功后才进入响铃倒计时，避免发送失败时误报正在响铃。
    /// </summary>
    public async Task StartFindAsync(EarbudSide side)
    {
        if (!_isConnected || _ringingSide is not null || _starting || _stopping)
        {
            return;
        }

        if (side is not (EarbudSide.Left or EarbudSide.Right or EarbudSide.Both))
        {
            throw new ArgumentException("Find side must be Left, Right or Both.", nameof(side));
        }

        _starting = true;
        _startError = null;
        UpdateState();
        try
        {
            await _client.SetConfigAsync(
                RcspConfigIds.FindDevice,
                EarbudsControlCodec.EncodeFindDevice(ringing: true, side));
            if (!_isConnected)
            {
                return;
            }

            _ringingSide = side;
            _remainingSeconds = EarbudsControlCodec.FindAutoStopSeconds;
            _stopRequested = false;
            _stopping = false;
            _lastStopError = null;
            _timer.Start();
            _logs.AddSystem($"[查找] 开始响铃：{GetSideLabel(side)}，{_remainingSeconds} 秒后自动停止");
        }
        catch (Exception ex)
        {
            if (_isConnected)
            {
                _startError = $"无法开始响铃：{ex.Message}";
                _logs.AddSystem($"[查找] 开始响铃失败：{ex.Message}");
            }
        }
        finally
        {
            _starting = false;
            UpdateState();
        }
    }

    /// <summary>手动停止当前响铃；失败时保持响铃状态并由计时器继续重试。</summary>
    public async Task StopFindAsync()
    {
        if (_ringingSide is null || _stopping)
        {
            return;
        }

        _stopRequested = true;
        await SendStopAsync();
    }

    private void OnConnected()
    {
        _isConnected = true;
        UpdateState();
    }

    private void OnDisconnected(string reason)
    {
        bool wasRinging = _ringingSide is not null;
        _isConnected = false;
        ResetRingingState();
        _starting = false;
        _startError = null;
        if (wasRinging)
        {
            _logs.AddSystem("[查找] 连接已断开，已取消倒计时并重置查找状态");
        }

        UpdateState();
    }

    private void OnTimerTick(object? sender, object e)
    {
        if (_ringingSide is null)
        {
            _timer.Stop();
            return;
        }

        if (_stopping)
        {
            return;
        }

        if (_stopRequested)
        {
            _ = SendStopAsync();
            return;
        }

        if (_remainingSeconds > 0)
        {
            _remainingSeconds--;
        }

        if (_remainingSeconds <= 0)
        {
            _stopRequested = true;
            _ = SendStopAsync();
            return;
        }

        UpdateState();
    }

    private async Task SendStopAsync()
    {
        EarbudSide? side = _ringingSide;
        if (side is null || _stopping)
        {
            return;
        }

        _stopping = true;
        UpdateState();
        bool stopped = false;
        try
        {
            if (_isConnected)
            {
                await _client.SetConfigAsync(
                    RcspConfigIds.FindDevice,
                    EarbudsControlCodec.EncodeFindDevice(ringing: false, side.Value));
                stopped = true;
                _logs.AddSystem($"[查找] 停止响铃：{GetSideLabel(side.Value)}");
            }
        }
        catch (Exception ex)
        {
            _lastStopError = ex.Message;
            _logs.AddSystem($"[查找] 停止响铃失败：{ex.Message}");
        }
        finally
        {
            _stopping = false;
            if (stopped || !_isConnected)
            {
                ResetRingingState();
            }
            else if (_ringingSide == side)
            {
                // 自动停止指令没有送达：保持响铃状态，下一 tick 继续尝试静音。
                _stopRequested = true;
                if (!_timer.IsRunning)
                {
                    _timer.Start();
                }
            }

            UpdateState();
        }
    }

    private void ResetRingingState()
    {
        _timer.Stop();
        _ringingSide = null;
        _remainingSeconds = 0;
        _stopRequested = false;
        _stopping = false;
        _lastStopError = null;
    }

    private void UpdateState()
    {
        bool ringing = _ringingSide is not null;
        IsRinging = ringing;
        OnPropertyChanged(nameof(RemainingSeconds));
        CanStartFind = _isConnected && !_starting && !ringing;
        CanStopFind = ringing && !_stopping && _isConnected;

        if (!_isConnected)
        {
            StatusText = "连接耳机后可使用查找功能。";
        }
        else if (_starting)
        {
            StatusText = "正在发送查找指令…";
        }
        else if (!ringing)
        {
            StatusText = _startError ?? "选择要响铃的耳机；响铃前需确认听力安全。";
        }
        else if (_stopping)
        {
            StatusText = "正在停止响铃…";
        }
        else if (_lastStopError is not null)
        {
            StatusText = $"停止响铃失败，正在自动重试：{_lastStopError}";
        }
        else if (_stopRequested)
        {
            StatusText = "正在停止响铃…";
        }
        else
        {
            StatusText = $"正在响铃：{GetSideLabel(_ringingSide!.Value)} · {_remainingSeconds} 秒后自动停止";
        }
    }
}

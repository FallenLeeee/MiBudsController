using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using MiBudsController.Core.Protocol;
using MiBudsController.Core.Services;

namespace MiBudsController.ViewModels;

/// <summary>
/// 触控手势设置视图模型：读取并编辑左右耳单击、双击、三击、长按、滑动动作（Config 0x02），
/// 以及长按降噪循环所包含的模式（Config 0x0A）。
/// </summary>
public partial class GestureViewModel : ObservableObject
{
    private static readonly GestureType[] DisplayOrder =
    {
        GestureType.SingleTap,
        GestureType.DoubleTap,
        GestureType.TripleTap,
        GestureType.LongPress,
        GestureType.Swipe,
    };

    private readonly EarbudsClient _client;
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<byte, GestureAssignment> _assignments = new();
    private bool _syncing;
    private bool _isConnected;
    private bool _gestureConfigReceived;
    private bool _gesturesSupported;
    private bool _gestureWriteInProgress;
    private string? _gestureError;
    private bool _noiseCycleReceived;
    private bool _noiseCycleSupported;
    private bool _noiseWriteInProgress;
    private string? _noiseCycleError;
    private (byte Left, byte Right) _noiseCycleMasks;

    /// <summary>订阅连接与配置变化事件，并建立固定的五种手势编辑行。</summary>
    public GestureViewModel(EarbudsClient client)
    {
        _client = client;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _isConnected = client.IsConnected;

        foreach (GestureType type in DisplayOrder)
        {
            IReadOnlyList<GestureActionOption> options = EarbudsControlCodec.GetSupportedActions(type)
                .Select(action => new GestureActionOption(action, ActionLabel(action)))
                .ToArray();
            var row = new GestureRowViewModel(type, GestureLabel(type), options);
            row.PropertyChanged += OnRowPropertyChanged;
            Rows.Add(row);
        }

        _client.Connected += () => _dispatcher.TryEnqueue(OnConnected);
        _client.Disconnected += _ => _dispatcher.TryEnqueue(OnDisconnected);
        _client.ConfigChanged += (id, values) => _dispatcher.TryEnqueue(() => ApplyConfig(id, values));
        UpdateControlState();
    }

    /// <summary>五种触控手势的编辑行，顺序与手机端一致。</summary>
    public ObservableCollection<GestureRowViewModel> Rows { get; } = new();

    /// <summary>触控动作下拉框是否可编辑。</summary>
    [ObservableProperty]
    private bool _canEditGestures;

    /// <summary>长按降噪循环复选框是否可编辑。</summary>
    [ObservableProperty]
    private bool _canEditNoiseCycle;

    /// <summary>触控动作配置的读取/写入状态提示。</summary>
    [ObservableProperty]
    private string _gestureStatusText = "连接耳机后可自定义触控手势。";

    /// <summary>长按降噪循环配置的读取/写入状态提示。</summary>
    [ObservableProperty]
    private string _noiseCycleStatusText = "连接耳机后可设置长按降噪循环。";

    /// <summary>左耳长按循环是否包含“关闭”。</summary>
    [ObservableProperty]
    private bool _leftOffInCycle;

    /// <summary>左耳长按循环是否包含“降噪”。</summary>
    [ObservableProperty]
    private bool _leftNoiseCancellingInCycle;

    /// <summary>左耳长按循环是否包含“通透”。</summary>
    [ObservableProperty]
    private bool _leftTransparencyInCycle;

    /// <summary>右耳长按循环是否包含“关闭”。</summary>
    [ObservableProperty]
    private bool _rightOffInCycle;

    /// <summary>右耳长按循环是否包含“降噪”。</summary>
    [ObservableProperty]
    private bool _rightNoiseCancellingInCycle;

    /// <summary>右耳长按循环是否包含“通透”。</summary>
    [ObservableProperty]
    private bool _rightTransparencyInCycle;

    private static string GestureLabel(GestureType type) => type switch
    {
        GestureType.SingleTap => "单击",
        GestureType.DoubleTap => "双击",
        GestureType.TripleTap => "三击",
        GestureType.LongPress => "长按",
        GestureType.Swipe => "滑动",
        _ => type.ToString(),
    };

    private static string ActionLabel(GestureAction action) => action switch
    {
        GestureAction.NoAction => "无动作",
        GestureAction.PlayPause => "播放/暂停",
        GestureAction.PreviousTrack => "上一曲",
        GestureAction.NextTrack => "下一曲",
        GestureAction.VolumeUp => "音量加",
        GestureAction.VolumeDown => "音量减",
        GestureAction.NoiseControlCycle => "降噪模式循环",
        GestureAction.VolumeControl => "调节音量",
        _ => action.ToString(),
    };

    private static GestureActionOption? FindOption(GestureRowViewModel row, byte value) =>
        row.Options.FirstOrDefault(option => (byte)option.Value == value);

    private static string NoticeFor(byte value) => value == EarbudsControlCodec.LeaveUnchanged
        ? "当前未设置动作，请选择新动作"
        : "当前动作不受支持，请重新选择";

    /// <summary>左耳手势变更后写入单侧三字节映射。</summary>
    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || sender is not GestureRowViewModel row || !CanEditGestures)
        {
            return;
        }

        if (e.PropertyName == nameof(GestureRowViewModel.LeftAction))
        {
            _ = ChangeGestureAsync(row, EarbudSide.Left, row.LeftAction);
        }
        else if (e.PropertyName == nameof(GestureRowViewModel.RightAction))
        {
            _ = ChangeGestureAsync(row, EarbudSide.Right, row.RightAction);
        }
    }

    /// <summary>写入一条手势映射；成功后更新本地已知状态，失败则恢复该行。</summary>
    private async Task ChangeGestureAsync(GestureRowViewModel row, EarbudSide side, GestureActionOption? option)
    {
        if (option is null)
        {
            return;
        }

        _gestureWriteInProgress = true;
        _gestureError = null;
        UpdateControlState();
        try
        {
            await _client.SetConfigAsync(
                RcspConfigIds.Gestures,
                EarbudsControlCodec.EncodeGestureAssignment(row.Type, side, option.Value));

            GestureAssignment current = _assignments.TryGetValue((byte)row.Type, out GestureAssignment known)
                ? known
                : new GestureAssignment(EarbudsControlCodec.LeaveUnchanged, EarbudsControlCodec.LeaveUnchanged);
            _assignments[(byte)row.Type] = side == EarbudSide.Left
                ? current with { Left = (byte)option.Value }
                : current with { Right = (byte)option.Value };

            _syncing = true;
            if (side == EarbudSide.Left)
            {
                row.LeftNotice = string.Empty;
            }
            else
            {
                row.RightNotice = string.Empty;
            }

            _syncing = false;
        }
        catch (Exception ex)
        {
            if (_isConnected)
            {
                _gestureError = $"写入失败：{ex.Message}";
            }

            RestoreRowFromAssignments(row);
        }
        finally
        {
            _gestureWriteInProgress = false;
            UpdateControlState();
        }
    }

    /// <summary>处理左耳循环模式复选框变化。</summary>
    partial void OnLeftOffInCycleChanged(bool value) => OnNoiseCycleFlagChanged(EarbudSide.Left);

    /// <summary>处理左耳循环模式复选框变化。</summary>
    partial void OnLeftNoiseCancellingInCycleChanged(bool value) => OnNoiseCycleFlagChanged(EarbudSide.Left);

    /// <summary>处理左耳循环模式复选框变化。</summary>
    partial void OnLeftTransparencyInCycleChanged(bool value) => OnNoiseCycleFlagChanged(EarbudSide.Left);

    /// <summary>处理右耳循环模式复选框变化。</summary>
    partial void OnRightOffInCycleChanged(bool value) => OnNoiseCycleFlagChanged(EarbudSide.Right);

    /// <summary>处理右耳循环模式复选框变化。</summary>
    partial void OnRightNoiseCancellingInCycleChanged(bool value) => OnNoiseCycleFlagChanged(EarbudSide.Right);

    /// <summary>处理右耳循环模式复选框变化。</summary>
    partial void OnRightTransparencyInCycleChanged(bool value) => OnNoiseCycleFlagChanged(EarbudSide.Right);

    /// <summary>
    /// 单侧至少保留两种模式：若取消勾选后不足两种，立即恢复原选择并提示，
    /// 否则写入该侧位图（另一侧为 0xFF 保持不变）。
    /// </summary>
    private void OnNoiseCycleFlagChanged(EarbudSide side)
    {
        if (_syncing)
        {
            return;
        }

        if (!CanEditNoiseCycle)
        {
            RestoreCycleCheckboxes();
            return;
        }

        NoiseCycleModes mask = ReadSelectedModes(side);
        if (!EarbudsControlCodec.IsValidNoiseCycleMask(mask))
        {
            RestoreCycleCheckboxes();
            _noiseCycleError = "每侧至少保留两种降噪模式；请先勾选另一种，再取消当前项。";
            UpdateControlState();
            return;
        }

        _noiseCycleError = null;
        _noiseWriteInProgress = true;
        UpdateControlState();
        _ = WriteNoiseCycleAsync(side, mask);
    }

    /// <summary>发送单侧长按循环配置，成功后记录，失败则恢复复选框。</summary>
    private async Task WriteNoiseCycleAsync(EarbudSide side, NoiseCycleModes mask)
    {
        try
        {
            await _client.SetConfigAsync(RcspConfigIds.NoiseCycle, EarbudsControlCodec.EncodeNoiseCycle(side, mask));
            _noiseCycleMasks = side == EarbudSide.Left
                ? ((byte)mask, _noiseCycleMasks.Right)
                : (_noiseCycleMasks.Left, (byte)mask);
        }
        catch (Exception ex)
        {
            if (_isConnected)
            {
                _noiseCycleError = $"写入失败：{ex.Message}";
            }

            RestoreCycleCheckboxes();
        }
        finally
        {
            _noiseWriteInProgress = false;
            UpdateControlState();
        }
    }

    /// <summary>读取界面勾选状态并组合为指定侧的位图。</summary>
    private NoiseCycleModes ReadSelectedModes(EarbudSide side)
    {
        bool off = side == EarbudSide.Left ? LeftOffInCycle : RightOffInCycle;
        bool anc = side == EarbudSide.Left ? LeftNoiseCancellingInCycle : RightNoiseCancellingInCycle;
        bool transparency = side == EarbudSide.Left ? LeftTransparencyInCycle : RightTransparencyInCycle;
        return (off ? NoiseCycleModes.Off : NoiseCycleModes.None)
            | (anc ? NoiseCycleModes.NoiseCancelling : NoiseCycleModes.None)
            | (transparency ? NoiseCycleModes.Transparency : NoiseCycleModes.None);
    }

    /// <summary>把已记录的两侧位图同步到六个复选框，期间抑制回写。</summary>
    private void ApplyMasksToCheckboxes()
    {
        _syncing = true;
        LeftOffInCycle = (_noiseCycleMasks.Left & (byte)NoiseCycleModes.Off) != 0;
        LeftNoiseCancellingInCycle = (_noiseCycleMasks.Left & (byte)NoiseCycleModes.NoiseCancelling) != 0;
        LeftTransparencyInCycle = (_noiseCycleMasks.Left & (byte)NoiseCycleModes.Transparency) != 0;
        RightOffInCycle = (_noiseCycleMasks.Right & (byte)NoiseCycleModes.Off) != 0;
        RightNoiseCancellingInCycle = (_noiseCycleMasks.Right & (byte)NoiseCycleModes.NoiseCancelling) != 0;
        RightTransparencyInCycle = (_noiseCycleMasks.Right & (byte)NoiseCycleModes.Transparency) != 0;
        _syncing = false;
    }

    /// <summary>放弃未通过校验的勾选，恢复为耳机侧最近确认的值。</summary>
    private void RestoreCycleCheckboxes() => ApplyMasksToCheckboxes();

    /// <summary>按已确认的配置刷新全部手势行的选中项、提示与可用状态。</summary>
    private void ApplyAssignmentsToRows()
    {
        _syncing = true;
        foreach (GestureRowViewModel row in Rows)
        {
            bool hasValue = _assignments.TryGetValue((byte)row.Type, out GestureAssignment pair);
            row.LeftAction = hasValue ? FindOption(row, pair.Left) : null;
            row.RightAction = hasValue ? FindOption(row, pair.Right) : null;
            row.LeftNotice = hasValue && row.LeftAction is null ? NoticeFor(pair.Left) : string.Empty;
            row.RightNotice = hasValue && row.RightAction is null ? NoticeFor(pair.Right) : string.Empty;
        }

        _syncing = false;
    }

    /// <summary>写入手势失败时，仅恢复出错行到最近确认的映射。</summary>
    private void RestoreRowFromAssignments(GestureRowViewModel row)
    {
        _syncing = true;
        bool hasValue = _assignments.TryGetValue((byte)row.Type, out GestureAssignment pair);
        row.LeftAction = hasValue ? FindOption(row, pair.Left) : null;
        row.RightAction = hasValue ? FindOption(row, pair.Right) : null;
        row.LeftNotice = hasValue && row.LeftAction is null ? NoticeFor(pair.Left) : string.Empty;
        row.RightNotice = hasValue && row.RightAction is null ? NoticeFor(pair.Right) : string.Empty;
        _syncing = false;
    }

    /// <summary>连接后清空上一会话的状态，等待本轮 0x02 / 0x0A 回读。</summary>
    private void OnConnected()
    {
        _isConnected = true;
        ResetState();
        UpdateControlState();
    }

    /// <summary>断开后取消可编辑状态并清空旧设备配置，不向已断开的耳机发送指令。</summary>
    private void OnDisconnected()
    {
        _isConnected = false;
        ResetState();
        UpdateControlState();
    }

    private void ResetState()
    {
        _gestureConfigReceived = false;
        _gesturesSupported = false;
        _gestureWriteInProgress = false;
        _gestureError = null;
        _assignments.Clear();
        ApplyAssignmentsToRows();

        _noiseCycleReceived = false;
        _noiseCycleSupported = false;
        _noiseWriteInProgress = false;
        _noiseCycleError = null;
        _noiseCycleMasks = default;
        ApplyMasksToCheckboxes();
    }

    /// <summary>统一刷新可用状态与提示文案。</summary>
    private void UpdateControlState()
    {
        bool canEditGestures = _isConnected && _gesturesSupported && !_gestureWriteInProgress;
        CanEditGestures = canEditGestures;
        foreach (GestureRowViewModel row in Rows)
        {
            row.IsEnabled = canEditGestures;
        }

        GestureStatusText = !_isConnected
            ? "连接耳机后可自定义触控手势。"
            : _gestureError
                ?? (!_gestureConfigReceived
                    ? "正在读取当前触控配置…"
                    : !_gesturesSupported
                        ? "当前设备未提供可识别的触控配置，暂不支持自定义。"
                        : "修改后会立即写入耳机，另一侧保持不变。");

        CanEditNoiseCycle = _isConnected && _noiseCycleSupported && !_noiseWriteInProgress;
        NoiseCycleStatusText = !_isConnected
            ? "连接耳机后可设置长按降噪循环。"
            : _noiseCycleError
                ?? (!_noiseCycleReceived
                    ? "正在读取长按降噪配置…"
                    : !_noiseCycleSupported
                        ? "当前设备未提供可识别的长按降噪配置，暂不支持自定义。"
                        : "每侧至少保留两种模式，长按时会按所选模式循环切换。");
    }

    /// <summary>分发回读/通知配置：只处理触控映射与长按循环。</summary>
    private void ApplyConfig(byte id, byte[] values)
    {
        if (!_isConnected)
        {
            return;
        }

        if (id == RcspConfigIds.Gestures)
        {
            _gestureConfigReceived = true;
            try
            {
                IReadOnlyDictionary<byte, GestureAssignment> parsed = EarbudsControlCodec.ParseGestureAssignments(values);
                _gesturesSupported = true;
                _gestureError = null;
                _assignments.Clear();
                foreach ((byte gestureType, GestureAssignment assignment) in parsed)
                {
                    _assignments[gestureType] = assignment;
                }
            }
            catch (FormatException)
            {
                _gesturesSupported = false;
                _assignments.Clear();
            }

            ApplyAssignmentsToRows();
            UpdateControlState();
        }
        else if (id == RcspConfigIds.NoiseCycle)
        {
            _noiseCycleReceived = true;
            try
            {
                _noiseCycleMasks = EarbudsControlCodec.ParseNoiseCycle(values);
                bool masksValid = EarbudsControlCodec.IsValidNoiseCycleMask((NoiseCycleModes)_noiseCycleMasks.Left)
                    && EarbudsControlCodec.IsValidNoiseCycleMask((NoiseCycleModes)_noiseCycleMasks.Right);
                _noiseCycleSupported = masksValid;
                _noiseCycleError = null;
                if (!masksValid)
                {
                    _noiseCycleMasks = default;
                }
            }
            catch (FormatException)
            {
                _noiseCycleSupported = false;
                _noiseCycleMasks = default;
            }

            ApplyMasksToCheckboxes();
            UpdateControlState();
        }
    }
}

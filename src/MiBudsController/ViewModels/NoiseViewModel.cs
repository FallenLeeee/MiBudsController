using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using MiBudsController.Core.Models;
using MiBudsController.Core.Protocol;
using MiBudsController.Core.Services;

namespace MiBudsController.ViewModels;

/// <summary>
/// 降噪/通透设置视图模型：承载三种模式、Redmi Buds 8 Pro 手动降噪档位、
/// 通透预设与自适应降噪，负责把界面选择写入耳机并把回读状态同步回界面。
/// </summary>
public partial class NoiseViewModel : ObservableObject
{
    private readonly EarbudsClient _client;
    private readonly DispatcherQueue _dispatcher;
    private CancellationTokenSource? _levelDebounce;
    private bool _syncing;
    private bool _isConnected;
    private bool _deviceInfoKnown;
    private bool _deviceSupportsManualAnc;
    private bool _ancLevelConfigValid;

    /// <summary>订阅模式、配置、设备能力与连接变化事件，回调统一切回 UI 线程。</summary>
    public NoiseViewModel(EarbudsClient client)
    {
        _client = client;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _isConnected = client.IsConnected;
        _client.AncModeChanged += mode => _dispatcher.TryEnqueue(() => ApplyAncMode(mode));
        _client.ConfigChanged += (id, values) => _dispatcher.TryEnqueue(() => ApplyConfig(id, values));
        _client.SnapshotUpdated += snapshot => _dispatcher.TryEnqueue(() => ApplySnapshot(snapshot));
        _client.Connected += () => _dispatcher.TryEnqueue(OnConnected);
        _client.Disconnected += _ => _dispatcher.TryEnqueue(OnDisconnected);
    }

    /// <summary>降噪模式选项：通透、降噪、关闭。</summary>
    public IReadOnlyList<EnumOption> NoiseModes { get; } = new[]
    {
        new EnumOption(0, "通透"),
        new EnumOption(1, "降噪"),
        new EnumOption(2, "关闭"),
    };

    // 显示顺序与手机端一致；协议值显式给出（0 标准、2 环境增强、1 人声增强）。
    public IReadOnlyList<EnumOption> TransparencyPresets { get; } = new[]
    {
        new EnumOption(0, "标准"),
        new EnumOption(2, "环境增强"),
        new EnumOption(1, "人声增强"),
    };

    /// <summary>当前选中的降噪模式。</summary>
    [ObservableProperty]
    private EnumOption _selectedNoiseMode = new(2, "关闭");

    /// <summary>当前记住的手动降噪档位（线值 0-19，界面显示 1-20）。</summary>
    [ObservableProperty]
    private int _ancLevel = 10;

    /// <summary>降噪档位显示文字。</summary>
    public string AncLevelText => $"{AncLevel + 1} / {EarbudsControlCodec.ManualAncLevelCount}";

    /// <summary>降噪档位不可用或可拖动时的说明文字。</summary>
    public string AncLevelHint
    {
        get
        {
            if (!IsConnected)
            {
                return "连接耳机后可用";
            }

            if (!_deviceInfoKnown)
            {
                return "正在读取设备能力…";
            }

            if (!_deviceSupportsManualAnc)
            {
                return "当前设备不支持手动降噪档位";
            }

            if (!_ancLevelConfigValid)
            {
                return "未获取到可用的手动降噪档位";
            }

            if (!IsAncMode)
            {
                return "仅在降噪模式下可调";
            }

            if (AdaptiveAncEnabled)
            {
                return "已开启自适应降噪，关闭后可手动调节强度";
            }

            return "拖动调节降噪强度（1–20，由轻到深）";
        }
    }

    /// <summary>当前选中的通透预设。</summary>
    [ObservableProperty]
    private EnumOption _selectedTransparencyPreset = new(0, "标准");

    /// <summary>自适应降噪开关（对应协议 Config 0x25）。</summary>
    [ObservableProperty]
    private bool _adaptiveAncEnabled;

    // UI 值为 0=通透、1=降噪、2=关闭（与 NoiseModes 一致，勿与协议枚举混淆）。
    /// <summary>当前是否为降噪模式。</summary>
    public bool IsAncMode => SelectedNoiseMode.Value == 1;

    /// <summary>当前是否为通透模式。</summary>
    public bool IsTransparencyMode => SelectedNoiseMode.Value == 0;

    /// <summary>当前是否为关闭模式。</summary>
    public bool IsOffMode => SelectedNoiseMode.Value == 2;

    /// <summary>当前设备是否支持手动降噪档位。</summary>
    public bool IsAncLevelSupported => _deviceSupportsManualAnc && _ancLevelConfigValid;

    /// <summary>自适应降噪与手动档位互斥；仅降噪模式下可写入自适应开关。</summary>
    public bool IsAdaptiveAncToggleEnabled => IsConnected && IsAncMode;

    /// <summary>手动档位仅在已连接、降噪模式、受支持机型且未开启自适应时可调。</summary>
    public bool IsAncLevelEnabled => IsConnected && IsAncMode && IsAncLevelSupported && !AdaptiveAncEnabled;

    /// <summary>通透预设仅在通透模式下可选。</summary>
    public bool IsTransparencyPresetsEnabled => IsTransparencyMode;

    /// <summary>是否显示降噪分支（手动档位 + 自适应降噪）。</summary>
    public bool ShowAncBranch => IsAncMode;

    /// <summary>是否显示通透分支（预设选择）。</summary>
    public bool ShowTransparencyBranch => IsTransparencyMode;

    /// <summary>是否显示“关闭”模式说明。</summary>
    public bool ShowOffHint => IsOffMode;

    /// <summary>当前是否已连接（界面绑定使用）。</summary>
    public bool IsConnected => _isConnected;

    /// <summary>降噪模式变化时刷新分支可见性，并写入协议 SetAnc。</summary>
    partial void OnSelectedNoiseModeChanged(EnumOption value)
    {
        NotifyBranches();
        if (_syncing || !_client.IsConnected)
        {
            return;
        }

        if (value.Value != 1)
        {
            _levelDebounce?.Cancel();
        }

        int mode = value.Value switch
        {
            0 => RcspAncModes.Transparency,
            1 => RcspAncModes.NoiseCancelling,
            _ => RcspAncModes.Off,
        };
        _client.SetAncMode(mode);
    }

    /// <summary>档位变化后刷新文字，并在 250ms 防抖后发送，避免拖动连发。</summary>
    partial void OnAncLevelChanged(int value)
    {
        OnPropertyChanged(nameof(AncLevelText));
        if (!_syncing && _client.IsConnected && IsAncLevelEnabled)
        {
            ScheduleAncLevel();
        }
    }

    /// <summary>通透预设变化时写入 0x0B 的通透模式与预设档位。</summary>
    partial void OnSelectedTransparencyPresetChanged(EnumOption value)
    {
        if (!_syncing && _client.IsConnected && IsTransparencyMode)
        {
            _client.SetConfig(RcspConfigIds.AncLevel, RcspAncModes.Transparency, (byte)value.Value);
        }
    }

    /// <summary>自适应降噪开关变化时取消待发送的手动档位，并写入 Config 0x25。</summary>
    partial void OnAdaptiveAncEnabledChanged(bool value)
    {
        NotifyBranches();
        if (_syncing || !_client.IsConnected)
        {
            return;
        }

        if (value)
        {
            _levelDebounce?.Cancel();
        }

        _ = SendAdaptiveAncAsync(value);
    }

    /// <summary>
    /// 写入手动降噪档位；若当前仍处于自适应降噪，会先关闭 0x25 并等待耳机切换完成。
    /// 这保证任何调用路径（包括界面滑块防抖）都不会与自适应降噪同时写入。
    /// </summary>
    public async Task SetManualAncLevelAsync(int level)
    {
        if (!_client.IsConnected || !IsAncLevelSupported)
        {
            return;
        }

        level = Math.Clamp(level, 0, EarbudsControlCodec.ManualAncLevelMax);
        if (AdaptiveAncEnabled)
        {
            _syncing = true;
            AdaptiveAncEnabled = false;
            _syncing = false;
            NotifyBranches();
            await _client.SetConfigAsync(RcspConfigIds.AdaptiveAnc, 0);
            await Task.Delay(400);
        }

        await _client.SetConfigAsync(
            RcspConfigIds.AncLevel,
            EarbudsControlCodec.EncodeAncLevel(RcspAncModes.NoiseCancelling, level));
    }

    /// <summary>通知界面各分支可见性和派生属性统一刷新。</summary>
    private void NotifyBranches()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsAncMode));
        OnPropertyChanged(nameof(IsTransparencyMode));
        OnPropertyChanged(nameof(IsOffMode));
        OnPropertyChanged(nameof(IsAncLevelSupported));
        OnPropertyChanged(nameof(IsAncLevelEnabled));
        OnPropertyChanged(nameof(IsAdaptiveAncToggleEnabled));
        OnPropertyChanged(nameof(IsTransparencyPresetsEnabled));
        OnPropertyChanged(nameof(ShowAncBranch));
        OnPropertyChanged(nameof(ShowTransparencyBranch));
        OnPropertyChanged(nameof(ShowOffHint));
        OnPropertyChanged(nameof(AncLevelHint));
        OnPropertyChanged(nameof(AncLevelText));
    }

    /// <summary>连接后先禁用能力相关控件，等待本轮设备信息与配置回读。</summary>
    private void OnConnected()
    {
        _isConnected = true;
        NotifyBranches();
    }

    /// <summary>断开后取消待写档位并清空设备能力，避免把旧机型状态带到下一次连接。</summary>
    private void OnDisconnected()
    {
        _isConnected = false;
        _deviceInfoKnown = false;
        _deviceSupportsManualAnc = false;
        _ancLevelConfigValid = false;
        _levelDebounce?.Cancel();
        _syncing = true;
        AdaptiveAncEnabled = false;
        _syncing = false;
        NotifyBranches();
    }

    /// <summary>设备信息更新后，按 VID/PID 判断是否支持 20 档手动降噪。</summary>
    private void ApplySnapshot(DeviceSnapshot snapshot)
    {
        if (!_isConnected)
        {
            return;
        }

        _deviceInfoKnown = true;
        _deviceSupportsManualAnc = snapshot.VendorId is ushort vendorId
            && snapshot.ProductId is ushort productId
            && EarbudsControlCodec.SupportsManualAncLevels(vendorId, productId);
        NotifyBranches();
    }

    /// <summary>把协议模式值映射回界面选项（协议 0 关闭、1 降噪、2 通透）。</summary>
    private void ApplyAncMode(int mode)
    {
        if (!_isConnected)
        {
            return;
        }

        // 协议 0/1/2 分别对应关闭/降噪/通透，映射到界面 Value 2/1/0。
        EnumOption? option = mode switch
        {
            RcspAncModes.NoiseCancelling => NoiseModes.FirstOrDefault(m => m.Value == 1),
            RcspAncModes.Transparency => NoiseModes.FirstOrDefault(m => m.Value == 0),
            _ => NoiseModes.FirstOrDefault(m => m.Value == 2),
        };
        if (option is null)
        {
            return;
        }

        _syncing = true;
        SelectedNoiseMode = option;
        _syncing = false;
        NotifyBranches();
    }

    /// <summary>处理耳机回读的降噪档位、通透预设与自适应降噪配置，同步 UI 并抑制回写。</summary>
    private void ApplyConfig(byte id, byte[] values)
    {
        if (!_isConnected)
        {
            return;
        }

        switch (id)
        {
            case RcspConfigIds.AncLevel:
                AncLevelSetting? setting = EarbudsControlCodec.ParseAncLevel(values);
                _ancLevelConfigValid = setting is not null;
                if (setting is not null)
                {
                    _syncing = true;
                    if (setting.Value.Mode == RcspAncModes.NoiseCancelling)
                    {
                        // 只有降噪模式下的读数才是真正的手动强度；关闭/通透时的值不覆盖已记住的档位。
                        AncLevel = setting.Value.Strength;
                    }
                    else if (setting.Value.Mode == RcspAncModes.Transparency)
                    {
                        EnumOption? preset = TransparencyPresets.FirstOrDefault(p => p.Value == setting.Value.Strength);
                        if (preset is not null)
                        {
                            SelectedTransparencyPreset = preset;
                        }
                    }

                    _syncing = false;
                }

                NotifyBranches();
                break;
            case RcspConfigIds.AdaptiveAnc when values.Length >= 1:
                _syncing = true;
                AdaptiveAncEnabled = values[0] != 0;
                _syncing = false;
                NotifyBranches();
                break;
        }
    }

    /// <summary>写入自适应降噪开关；失败由客户端的断开事件统一复位界面。</summary>
    private async Task SendAdaptiveAncAsync(bool enabled)
    {
        try
        {
            await _client.SetConfigAsync(RcspConfigIds.AdaptiveAnc, enabled ? (byte)1 : (byte)0);
        }
        catch
        {
            // 传输失败由 EarbudsClient 上报断开，OnDisconnected 会恢复界面状态。
        }
    }

    /// <summary>防抖调度发送降噪强度，新值会取消上一次未发送任务。</summary>
    private void ScheduleAncLevel()
    {
        _levelDebounce?.Cancel();
        var cts = new CancellationTokenSource();
        _levelDebounce = cts;
        int level = Math.Clamp(AncLevel, 0, EarbudsControlCodec.ManualAncLevelMax);
        _ = DebouncedSendAsync(cts, level);
    }

    /// <summary>延迟 250ms 后发送强度；等待期间自适应开启、离开降噪模式或被新值取代则放弃。</summary>
    private async Task DebouncedSendAsync(CancellationTokenSource cts, int level)
    {
        try
        {
            await Task.Delay(250, cts.Token);
            if (!cts.IsCancellationRequested
                && _client.IsConnected
                && IsAncMode
                && IsAncLevelSupported
                && !AdaptiveAncEnabled)
            {
                await SetManualAncLevelAsync(level);
            }
        }
        catch (OperationCanceledException)
        {
            // 已被更新的滑块值取代。
        }
        catch
        {
            // 写入失败由客户端的断开事件统一复位界面。
        }
    }
}

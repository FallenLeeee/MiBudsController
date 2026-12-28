namespace MiBudsController.Core.Protocol;

/// <summary>RCSP 消息类型：请求/响应/耳机主动请求/通知。</summary>
public enum RcspMessageType : byte
{
    /// <summary>手机（本应用）发往耳机的请求。</summary>
    PhoneRequest = 0xC4,

    /// <summary>耳机对请求的响应。</summary>
    Response = 0x04,

    /// <summary>耳机主动发起的请求。</summary>
    EarbudsRequest = 0xC0,

    /// <summary>耳机主动发出的通知。</summary>
    EarbudsNotify = 0xC7,
}

/// <summary>RCSP 消息类型的辅助扩展。</summary>
public static class RcspMessageTypeExtensions
{
    /// <summary>是否为请求方向（按消息类型的高位判断）。</summary>
    public static bool IsRequest(this RcspMessageType type) => ((byte)type & 0x40) != 0;
}

/// <summary>RCSP 操作码（opcode）常量。</summary>
public static class RcspOpcodes
{
    /// <summary>获取设备信息（固件版本、VID/PID、电量等）。</summary>
    public const byte GetDeviceInfo = 0x02;

    /// <summary>设置降噪模式。</summary>
    public const byte SetAnc = 0x08;

    /// <summary>获取运行信息（当前降噪模式等）。</summary>
    public const byte GetRunInfo = 0x09;

    /// <summary>耳机主动上报状态（电量、降噪等）。</summary>
    public const byte ReportStatus = 0x0E;

    /// <summary>SAFER+ 鉴权挑战。</summary>
    public const byte AuthChallenge = 0x50;

    /// <summary>SAFER+ 鉴权确认。</summary>
    public const byte AuthConfirm = 0x51;

    /// <summary>写入配置。</summary>
    public const byte SetConfig = 0xF2;

    /// <summary>读取配置。</summary>
    public const byte GetConfig = 0xF3;

    /// <summary>配置变更通知（耳机主动推送）。</summary>
    public const byte NotifyConfig = 0xF4;
}

/// <summary>配置项 ID：与小米耳机协议中的 Config 编号一一对应。</summary>
public static class RcspConfigIds
{
    /// <summary>音频模式：小米空间音频(0) / 杜比空间音频(1)。</summary>
    public const byte AudioMode = 0x01;

    /// <summary>触控手势映射：每项为 [手势类型, 左耳动作, 右耳动作]，0xFF 表示该侧不改动。</summary>
    public const byte Gestures = 0x02;

    /// <summary>查找耳机：写入 [是否响铃, 1=左耳 / 2=右耳 / 3=双耳]。</summary>
    public const byte FindDevice = 0x09;

    /// <summary>长按降噪循环：写入 [左耳模式位图, 右耳模式位图]，0xFF 表示该侧不改动。</summary>
    public const byte NoiseCycle = 0x0A;

    /// <summary>降噪档位：[模式, 档位]。Redmi Buds 8 Pro 在降噪模式下支持 0-19 共 20 档手动强度。</summary>
    public const byte AncLevel = 0x0B;

    /// <summary>旧命名，与 <see cref="AncLevel"/> 为同一配置项。</summary>
    public const byte EffectStrength = AncLevel;

    // p76c/官方：SWITCH_SPATIAL_AUDIO 是空间音频的主写入通道。
    // DeviceConfigSpatialAudio 绑定配置 ID 0x1D，通过完整位图承载：
    //   bit0=沉浸声开关、bit1-2=偏好、bit3=头部跟踪、bit4=虚拟环绕。
    public const byte SpatialAudioSwitch = 0x1D;

    // 仅 Redmi Buds 8 Pro 上的诊断/辅助通道：SET 0x1E 常返回 opcode 0x00。
    public const byte SpatialAudioBitmap = 0x1E;

    /// <summary>自适应降噪开关：由耳机根据环境自动调节降噪，与手动降噪档位互斥。</summary>
    public const byte AdaptiveAnc = 0x25;

    /// <summary>低延迟模式开关。</summary>
    public const byte LowLatency = 0x2F;

    /// <summary>场景渲染模式（标准/音乐/视频/游戏/听书）。</summary>
    public const byte SceneRendering = 0x36;

    /// <summary>官方 SpatialAudioVM.setSpatialAudioMode 经此 ID 写入模式。</summary>
    public const byte DolbyAudioSpatialMode = 0x68;

}

/// <summary>降噪模式协议值。</summary>
public static class RcspAncModes
{
    /// <summary>关闭。</summary>
    public const byte Off = 0x00;

    /// <summary>降噪。</summary>
    public const byte NoiseCancelling = 0x01;

    /// <summary>通透。</summary>
    public const byte Transparency = 0x02;
}

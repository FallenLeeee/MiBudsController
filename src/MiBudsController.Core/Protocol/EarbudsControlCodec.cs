namespace MiBudsController.Core.Protocol;

/// <summary>耳机侧别；数值与查找耳机协议中的侧别编码一致。</summary>
public enum EarbudSide : byte
{
    /// <summary>左耳。</summary>
    Left = 1,

    /// <summary>右耳。</summary>
    Right = 2,

    /// <summary>双耳（仅查找耳机等指令支持）。</summary>
    Both = 3,
}

/// <summary>触控手势类型；数值为 RCSP 手势配置中的手势字节。</summary>
public enum GestureType : byte
{
    /// <summary>双击。</summary>
    DoubleTap = 1,

    /// <summary>三击。</summary>
    TripleTap = 2,

    /// <summary>长按。</summary>
    LongPress = 3,

    /// <summary>单击。</summary>
    SingleTap = 4,

    /// <summary>滑动。</summary>
    Swipe = 5,
}

/// <summary>触控手势动作；数值为 RCSP 手势配置中的动作字节。</summary>
public enum GestureAction : byte
{
    /// <summary>播放 / 暂停。</summary>
    PlayPause = 1,

    /// <summary>上一曲。</summary>
    PreviousTrack = 2,

    /// <summary>下一曲。</summary>
    NextTrack = 3,

    /// <summary>音量加。</summary>
    VolumeUp = 4,

    /// <summary>音量减。</summary>
    VolumeDown = 5,

    /// <summary>降噪模式循环。</summary>
    NoiseControlCycle = 6,

    /// <summary>无动作。</summary>
    NoAction = 8,

    /// <summary>滑动调节音量（仅滑动手势可用）。</summary>
    VolumeControl = 11,
}

/// <summary>长按降噪循环的模式位图；可多选，但每侧至少保留两种。</summary>
[Flags]
public enum NoiseCycleModes : byte
{
    /// <summary>未选择任何模式。</summary>
    None = 0,

    /// <summary>关闭。</summary>
    Off = 1 << 0,

    /// <summary>降噪。</summary>
    NoiseCancelling = 1 << 1,

    /// <summary>通透。</summary>
    Transparency = 1 << 2,
}

/// <summary>一条手势配置中左右耳的动作字节。</summary>
public readonly record struct GestureAssignment(byte Left, byte Right);

/// <summary>降噪档位配置 [模式, 档位] 的已校验表示。</summary>
public readonly record struct AncLevelSetting(byte Mode, byte Strength);

/// <summary>
/// 触控手势、长按降噪循环、查找耳机、手动降噪档位与自适应降噪的纯协议编解码。
/// 越界的写入参数会抛出异常，读取到的异常数据返回 false / null，避免误写耳机配置。
/// </summary>
public static class EarbudsControlCodec
{
    /// <summary>多字节写入中表示“该侧或该动作保持不变”的哨兵值。</summary>
    public const byte LeaveUnchanged = 0xFF;

    /// <summary>Redmi Buds 8 Pro 的厂商 ID。</summary>
    public const ushort RedmiBuds8ProVendorId = 0x2717;

    /// <summary>Redmi Buds 8 Pro 的产品 ID。</summary>
    public const ushort RedmiBuds8ProProductId = 0x50E3;

    /// <summary>Redmi Buds 8 Pro 手动降噪档位数量（线值 0-19，界面显示 1-20）。</summary>
    public const int ManualAncLevelCount = 20;

    /// <summary>手动降噪档位的最大值（线值）。</summary>
    public const int ManualAncLevelMax = ManualAncLevelCount - 1;

    /// <summary>查找响铃后自动停止的秒数。</summary>
    public const int FindAutoStopSeconds = 30;

    /// <summary>查找响铃自动停止失败后的重试间隔（秒）。</summary>
    public const int FindStopRetrySeconds = 1;

    /// <summary>列出相机型支持手动降噪档位（当前仅 Redmi Buds 8 Pro）。</summary>
    public static bool SupportsManualAncLevels(ushort vendorId, ushort productId) =>
        vendorId == RedmiBuds8ProVendorId && productId == RedmiBuds8ProProductId;

    /// <summary>列出指定触控手势可选择的动作（顺序即界面显示顺序）。</summary>
    public static IReadOnlyList<GestureAction> GetSupportedActions(GestureType gestureType) => gestureType switch
    {
        GestureType.Swipe => new[] { GestureAction.VolumeControl, GestureAction.NoAction },
        GestureType.SingleTap or GestureType.DoubleTap or GestureType.TripleTap or GestureType.LongPress => new[]
        {
            GestureAction.NoAction,
            GestureAction.PlayPause,
            GestureAction.PreviousTrack,
            GestureAction.NextTrack,
            GestureAction.VolumeUp,
            GestureAction.VolumeDown,
            GestureAction.NoiseControlCycle,
        },
        _ => Array.Empty<GestureAction>(),
    };

    /// <summary>把手势、侧别与动作编码为单条三字节映射；另一侧写 0xFF 保持不变。</summary>
    public static byte[] EncodeGestureAssignment(GestureType gestureType, EarbudSide side, GestureAction action)
    {
        if (side is not (EarbudSide.Left or EarbudSide.Right))
        {
            throw new ArgumentException("Gesture side must be Left or Right.", nameof(side));
        }

        IReadOnlyList<GestureAction> allowed = GetSupportedActions(gestureType);
        if (allowed.Count == 0)
        {
            throw new ArgumentException($"Unsupported gesture type: {(byte)gestureType}.", nameof(gestureType));
        }

        if (!allowed.Contains(action))
        {
            throw new ArgumentException($"Action {(byte)action} is not supported for gesture {gestureType}.", nameof(action));
        }

        return side == EarbudSide.Left
            ? new[] { (byte)gestureType, (byte)action, LeaveUnchanged }
            : new[] { (byte)gestureType, LeaveUnchanged, (byte)action };
    }

    /// <summary>
    /// 解析读取到的手势配置：若干 [手势类型, 左耳动作, 右耳动作] 三元组。
    /// 允许固件返回未知手势以便界面忽略，但不接受空数据、残缺三元组或重复手势。
    /// </summary>
    public static IReadOnlyDictionary<byte, GestureAssignment> ParseGestureAssignments(ReadOnlySpan<byte> value)
    {
        if (value.Length == 0 || value.Length % 3 != 0)
        {
            throw new FormatException("Gesture config must contain whole 3-byte triples.");
        }

        var assignments = new Dictionary<byte, GestureAssignment>();
        for (int offset = 0; offset < value.Length; offset += 3)
        {
            byte gestureType = value[offset];
            if (!assignments.TryAdd(gestureType, new GestureAssignment(value[offset + 1], value[offset + 2])))
            {
                throw new FormatException($"Duplicate gesture type {gestureType}.");
            }
        }

        return assignments;
    }

    /// <summary>检查长按降噪循环的位图是否只含已定义位且至少选择两种模式。</summary>
    public static bool IsValidNoiseCycleMask(NoiseCycleModes modes)
    {
        const NoiseCycleModes defined = NoiseCycleModes.Off | NoiseCycleModes.NoiseCancelling | NoiseCycleModes.Transparency;
        if ((modes & ~defined) != 0)
        {
            return false;
        }

        int count = ((int)modes & 1) + (((int)modes >> 1) & 1) + (((int)modes >> 2) & 1);
        return count >= 2;
    }

    /// <summary>把单侧降噪循环位图编码为两字节写入；另一侧写 0xFF 保持不变。</summary>
    public static byte[] EncodeNoiseCycle(EarbudSide side, NoiseCycleModes modes)
    {
        if (side is not (EarbudSide.Left or EarbudSide.Right))
        {
            throw new ArgumentException("Noise cycle side must be Left or Right.", nameof(side));
        }

        if (!IsValidNoiseCycleMask(modes))
        {
            throw new ArgumentException("Noise cycle must select at least two valid modes.", nameof(modes));
        }

        return side == EarbudSide.Left
            ? new[] { (byte)modes, LeaveUnchanged }
            : new[] { LeaveUnchanged, (byte)modes };
    }

    /// <summary>解析读取到的两字节降噪循环位图 [左耳, 右耳]；至少需要两字节。</summary>
    public static (byte Left, byte Right) ParseNoiseCycle(ReadOnlySpan<byte> value)
    {
        if (value.Length < 2)
        {
            throw new FormatException("Noise cycle config must contain at least two bytes.");
        }

        return (value[0], value[1]);
    }

    /// <summary>编码查找耳机：[1/0 是否响铃, 侧别 1 左 / 2 右 / 3 双耳]。</summary>
    public static byte[] EncodeFindDevice(bool ringing, EarbudSide side)
    {
        if (side is not (EarbudSide.Left or EarbudSide.Right or EarbudSide.Both))
        {
            throw new ArgumentException("Find device side must be Left, Right or Both.", nameof(side));
        }

        return new[] { ringing ? (byte)1 : (byte)0, (byte)side };
    }

    /// <summary>编码手动降噪档位：[模式, 强度]；模式 0-2，强度 0-19。</summary>
    public static byte[] EncodeAncLevel(byte mode, int strength)
    {
        if (mode is not (RcspAncModes.Off or RcspAncModes.NoiseCancelling or RcspAncModes.Transparency))
        {
            throw new ArgumentException("ANC mode must be 0, 1 or 2.", nameof(mode));
        }

        if (strength is < 0 or > ManualAncLevelMax)
        {
            throw new ArgumentOutOfRangeException(nameof(strength), $"ANC strength must be 0..{ManualAncLevelMax}.");
        }

        return new[] { mode, (byte)strength };
    }

    /// <summary>解析降噪档位 [模式, 强度]；长度不是两字节、模式或强度越界时返回 null。</summary>
    public static AncLevelSetting? ParseAncLevel(ReadOnlySpan<byte> value)
    {
        if (value.Length != 2)
        {
            return null;
        }

        byte mode = value[0];
        byte strength = value[1];
        if (mode is not (RcspAncModes.Off or RcspAncModes.NoiseCancelling or RcspAncModes.Transparency)
            || strength > ManualAncLevelMax)
        {
            return null;
        }

        return new AncLevelSetting(mode, strength);
    }
}

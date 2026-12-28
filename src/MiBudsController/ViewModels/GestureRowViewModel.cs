using CommunityToolkit.Mvvm.ComponentModel;
using MiBudsController.Core.Protocol;

namespace MiBudsController.ViewModels;

/// <summary>触控动作下拉选项：数值对应协议动作字节。</summary>
public sealed record GestureActionOption(GestureAction Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// 单种触控手势（如双击）的编辑行：同一套可选动作分别绑定左右耳当前动作。
/// 设备回读的未知动作会显示为未选中并附带提示，等待用户重新选择覆盖。
/// </summary>
public sealed partial class GestureRowViewModel : ObservableObject
{
    public GestureRowViewModel(GestureType type, string label, IReadOnlyList<GestureActionOption> options)
    {
        Type = type;
        Label = label;
        Options = options;
    }

    /// <summary>手势类型。</summary>
    public GestureType Type { get; }

    /// <summary>界面显示的手势名称。</summary>
    public string Label { get; }

    /// <summary>该手势允许选择的动作列表。</summary>
    public IReadOnlyList<GestureActionOption> Options { get; }

    /// <summary>当前选择的左耳动作；未知动作或尚未读取时为 null。</summary>
    [ObservableProperty]
    private GestureActionOption? _leftAction;

    /// <summary>当前选择的右耳动作；未知动作或尚未读取时为 null。</summary>
    [ObservableProperty]
    private GestureActionOption? _rightAction;

    /// <summary>左耳下拉框当前提示。</summary>
    [ObservableProperty]
    private string _leftNotice = string.Empty;

    /// <summary>右耳下拉框当前提示。</summary>
    [ObservableProperty]
    private string _rightNotice = string.Empty;

    /// <summary>仅已连接且读到有效手势配置时允许修改。</summary>
    [ObservableProperty]
    private bool _isEnabled;
}

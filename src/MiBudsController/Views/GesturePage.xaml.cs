using Microsoft.UI.Xaml.Controls;
using MiBudsController.ViewModels;

namespace MiBudsController.Views;

/// <summary>触控手势页：编辑左右耳动作映射与长按降噪循环。</summary>
public sealed partial class GesturePage : Page
{
    /// <summary>初始化页面组件。</summary>
    public GesturePage()
    {
        InitializeComponent();
    }

    /// <summary>手势设置视图模型。</summary>
    public GestureViewModel Vm { get; } = AppState.Gestures;
}

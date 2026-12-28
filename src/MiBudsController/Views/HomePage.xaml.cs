using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MiBudsController.Core.Protocol;
using MiBudsController.ViewModels;

namespace MiBudsController.Views;

/// <summary>
/// 主页：展示设备列表、连接状态、电量卡片、降噪快捷设置等，
/// 并负责电量进度条颜色的动态刷新。
/// </summary>
public sealed partial class HomePage : Page
{
    /// <summary>构造时订阅三块电量卡片的属性变化，电量更新后刷新颜色。</summary>
    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyBatteryBrushes();
        Vm.LeftBattery.PropertyChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyBatteryBrushes);
        Vm.RightBattery.PropertyChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyBatteryBrushes);
        Vm.CaseBattery.PropertyChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyBatteryBrushes);
    }

    /// <summary>主页视图模型。</summary>
    public MainViewModel Vm { get; } = AppState.Main;

    /// <summary>降噪快捷设置视图模型。</summary>
    public NoiseViewModel Noise { get; } = AppState.Noise;

    /// <summary>查找耳机视图模型。</summary>
    public FindEarbudsViewModel Find { get; } = AppState.Find;

    /// <summary>页面进入时初始化扫描，并立即应用一次电量颜色。</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = Vm.InitializeAsync();
        ApplyBatteryBrushes();
    }

    /// <summary>
    /// 只有进度条使用充电/强调色；数字文字保持主题默认色。
    /// 未连接或资源未就绪时静默跳过。
    /// </summary>
    private void ApplyBatteryBrushes()
    {
        try
        {
            LeftBatteryBar.Foreground = Vm.LeftBattery.LevelBrush;
            RightBatteryBar.Foreground = Vm.RightBattery.LevelBrush;
            CaseBatteryBar.Foreground = Vm.CaseBattery.LevelBrush;
        }
        catch
        {
            // 元素可能尚未创建完成。
        }
    }

    private async void FindLeft_Click(object sender, RoutedEventArgs e) =>
        await ConfirmAndStartFindAsync(EarbudSide.Left);

    private async void FindRight_Click(object sender, RoutedEventArgs e) =>
        await ConfirmAndStartFindAsync(EarbudSide.Right);

    private async void FindBoth_Click(object sender, RoutedEventArgs e) =>
        await ConfirmAndStartFindAsync(EarbudSide.Both);

    private async void StopFind_Click(object sender, RoutedEventArgs e) =>
        await Find.StopFindAsync();

    /// <summary>
    /// 响铃前必须经过听力安全确认：默认按钮为“取消”，只有明确点击“开始响铃”才下发指令。
    /// </summary>
    private async Task ConfirmAndStartFindAsync(EarbudSide side)
    {
        if (!Find.CanStartFind)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "开始查找耳机？",
            Content = $"将让{FindEarbudsViewModel.GetSideLabel(side)}播放耳机内置定位提示音。"
                + "提示音音量很大，请勿在佩戴时使用，以免损伤听力。\n\n"
                + "响铃会在 30 秒后自动停止，也可以随时点击“停止响铃”。确认现在开始？",
            PrimaryButtonText = "开始响铃",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        ContentDialogResult result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            await Find.StartFindAsync(side);
        }
    }
}

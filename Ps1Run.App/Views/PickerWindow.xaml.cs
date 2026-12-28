using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Ps1Run.App.Localization;
using Ps1Run.App.Services;
using Ps1Run.App.ViewModels;
using Ps1Run.Core.Configuration;
using Ps1Run.Core.Dispatch;
using Ps1Run.Core.Settings;

namespace Ps1Run.App.Views
{
    /// <summary>
    /// "选择"模式弹窗（wiki 05 §5）。
    /// 独立小窗、不占任务栏、定位到鼠标所在显示器居中；
    /// Esc / 关闭按钮 / 取消三者行为一致，且不写任何设置。
    /// </summary>
    public partial class PickerWindow : Window
    {
        private const byte VkCapital = 0x14;
        private const byte ScanCodeCapital = 0x45;
        private const uint KeyeventfKeyup = 0x0002;

        private readonly PickerViewModel _viewModel;
        private bool _capsLockBeforeOpen;

        public PickerWindow()
            : this(new PickRequest(string.Empty))
        {
        }

        public PickerWindow(string scriptPath)
            : this(new PickRequest(scriptPath))
        {
        }

        public PickerWindow(PickRequest request)
        {
            InitializeComponent();

            // 先按主显示器居中，保证 ShowDialog 时窗口已经位于屏幕中央，
            // 不会先闪现在左上角再被 Loaded 事件挪走。
            PickerPlacement.CenterOnPrimaryMonitor(this);

            _viewModel = new PickerViewModel(request);
            DataContext = _viewModel;
            SourceInitialized += OnSourceInitialized;
            UpdateAdminHint();
        }

        /// <summary>ShowDialog 结束后的结果；null 表示取消/未选择。</summary>
        public PickResult? Result { get; private set; }

        // SourceInitialized 早于首次绘制：此时已经有 HWND 可做 DPI 换算，
        // 再把窗口挪到鼠标所在显示器正中央，过程对用户不可见。
        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            PickerPlacement.CenterOnCursorMonitor(this);

            // 进入时开启大写锁定，关闭时还原为打开前的状态。
            _capsLockBeforeOpen = Keyboard.IsKeyToggled(Key.CapsLock);
            SetCapsLock(true);
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);

            // 运行脚本时弹窗可能没有前台权限，先激活并把焦点放到“执行”按钮；
            // 再等首轮渲染结束后补一次，避免被调用方窗口抢回焦点。
            ActivatePicker();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(ActivatePicker));
        }

        private void ActivatePicker()
        {
            if (!IsVisible)
            {
                return;
            }

            if (!IsActive)
            {
                Activate();
            }

            SetForegroundWindow(new WindowInteropHelper(this).Handle);
            RunButton.Focus();
        }

        [DllImport("user32.dll", SetLastError = false)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        protected override void OnClosed(EventArgs e)
        {
            SetCapsLock(_capsLockBeforeOpen);
            base.OnClosed(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            UpdateAdminHint();
        }

        private static void SetCapsLock(bool on)
        {
            if (Keyboard.IsKeyToggled(Key.CapsLock) == on)
            {
                return;
            }

            keybd_event(VkCapital, ScanCodeCapital, 0, UIntPtr.Zero);
            keybd_event(VkCapital, ScanCodeCapital, KeyeventfKeyup, UIntPtr.Zero);
        }

        [DllImport("user32.dll", SetLastError = false)]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            // 按下 / 松开 Ctrl 时刷新“执行”按钮上的管理员图标
            if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
            {
                UpdateAdminHint();
            }

            // Ctrl+Enter 等同于按住 Ctrl 点击“执行”（默认按钮未必响应带修饰键的 Enter）
            if (IsCtrlDown && (e.Key == Key.Enter || (e.Key == Key.System && e.SystemKey == Key.Enter)))
            {
                e.Handled = true;
                Complete(LaunchAction.Run, _viewModel.AllowElevatedRun);
                return;
            }

            // E = 编辑（Enter / Esc 由 IsDefault / IsCancel 处理）
            if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                Complete(LaunchAction.Edit);
                return;
            }

            // S = 打开设置
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                OpenSettings();
            }
        }

        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            base.OnPreviewKeyUp(e);

            if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
            {
                UpdateAdminHint();
            }
        }

        /// <summary>当前是否按住 Ctrl（Ctrl+执行 = 以管理员权限运行）。</summary>
        private static bool IsCtrlDown =>
            (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        /// <summary>
        /// 设置允许管理员执行时，按住 Ctrl 在“执行”按钮上显示盾牌图标并给出提示；
        /// 关闭该设置时图标不出现，Ctrl+执行与普通执行一致。
        /// </summary>
        private void UpdateAdminHint()
        {
            var allow = _viewModel.AllowElevatedRun;
            AdminIcon.Visibility = allow && IsCtrlDown ? Visibility.Visible : Visibility.Collapsed;
            RunButton.ToolTip = allow ? LocalizationManager.Loc("Picker.AdminRunTip") : null;
        }

        private void OnRunClick(object sender, RoutedEventArgs e) =>
            Complete(LaunchAction.Run, IsCtrlDown && _viewModel.AllowElevatedRun);

        private void OnEditClick(object sender, RoutedEventArgs e) => Complete(LaunchAction.Edit);

        private void OnCancelClick(object sender, RoutedEventArgs e) => Complete(LaunchAction.Cancel);

        /// <summary>
        /// 打开设置窗口；关闭后重新读取配置并应用到当前选择窗，
        /// 使策略、路径与升级开关的改动无需重开弹窗即可生效。
        /// </summary>
        private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

        private void OpenSettings()
        {
            var store = new SettingsStore();
            var configStore = new ConfigStore();

            try
            {
                var window = new MainWindow
                {
                    Owner = this,
                    DataContext = new MainViewModel(store, store.Load(), configStore, configStore.Load()),
                };
                window.ShowDialog();

                _viewModel.ApplySettings(store.Load());
                // 设置里可能刚改了“允许以管理员权限运行脚本”，立即刷新按钮提示
                UpdateAdminHint();
            }
            catch (IOException ex)
            {
                ShowSettingsError(ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                ShowSettingsError(ex.Message);
            }
        }

        private void ShowSettingsError(string message)
        {
            MessageBox.Show(
                this,
                LocalizationManager.Loc("Picker.SettingsOpenFailed") + message,
                LocalizationManager.Loc("App.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        private void Complete(LaunchAction action, bool elevated = false)
        {
            Result = _viewModel.ToResult(action, elevated);
            DialogResult = action != LaunchAction.Cancel;
        }
    }
}

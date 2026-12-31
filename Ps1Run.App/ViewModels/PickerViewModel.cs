using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using Ps1Run.App.Localization;
using Ps1Run.Core.Dispatch;
using Ps1Run.Core.Editors;
using Ps1Run.Core.PowerShell;
using Ps1Run.Core.Settings;

namespace Ps1Run.App.ViewModels
{
    /// <summary>
    /// 选择窗视图模型（wiki 05 §5、02 F2.4 / F2.5）。
    /// 是否记住选择由窗口读取，取消时一律不写设置。
    /// 解释器标识来自 Core 的只读预判（PowerShellPreview），不改变实际分发结果。
    /// </summary>
    public sealed class PickerViewModel : INotifyPropertyChanged
    {
        private PowerShellPreview? _powerShell;
        private string _configWarningText;
        private AppSettings? _settings;
        private bool _showUpgradeOption;
        private bool _isUpgradeAvailable;
        private bool _rememberChoice;
        private bool _rememberForScript;
        private bool _alwaysElevate;
        private readonly bool _elevatedByRule;
        private bool _upgradeEnabled;
        private bool _permanentUpgrade;
        private readonly List<string> _droppedArguments = new List<string>();

        public PickerViewModel(PickRequest request)
        {
            request ??= new PickRequest(string.Empty);
            ScriptPath = request.ScriptPath ?? string.Empty;
            DisplayName = string.IsNullOrWhiteSpace(ScriptPath)
                ? L("Picker.NoScript")
                : Path.GetFileName(ScriptPath);
            _settings = request.Settings;
            _powerShell = request.PowerShell;
            _elevatedByRule = request.ElevatedByRule;
            _alwaysElevate = _elevatedByRule && AllowElevatedRun;
            _configWarningText = BuildConfigWarning(_settings);
            RefreshUpgradeState();
        }

        public PickerViewModel(string scriptPath)
            : this(new PickRequest(scriptPath))
        {
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string DisplayName { get; }

        public string ScriptPath { get; }

        /// <summary>右侧版本标签：PS5 / PS7；无预判信息时显示占位符。</summary>
        public string PowerShellBadgeText
        {
            get
            {
                if (_powerShell is null)
                {
                    return "—";
                }

                return _powerShell.Edition == PowerShellEdition.Ps5 ? "PS5" : "PS7";
            }
        }

        /// <summary>主标识：执行时将使用的解释器版本。</summary>
        public string PowerShellTitle
        {
            get
            {
                if (_powerShell is null)
                {
                    return L("Picker.UnknownTitle");
                }

                return _powerShell.Edition == PowerShellEdition.Ps5
                    ? L("Picker.Ps5Title")
                    : L("Picker.Ps7Title");
            }
        }

        /// <summary>副标识：可执行文件名 + 选择依据（固定策略 / 自动判定的编码）。</summary>
        public string PowerShellDetail
        {
            get
            {
                if (_powerShell is null)
                {
                    return L("Picker.NoInfo");
                }

                var reason = _powerShell.Policy switch
                {
                    PowerShellPolicy.Ps5 => L("Picker.PolicyPs5"),
                    PowerShellPolicy.Ps7 => L("Picker.PolicyPs7"),
                    _ => L("Picker.AutoReason") + DescribeEncoding(_powerShell.Encoding),
                };

                if (!_powerShell.IsAvailable)
                {
                    return reason + " · " + L("Picker.MissingExe");
                }

                return Path.GetFileName(_powerShell.ExecutablePath!) + " · " + reason;
            }
        }

        /// <summary>完整路径，供 ToolTip 展示。</summary>
        public string PowerShellPath => _powerShell?.ExecutablePath ?? string.Empty;

        /// <summary>降级或缺失时的提醒；无提醒时为空。</summary>
        public string PowerShellWarning => _powerShell?.Note ?? string.Empty;

        public bool HasPowerShellWarning => !string.IsNullOrWhiteSpace(PowerShellWarning);

        /// <summary>设置里是否允许以管理员权限运行脚本；关闭时按住 Ctrl 不会出现管理员执行。</summary>
        public bool AllowElevatedRun => _settings?.AllowElevatedRun == true;

        /// <summary>是否显示“升级并运行”三态选项（开关开启且脚本预判为 PS5 模式）。</summary>
        public bool ShowUpgradeOption => _showUpgradeOption;

        /// <summary>是否找到了 PS7；找不到时选项仍显示但不可选，并给出说明。</summary>
        public bool IsUpgradeAvailable => _isUpgradeAvailable;

        /// <summary>
        /// 设置窗口关闭后重新载入配置：刷新解释器预判、升级选项与配置提醒，
        /// 让当前选择窗立即反映新设置，无需重新打开。
        /// </summary>
        public void ApplySettings(AppSettings? settings)
        {
            if (settings is null)
            {
                return;
            }

            _settings = settings;
            _powerShell = new LaunchDispatcher(settings).PreviewPowerShell(ScriptPath);
            _configWarningText = BuildConfigWarning(settings);
            RefreshUpgradeState();

            OnPropertyChanged(nameof(PowerShellBadgeText));
            OnPropertyChanged(nameof(PowerShellTitle));
            OnPropertyChanged(nameof(PowerShellDetail));
            OnPropertyChanged(nameof(PowerShellPath));
            OnPropertyChanged(nameof(PowerShellWarning));
            OnPropertyChanged(nameof(HasPowerShellWarning));
            OnPropertyChanged(nameof(ShowUpgradeOption));
            OnPropertyChanged(nameof(IsUpgradeAvailable));
            OnPropertyChanged(nameof(ShowPermanentOption));
            OnPropertyChanged(nameof(UpgradeStateText));
            OnPropertyChanged(nameof(ConfigWarningText));
            OnPropertyChanged(nameof(HasConfigWarning));
            OnPropertyChanged(nameof(AllowElevatedRun));

            // 关闭「允许以管理员权限运行脚本」时复位管理员偏好，避免隐藏选项仍生效
            if (!AllowElevatedRun && _alwaysElevate)
            {
                _alwaysElevate = false;
                OnPropertyChanged(nameof(AlwaysElevate));
            }
        }

        /// <summary>按当前设置重算升级选项的可见性与可用性。</summary>
        private void RefreshUpgradeState()
        {
            _showUpgradeOption = _settings?.UpgradeAndRunEnabled == true
                && _powerShell?.Edition == PowerShellEdition.Ps5;
            _isUpgradeAvailable = _showUpgradeOption
                && new PowerShellLocator().Locate(
                    PowerShellEdition.Ps7,
                    _settings?.CustomPs7Path) is not null;
        }

        /// <summary>主开关：勾选后本次改用 PS7 运行（不勾选则保持 PS5）。</summary>
        public bool UpgradeEnabled
        {
            get => _upgradeEnabled;
            set
            {
                if (_upgradeEnabled == value)
                {
                    return;
                }

                _upgradeEnabled = value;

                // 关闭主开关时复位子选项，避免下次开启时误触“永久转换”。
                if (!value && _permanentUpgrade)
                {
                    _permanentUpgrade = false;
                    OnPropertyChanged(nameof(PermanentUpgrade));
                }

                OnPropertyChanged(nameof(UpgradeEnabled));
                OnPropertyChanged(nameof(ShowPermanentOption));
                OnPropertyChanged(nameof(UpgradeStateText));
            }
        }

        /// <summary>子选项：勾选后备份原文件并永久转换；不勾选则只在本次运行期间临时转换。</summary>
        public bool PermanentUpgrade
        {
            get => _permanentUpgrade;
            set
            {
                if (_permanentUpgrade == value)
                {
                    return;
                }

                _permanentUpgrade = value;
                OnPropertyChanged(nameof(PermanentUpgrade));
                OnPropertyChanged(nameof(UpgradeStateText));
            }
        }

        /// <summary>仅在主开关开启且 PS7 可用时，显示“永久保存转换结果”子选项。</summary>
        public bool ShowPermanentOption => _upgradeEnabled && IsUpgradeAvailable;

        /// <summary>当前选择对应的说明文字，随两个勾选框即时变化。</summary>
        public string UpgradeStateText
        {
            get
            {
                if (!IsUpgradeAvailable)
                {
                    return L("Picker.UpgradeUnavailable");
                }

                if (!_upgradeEnabled)
                {
                    return L("Picker.UpgradeState.None");
                }

                return _permanentUpgrade
                    ? L("Picker.UpgradeState.Permanent")
                    : L("Picker.UpgradeState.Temporary");
            }
        }

        /// <summary>执行程序/编辑器配置缺失或路径失效时的提醒；无提醒时为空。</summary>
        public string ConfigWarningText => _configWarningText;

        public bool HasConfigWarning => _configWarningText.Length > 0;

        /// <summary>语言文件缺少版本号（或版本较旧）时的运行期提醒。</summary>
        public bool HasPackWarning => LocalizationManager.Instance.IsPackOutdated;

        public string PackWarningText => HasPackWarning ? L("Picker.PackWarning") : string.Empty;

        /// <summary>
        /// 全局记住：修改 RunMode，以后所有脚本都不再询问。
        /// 该选项在界面上随“仅此脚本”一起出现，因此未勾选“仅此脚本”时不接受其为 true。
        /// </summary>
        public bool RememberChoice
        {
            get => _rememberChoice;
            set
            {
                if (_rememberChoice == value || (value && !_rememberForScript))
                {
                    return;
                }

                _rememberChoice = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RememberChoice)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RememberScriptText)));
            }
        }

        /// <summary>仅此脚本：按当前判断标准写入 rule.txt。</summary>
        public bool RememberForScript
        {
            get => _rememberForScript;
            set
            {
                if (_rememberForScript == value)
                {
                    return;
                }

                _rememberForScript = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RememberForScript)));

                // 取消“仅此脚本”时一并复位“不再询问”，避免已隐藏的选项仍然生效
                if (!value && _rememberChoice)
                {
                    _rememberChoice = false;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RememberChoice)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RememberScriptText)));
                }
            }
        }

        /// <summary>
        /// 「以后都这样处理」的显示文字：默认「以后都这样处理（仅此脚本）」，
        /// 勾选「所有脚本」后变为「以后都这样处理」。
        /// </summary>
        public string RememberScriptText =>
            _rememberChoice ? L("Picker.RememberScriptAll") : L("Picker.RememberScript");

        /// <summary>
        /// 「以后都以管理员运行」：按住 Ctrl 时显示，勾选后即使松开 Ctrl 也不隐藏；
        /// 勾选时写入 rule.txt，下次打开该脚本默认选中并显示。
        /// </summary>
        public bool AlwaysElevate
        {
            get => _alwaysElevate;
            set
            {
                if (_alwaysElevate == value)
                {
                    return;
                }

                _alwaysElevate = value;
                OnPropertyChanged(nameof(AlwaysElevate));
            }
        }

        /// <summary>是否已拖入要传给脚本的参数。</summary>
        public bool HasDroppedArguments => _droppedArguments.Count > 0;

        /// <summary>拖入参数的标题：已拖入参数（N 项）。</summary>
        public string DroppedArgumentsTitle => string.Format(
            CultureInfo.CurrentCulture,
            L("Picker.DroppedArgsTitle"),
            _droppedArguments.Count);

        /// <summary>拖入的完整路径，逐行展示。</summary>
        public string DroppedArgumentsText => string.Join(Environment.NewLine, _droppedArguments);

        /// <summary>追加拖入的文件/文件夹，重复路径只保留一份。</summary>
        public void AddDroppedArguments(IEnumerable<string> paths)
        {
            var changed = false;
            foreach (var path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var normalized = path.Trim();
                if (_droppedArguments.Exists(
                    existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                _droppedArguments.Add(normalized);
                changed = true;
            }

            if (changed)
            {
                NotifyDroppedArguments();
            }
        }

        public void ClearDroppedArguments()
        {
            if (_droppedArguments.Count == 0)
            {
                return;
            }

            _droppedArguments.Clear();
            NotifyDroppedArguments();
        }

        private void NotifyDroppedArguments()
        {
            OnPropertyChanged(nameof(HasDroppedArguments));
            OnPropertyChanged(nameof(DroppedArgumentsTitle));
            OnPropertyChanged(nameof(DroppedArgumentsText));
        }

        public PickResult ToResult(LaunchAction action, bool elevated = false)
        {
            // 取消不记住任何偏好（wiki 05 §6）
            var confirmed = action != LaunchAction.Cancel;
            var upgrade = !confirmed
                || !ShowUpgradeOption
                || !IsUpgradeAvailable
                || !_upgradeEnabled
                ? ScriptUpgradeMode.None
                : _permanentUpgrade
                    ? ScriptUpgradeMode.Permanent
                    : ScriptUpgradeMode.Temporary;

            return new PickResult(
                action,
                confirmed && RememberChoice,
                confirmed && RememberForScript,
                upgrade,
                confirmed && elevated && AllowElevatedRun,
                action == LaunchAction.Run ? _droppedArguments.ToArray() : Array.Empty<string>(),
                confirmed && action == LaunchAction.Run && AllowElevatedRun && _alwaysElevate);
        }

        /// <summary>
        /// 只提示"配置写了但程序不在"以及"没有配置也找不到程序"的情况；
        /// 正常自动探测到解释器和编辑器时保持安静，避免每次弹窗都刷红字。
        /// </summary>
        private static string BuildConfigWarning(AppSettings? settings)
        {
            if (settings is null)
            {
                return string.Empty;
            }

            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(settings.CustomPs5Path)
                && !File.Exists(settings.CustomPs5Path!))
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    L("Picker.ConfigPs5Missing"),
                    settings.CustomPs5Path));
            }

            if (!string.IsNullOrWhiteSpace(settings.CustomPs7Path)
                && !File.Exists(settings.CustomPs7Path!))
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    L("Picker.ConfigPs7Missing"),
                    settings.CustomPs7Path));
            }

            if (!string.IsNullOrWhiteSpace(settings.CustomEditorPath))
            {
                if (!File.Exists(settings.CustomEditorPath!))
                {
                    lines.Add(string.Format(
                        CultureInfo.CurrentCulture,
                        L("Picker.ConfigEditorMissing"),
                        settings.CustomEditorPath));
                }
            }
            else if (new EditorLocator().Resolve() is null)
            {
                lines.Add(L("Picker.EditorMissing"));
            }

            return string.Join(Environment.NewLine, lines);
        }

        private static string DescribeEncoding(ScriptEncodingKind? kind)
        {
            return kind switch
            {
                ScriptEncodingKind.Utf8Bom => L("Encoding.Utf8Bom"),
                ScriptEncodingKind.Utf8NoBom => L("Encoding.Utf8NoBom"),
                ScriptEncodingKind.Utf16Le => L("Encoding.Utf16Le"),
                ScriptEncodingKind.Utf16Be => L("Encoding.Utf16Be"),
                ScriptEncodingKind.Ansi => L("Encoding.Ansi"),
                ScriptEncodingKind.Empty => L("Encoding.Empty"),
                ScriptEncodingKind.Unknown => L("Encoding.Unknown"),
                _ => L("Encoding.Unknown"),
            };
        }

        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private static string L(string key) => LocalizationManager.Instance.Get(key);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using Ps1Run.Core.Editors;
using Ps1Run.Core.Infrastructure;
using Ps1Run.Core.PowerShell;
using Ps1Run.Core.Rules;
using Ps1Run.Core.Settings;

namespace Ps1Run.Core.Dispatch
{
    /// <summary>退出码约定（wiki 05 §8）。</summary>
    public static class ExitCodes
    {
        /// <summary>成功，或用户主动取消。</summary>
        public const int Success = 0;

        /// <summary>未预期的内部错误（骨架阶段补充，wiki 未定义该类）。</summary>
        public const int UnexpectedError = 1;

        /// <summary>参数非法。</summary>
        public const int InvalidArguments = 2;

        /// <summary>脚本文件不存在。</summary>
        public const int FileNotFound = 3;

        /// <summary>无人交互桌面、窗口创建失败或目标程序不可用。</summary>
        public const int NoInteractiveDesktop = 4;
    }

    /// <summary>最终动作（wiki 05 §3）。</summary>
    public enum LaunchAction
    {
        Run = 0,
        Edit = 1,
        Cancel = 2,
    }

    /// <summary>
    /// 选择窗返回结果。Remember=true 表示"所有脚本"全局 RunMode，
    /// RememberForScript=true 表示"仅此脚本"（写入 rule.txt）。两者可同时勾选。
    /// AlwaysElevate=true 表示勾选了「以后都以管理员运行」（同样写入 rule.txt）。
    /// </summary>
    public sealed class PickResult
    {
        public PickResult(
            LaunchAction action,
            bool remember,
            bool rememberForScript = false,
            ScriptUpgradeMode upgrade = ScriptUpgradeMode.None,
            bool elevated = false,
            IReadOnlyList<string>? arguments = null,
            bool alwaysElevate = false)
        {
            Action = action;
            Remember = remember;
            RememberForScript = rememberForScript;
            Upgrade = upgrade;
            Elevated = elevated;
            Arguments = arguments ?? Array.Empty<string>();
            AlwaysElevate = alwaysElevate;
        }

        public LaunchAction Action { get; }

        public bool Remember { get; }

        public bool RememberForScript { get; }

        /// <summary>执行前的脚本升级方式；不升级为 None。</summary>
        public ScriptUpgradeMode Upgrade { get; }

        /// <summary>是否以管理员权限执行（按住 Ctrl 或勾选「以后都以管理员运行」时置为 true）。</summary>
        public bool Elevated { get; }

        /// <summary>是否勾选「以后都以管理员运行」，需要写入 rule.txt。</summary>
        public bool AlwaysElevate { get; }

        /// <summary>执行时追加给脚本的参数（选择窗拖入的文件/文件夹）；无参数时为空。</summary>
        public IReadOnlyList<string> Arguments { get; }

        public static PickResult Cancel { get; } = new PickResult(LaunchAction.Cancel, false);
    }

    /// <summary>选择窗输入。</summary>
    public sealed class PickRequest
    {
        public PickRequest(
            string scriptPath,
            PowerShellPreview? powerShell = null,
            AppSettings? settings = null,
            bool elevatedByRule = false)
        {
            ScriptPath = scriptPath;
            DisplayName = Path.GetFileName(scriptPath);
            PowerShell = powerShell;
            Settings = settings;
            ElevatedByRule = elevatedByRule;
        }

        public string ScriptPath { get; }

        public string DisplayName { get; }

        /// <summary>rule.txt 中该脚本已标记「以后都以管理员运行」，选择窗默认勾选并显示该项。</summary>
        public bool ElevatedByRule { get; }

        /// <summary>执行时的解释器预判结果，仅用于界面标识，不改变分发行为。</summary>
        public PowerShellPreview? PowerShell { get; }

        /// <summary>当前运行设置，供选择窗检查执行程序/编辑器配置是否有效。</summary>
        public AppSettings? Settings { get; }
    }

    /// <summary>
    /// 选择窗展示用的解释器预判（只读）。
    /// 与 <see cref="PowerShellResolution"/> 不同：不弹人工指定框、不改设置、不启动进程。
    /// </summary>
    public sealed class PowerShellPreview
    {
        public PowerShellPreview(
            PowerShellEdition edition,
            string? executablePath,
            ScriptEncodingKind? encoding,
            PowerShellPolicy policy,
            bool isFallback,
            string? note)
        {
            Edition = edition;
            ExecutablePath = executablePath;
            Encoding = encoding;
            Policy = policy;
            IsFallback = isFallback;
            Note = note;
        }

        public PowerShellEdition Edition { get; }

        public string? ExecutablePath { get; }

        /// <summary>自动策略下的编码判型结果；固定策略时为 null。</summary>
        public ScriptEncodingKind? Encoding { get; }

        public PowerShellPolicy Policy { get; }

        /// <summary>自动模式下首选版本缺失、已改用另一版本。</summary>
        public bool IsFallback { get; }

        /// <summary>需要提醒用户的情况（降级、未找到等）。</summary>
        public string? Note { get; }

        public bool IsAvailable => !string.IsNullOrWhiteSpace(ExecutablePath);
    }

    /// <summary>
    /// 选择窗抽象。Core 不依赖 WPF，由 App 提供实现（wiki 03 §4）。
    /// 返回 null 表示本环境无法弹窗（无交互桌面）。
    /// </summary>
    public interface IActionPicker
    {
        PickResult? Pick(PickRequest request);
    }

    /// <summary>分发结论。</summary>
    public sealed class DispatchDecision
    {
        public DispatchDecision(
            LaunchAction action,
            string? scriptPath,
            int exitCode,
            string reason,
            ScriptUpgradeMode upgrade = ScriptUpgradeMode.None,
            bool elevated = false,
            IReadOnlyList<string>? arguments = null)
        {
            Action = action;
            ScriptPath = scriptPath;
            ExitCode = exitCode;
            Reason = reason;
            Upgrade = upgrade;
            Elevated = elevated;
            Arguments = arguments ?? Array.Empty<string>();
        }

        public LaunchAction Action { get; }

        public string? ScriptPath { get; }

        public int ExitCode { get; }

        public string Reason { get; }

        /// <summary>执行前的脚本升级方式；不升级为 None。</summary>
        public ScriptUpgradeMode Upgrade { get; }

        /// <summary>是否以管理员权限执行（仅在设置允许时可能为 true）。</summary>
        public bool Elevated { get; }

        /// <summary>执行时追加给脚本的参数（选择窗拖入的文件/文件夹）；无参数时为空。</summary>
        public IReadOnlyList<string> Arguments { get; }
    }

    /// <summary>执行程序解析结果（含自动模式的判型依据）。</summary>
    public sealed class PowerShellResolution
    {
        public PowerShellResolution(
            PowerShellTarget target,
            PowerShellEdition edition,
            ScriptEncodingKind? encoding,
            string? note = null)
        {
            Target = target;
            Edition = edition;
            Encoding = encoding;
            Note = note;
        }

        public PowerShellTarget Target { get; }

        public PowerShellEdition Edition { get; }

        /// <summary>自动模式下的编码判型结果；固定策略时为 null。</summary>
        public ScriptEncodingKind? Encoding { get; }

        /// <summary>降级或人工指定等需要让用户/日志知道的说明。</summary>
        public string? Note { get; }
    }

    /// <summary>
    /// 动作决策（wiki 05 §3，02 F2.2）。
    /// 运行方式只决定"执行还是编辑"，不决定用哪个解释器/编辑器。
    /// </summary>
    public sealed class LaunchDispatcher
    {
        private AppSettings _settings;
        private readonly IActionPicker? _picker;
        private readonly IExecutablePicker? _executablePicker;
        private readonly IFileSystem _fileSystem;
        private readonly ScriptEncodingDetector _encodingDetector;
        private readonly PowerShellLocator _powerShellLocator;
        private readonly EditorLocator _editorLocator;
        private readonly Action<LaunchAction>? _onRemember;
        private readonly Action<string, LaunchAction, bool>? _onRememberScript;
        private readonly Action<string>? _onClearElevatedRule;
        private readonly Action<PowerShellEdition, string>? _onPowerShellSelected;
        private readonly ScriptRuleMatcher? _ruleMatcher;

        public LaunchDispatcher(
            AppSettings settings,
            IActionPicker? picker = null,
            IFileSystem? fileSystem = null,
            Action<LaunchAction>? onRemember = null,
            IExecutablePicker? executablePicker = null,
            Action<PowerShellEdition, string>? onPowerShellSelected = null,
            ScriptRuleMatcher? ruleMatcher = null,
            Action<string, LaunchAction, bool>? onRememberScript = null,
            Action<string>? onClearElevatedRule = null)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _picker = picker;
            _executablePicker = executablePicker;
            _fileSystem = fileSystem ?? PhysicalFileSystem.Instance;
            _encodingDetector = new ScriptEncodingDetector(_fileSystem);
            _powerShellLocator = new PowerShellLocator(_fileSystem);
            _editorLocator = new EditorLocator(_fileSystem);
            _onRemember = onRemember;
            _onPowerShellSelected = onPowerShellSelected;
            _ruleMatcher = ruleMatcher;
            _onRememberScript = onRememberScript;
            _onClearElevatedRule = onClearElevatedRule;
        }

        public DispatchDecision Decide(CommandLineOptions options)
        {
            if (options.Errors.Count > 0)
            {
                return new DispatchDecision(
                    LaunchAction.Cancel,
                    null,
                    ExitCodes.InvalidArguments,
                    string.Join("；", options.Errors));
            }

            if (options.ShowHelp)
            {
                return new DispatchDecision(LaunchAction.Cancel, null, ExitCodes.Success, "显示帮助");
            }

            if (options.Intent == LaunchIntent.None || options.Intent == LaunchIntent.Settings)
            {
                return new DispatchDecision(LaunchAction.Cancel, null, ExitCodes.Success, "显示主界面");
            }

            var scriptPath = options.ScriptPath;
            if (string.IsNullOrWhiteSpace(scriptPath))
            {
                return new DispatchDecision(
                    LaunchAction.Cancel,
                    null,
                    ExitCodes.InvalidArguments,
                    "缺少脚本路径");
            }

            if (!_fileSystem.FileExists(scriptPath!))
            {
                return new DispatchDecision(
                    LaunchAction.Cancel,
                    scriptPath,
                    ExitCodes.FileNotFound,
                    "文件不存在：" + scriptPath);
            }

            switch (options.Intent)
            {
                case LaunchIntent.Run:
                    return new DispatchDecision(LaunchAction.Run, scriptPath, ExitCodes.Success, "显式 --run");
                case LaunchIntent.Edit:
                    return new DispatchDecision(LaunchAction.Edit, scriptPath, ExitCodes.Success, "显式 --edit");
            }

            // --ask 强制弹窗，明确不跳过规则；其余按全局设置
            if (options.Intent == LaunchIntent.Ask)
            {
                return AskUser(scriptPath!);
            }

            switch (_settings.RunMode)
            {
                case RunMode.Run:
                    // “执行模式下也提示”：低版本脚本仍弹选择窗，让用户决定是否升级。
                    if (ShouldPromptForUpgrade(scriptPath!))
                    {
                        return AskUser(scriptPath!);
                    }

                    // 已标记「以后都以管理员运行」的脚本，在执行模式下也沿用提权，不弹窗
                    var runElevated = HasElevatedRule(scriptPath!);
                    return new DispatchDecision(
                        LaunchAction.Run,
                        scriptPath,
                        ExitCodes.Success,
                        runElevated ? "运行方式=执行（规则要求管理员权限）" : "运行方式=执行",
                        elevated: runElevated);
                case RunMode.Edit:
                    return new DispatchDecision(LaunchAction.Edit, scriptPath, ExitCodes.Success, "运行方式=编辑");
                default:
                    // Ask 模式：先查 rule.txt，命中直接分发，未命中才弹窗；
                    // 带管理员偏好的规则仍打开选择窗，让「以后都以管理员运行」默认勾选并显示。
                    if (_ruleMatcher is not null
                        && _ruleMatcher.TryMatch(scriptPath!, _settings, out var rule, out var matchedBy)
                        && rule is not null)
                    {
                        if (!rule.Elevated)
                        {
                            var ruleReason = "命中脚本规则（" + (matchedBy ?? "文件路径") + "）：" + rule.Path;
                            DiagnosticsLog.Info(ruleReason + " → " + rule.Action);
                            return new DispatchDecision(rule.Action, scriptPath, ExitCodes.Success, ruleReason);
                        }

                        DiagnosticsLog.Info(
                            "命中管理员规则（" + (matchedBy ?? "文件路径") + "）：" + rule.Path
                            + " → 打开选择窗并默认勾选管理员选项");
                    }

                    return AskUser(scriptPath!);
            }
        }

        private DispatchDecision AskUser(string scriptPath)
        {
            if (_picker is null)
            {
                return new DispatchDecision(
                    LaunchAction.Cancel,
                    scriptPath,
                    ExitCodes.NoInteractiveDesktop,
                    "缺少选择窗实现（无交互桌面）");
            }

            var elevatedByRule = HasElevatedRule(scriptPath);
            var result = _picker.Pick(
                new PickRequest(scriptPath, PreviewPowerShell(scriptPath), _settings, elevatedByRule));
            if (result is null)
            {
                return new DispatchDecision(
                    LaunchAction.Cancel,
                    scriptPath,
                    ExitCodes.NoInteractiveDesktop,
                    "选择窗创建失败");
            }

            if (result.Action == LaunchAction.Cancel)
            {
                DiagnosticsLog.Info("用户在 Ask 弹窗选择取消, script=" + scriptPath);
                return new DispatchDecision(LaunchAction.Cancel, scriptPath, ExitCodes.Success, "用户取消");
            }

            var reason = result.Action == LaunchAction.Run ? "用户选择执行" : "用户选择编辑";
            if (result.Remember)
            {
                // "以后都这样处理（不再询问）"：交给宿主改全局 RunMode（wiki 05 §5）
                _onRemember?.Invoke(result.Action);
                reason += "（记住选择）";
            }

            var rememberElevated = result.AlwaysElevate && result.Action == LaunchAction.Run;
            if (result.RememberForScript || rememberElevated)
            {
                // "仅此脚本" / "以后都以管理员运行"：交给宿主按当前判断标准写 rule.txt
                _onRememberScript?.Invoke(scriptPath, result.Action, rememberElevated);
                reason += rememberElevated ? "（记住此脚本·管理员权限）" : "（记住此脚本）";
            }
            else if (elevatedByRule && result.Action == LaunchAction.Run)
            {
                // 取消勾选「以后都以管理员运行」：清除之前写入的管理员规则
                _onClearElevatedRule?.Invoke(scriptPath);
                reason += "（清除管理员偏好）";
            }

            // 管理员执行需要设置里显式允许，否则忽略选择窗的请求
            var elevated = (result.Elevated || rememberElevated)
                && result.Action == LaunchAction.Run
                && _settings.AllowElevatedRun;
            if (elevated)
            {
                reason += "（管理员权限）";
            }

            // 拖入的参数只随“执行”传入；编辑动作忽略
            var arguments = result.Action == LaunchAction.Run
                ? result.Arguments
                : Array.Empty<string>();
            if (arguments.Count > 0)
            {
                reason += "（参数 " + arguments.Count + " 项）";
            }

            return new DispatchDecision(
                result.Action,
                scriptPath,
                ExitCodes.Success,
                reason,
                result.Upgrade,
                elevated,
                arguments);
        }

        /// <summary>rule.txt 中该脚本是否已标记「以后都以管理员运行」。</summary>
        private bool HasElevatedRule(string scriptPath) =>
            _ruleMatcher is not null
            && _ruleMatcher.TryMatch(scriptPath, _settings, out var rule, out _)
            && rule?.Elevated == true;

        /// <summary>
        /// 执行模式下的升级提示条件：两个开关都开启、脚本预判为 PS5 模式，且 PS7 可用。
        /// 开关关闭或找不到 PS7 时保持原有“直接执行”行为。
        /// </summary>
        private bool ShouldPromptForUpgrade(string scriptPath)
        {
            if (!_settings.UpgradeAndRunEnabled || !_settings.UpgradeInRunModeEnabled)
            {
                return false;
            }

            var preview = PreviewPowerShell(scriptPath);
            return preview.Edition == PowerShellEdition.Ps5
                && Locate(PowerShellEdition.Ps7) is not null;
        }

        /// <summary>
        /// 升级并运行时解析 PS7：优先使用已配置/自动探测到的 pwsh.exe，
        /// 缺失时沿用人工指定流程。
        /// </summary>
        public PowerShellResolution? ResolvePowerShellForUpgrade(string scriptPath)
        {
            var encoding = SafeDetectEncoding(scriptPath);
            var target = Locate(PowerShellEdition.Ps7);
            if (target is not null)
            {
                return new PowerShellResolution(target, PowerShellEdition.Ps7, encoding);
            }

            return AskForPowerShell(PowerShellEdition.Ps7, encoding);
        }

        /// <summary>
        /// 解析执行程序（wiki 07 §5 / §6）。
        /// 固定策略缺失 → 人工指定；自动策略缺失 → 降级到另一侧并给出说明；两侧都缺 → 返回 null。
        /// </summary>
        public PowerShellResolution? ResolvePowerShell(string scriptPath)
        {
            ScriptEncodingKind? encoding = null;
            PowerShellEdition edition;

            switch (_settings.PowerShellPolicy)
            {
                case PowerShellPolicy.Ps5:
                    edition = PowerShellEdition.Ps5;
                    break;
                case PowerShellPolicy.Ps7:
                    edition = PowerShellEdition.Ps7;
                    break;
                default:
                    encoding = SafeDetectEncoding(scriptPath);
                    edition = encoding == ScriptEncodingKind.Ansi
                        ? PowerShellEdition.Ps5
                        : PowerShellEdition.Ps7;
                    break;
            }

            var target = Locate(edition);
            if (target is null)
            {
                if (_settings.PowerShellPolicy == PowerShellPolicy.Auto)
                {
                    // 自动模式允许降级：能用但可能乱码，必须给出明确提示（wiki 07 §5）
                    var fallback = edition == PowerShellEdition.Ps5
                        ? PowerShellEdition.Ps7
                        : PowerShellEdition.Ps5;
                    var fallbackTarget = Locate(fallback);
                    if (fallbackTarget is not null)
                    {
                        var wanted = edition == PowerShellEdition.Ps5 ? "PS5" : "PS7";
                        var actual = fallback == PowerShellEdition.Ps5 ? "PS5" : "PS7";
                        return new PowerShellResolution(
                            fallbackTarget,
                            fallback,
                            encoding,
                            "按编码应选 " + wanted + "，但未找到；已降级为 " + actual + "，中文可能乱码。");
                    }

                    return null;
                }

                // 固定策略缺失：必须让用户人工指定，不能静默换成另一个版本
                return AskForPowerShell(edition, encoding);
            }

            return new PowerShellResolution(target, edition, encoding);
        }

        /// <summary>
        /// 只读预判执行程序，供选择窗标识"将用 PowerShell 5 还是 7"。
        /// 不弹人工指定框、不改设置、不启动进程，因此可在用户尚未决定执行前安全调用。
        /// 选择规则与 <see cref="ResolvePowerShell"/> 保持一致（含自动模式的降级判断）。
        /// </summary>
        public PowerShellPreview PreviewPowerShell(string scriptPath)
        {
            ScriptEncodingKind? encoding = null;
            PowerShellEdition edition;

            switch (_settings.PowerShellPolicy)
            {
                case PowerShellPolicy.Ps5:
                    edition = PowerShellEdition.Ps5;
                    break;
                case PowerShellPolicy.Ps7:
                    edition = PowerShellEdition.Ps7;
                    break;
                default:
                    encoding = SafeDetectEncoding(scriptPath);
                    edition = encoding == ScriptEncodingKind.Ansi
                        ? PowerShellEdition.Ps5
                        : PowerShellEdition.Ps7;
                    break;
            }

            var target = Locate(edition);
            if (target is not null)
            {
                return new PowerShellPreview(
                    edition,
                    target.ExecutablePath,
                    encoding,
                    _settings.PowerShellPolicy,
                    false,
                    null);
            }

            if (_settings.PowerShellPolicy == PowerShellPolicy.Auto)
            {
                var fallback = edition == PowerShellEdition.Ps5
                    ? PowerShellEdition.Ps7
                    : PowerShellEdition.Ps5;
                var fallbackTarget = Locate(fallback);
                if (fallbackTarget is not null)
                {
                    var wanted = edition == PowerShellEdition.Ps5 ? "PS5" : "PS7";
                    var actual = fallback == PowerShellEdition.Ps5 ? "PS5" : "PS7";
                    return new PowerShellPreview(
                        fallback,
                        fallbackTarget.ExecutablePath,
                        encoding,
                        _settings.PowerShellPolicy,
                        true,
                        "按编码应选 " + wanted + "，但未找到；执行时将降级为 " + actual + "，中文可能乱码。");
                }

                return new PowerShellPreview(
                    edition,
                    null,
                    encoding,
                    _settings.PowerShellPolicy,
                    true,
                    "未找到可用的 PowerShell，执行时将无法启动。");
            }

            return new PowerShellPreview(
                edition,
                null,
                encoding,
                _settings.PowerShellPolicy,
                false,
                "未找到 " + EditionName(edition) + "，执行时将提示你指定路径。");
        }

        private PowerShellResolution? AskForPowerShell(PowerShellEdition edition, ScriptEncodingKind? encoding)
        {
            if (_executablePicker is null)
            {
                DiagnosticsLog.Error("未找到 " + EditionName(edition) + "，且当前环境无法弹出文件选择框。");
                return null;
            }

            DiagnosticsLog.Info("未找到 " + EditionName(edition) + "，请求用户人工指定。");
            var chosen = _executablePicker.PickPowerShell(edition);
            if (string.IsNullOrWhiteSpace(chosen) || !_fileSystem.FileExists(chosen!))
            {
                DiagnosticsLog.Error("用户取消指定，或所选路径无效。");
                return null;
            }

            // 更新内存中的设置快照，使本次立即生效；持久化由宿主回调完成
            _settings = edition == PowerShellEdition.Ps5
                ? _settings with { CustomPs5Path = chosen }
                : _settings with { CustomPs7Path = chosen };
            _onPowerShellSelected?.Invoke(edition, chosen!);

            var target = new PowerShellTarget(edition, chosen!, "UserSelected");
            return new PowerShellResolution(
                target,
                edition,
                encoding,
                "已使用人工指定的 " + EditionName(edition) + " 路径，并写入设置。");
        }

        private static string EditionName(PowerShellEdition edition) =>
            edition == PowerShellEdition.Ps5 ? "Windows PowerShell 5.1" : "PowerShell 7+";

        public EditorDefinition? ResolveEditor()
        {
            return _editorLocator.Resolve(_settings.CustomEditorPath);
        }

        private PowerShellTarget? Locate(PowerShellEdition edition)
        {
            var custom = edition == PowerShellEdition.Ps5
                ? _settings.CustomPs5Path
                : _settings.CustomPs7Path;
            return _powerShellLocator.Locate(edition, custom);
        }

        private ScriptEncodingKind SafeDetectEncoding(string scriptPath)
        {
            try
            {
                return _encodingDetector.Detect(scriptPath);
            }
            catch (IOException)
            {
                return ScriptEncodingKind.Unknown;
            }
            catch (UnauthorizedAccessException)
            {
                return ScriptEncodingKind.Unknown;
            }
        }
    }
}

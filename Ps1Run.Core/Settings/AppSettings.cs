namespace Ps1Run.Core.Settings
{
    /// <summary>运行方式三态（wiki 01 §3 R2、05 §3）。</summary>
    public enum RunMode
    {
        Run = 0,
        Edit = 1,
        Ask = 2,
    }

    /// <summary>执行程序策略三态（wiki 07 §1）。</summary>
    public enum PowerShellPolicy
    {
        Ps5 = 0,
        Ps7 = 1,
        Auto = 2,
    }

    /// <summary>
    /// 用户设置模型。
    /// 默认运行方式取 Ask：双击未知脚本直接执行有风险（wiki 01 §3 R2）。
    /// </summary>
    public sealed record AppSettings
    {
        public RunMode RunMode { get; init; } = RunMode.Ask;

        public PowerShellPolicy PowerShellPolicy { get; init; } = PowerShellPolicy.Auto;

        public string? CustomPs5Path { get; init; }

        public string? CustomPs7Path { get; init; }

        public string? CustomEditorPath { get; init; }

        /// <summary>
        /// 升级并运行：运行 PS5 模式的低版本脚本时，在选择窗提供升级选项。
        /// 默认关闭，只有显式开启后才会出现该选项。
        /// </summary>
        public bool UpgradeAndRunEnabled { get; init; }

        /// <summary>
        /// 执行模式下也提示：运行方式为“执行”时，遇到 PS5 模式的低版本脚本仍弹选择窗。
        /// 仅在 <see cref="UpgradeAndRunEnabled"/> 开启时生效。
        /// </summary>
        public bool UpgradeInRunModeEnabled { get; init; }

        /// <summary>
        /// 允许以管理员权限运行脚本：开启后，选择窗中按住 Ctrl 执行会走 UAC 提升。
        /// 默认关闭，避免无意中把脚本提升到管理员。
        /// </summary>
        public bool AllowElevatedRun { get; init; }

        /// <summary>脚本规则匹配标准：文件路径始终参与匹配，以下三项可配置。</summary>
        public bool RuleMatchSize { get; init; } = true;

        public bool RuleMatchModifiedTime { get; init; } = true;

        public bool RuleMatchHash { get; init; }

        public static AppSettings Default { get; } = new AppSettings();
    }
}

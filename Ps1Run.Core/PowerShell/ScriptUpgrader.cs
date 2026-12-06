using System;
using System.Globalization;
using System.IO;
using System.Text;
using Ps1Run.Core.Infrastructure;

namespace Ps1Run.Core.PowerShell
{
    /// <summary>脚本升级方式：不升级 / 仅本次临时升级 / 彻底升级。</summary>
    public enum ScriptUpgradeMode
    {
        None = 0,
        Temporary = 1,
        Permanent = 2,
    }

    /// <summary>升级结果。备份路径仅在确有编码转换时存在，供临时升级结束后还原。</summary>
    public sealed class ScriptUpgradeResult
    {
        public ScriptUpgradeResult(bool converted, string? backupPath, string? error)
        {
            Converted = converted;
            BackupPath = backupPath;
            Error = error;
        }

        /// <summary>是否实际改写了脚本文件；脚本本来就是 PS7 兼容编码时为 false。</summary>
        public bool Converted { get; }

        /// <summary>原文件备份路径；无转换时为 null。</summary>
        public string? BackupPath { get; }

        /// <summary>失败原因；成功或无转换时为 null。</summary>
        public string? Error { get; }
    }

    /// <summary>
    /// 把 ANSI/GBK 编码的 PS5 脚本升级为 UTF-8（带 BOM），使 PowerShell 7 能正确读取中文。
    /// 不做语法层面的改写，只处理编码；已经是 UTF-8 / UTF-16 的文件保持原样。
    /// </summary>
    public static class ScriptUpgrader
    {
        /// <summary>
        /// 按指定方式升级脚本编码。
        /// Temporary 备份到临时目录，供运行结束后还原；Permanent 备份到脚本同目录并保留。
        /// </summary>
        public static ScriptUpgradeResult Upgrade(string scriptPath, ScriptUpgradeMode mode)
        {
            if (mode == ScriptUpgradeMode.None)
            {
                return new ScriptUpgradeResult(false, null, null);
            }

            try
            {
                var encoding = new ScriptEncodingDetector().Detect(scriptPath);
                if (encoding != ScriptEncodingKind.Ansi)
                {
                    // 已是 UTF-8 / UTF-16 等 PS7 可直接读取的编码，无需改写文件。
                    DiagnosticsLog.Info(
                        "脚本无需转换编码：" + scriptPath + " encoding=" + encoding);
                    return new ScriptUpgradeResult(false, null, null);
                }

                var ansi = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
                var originalBytes = File.ReadAllBytes(scriptPath);
                var text = ansi.GetString(originalBytes);

                var backupPath = mode == ScriptUpgradeMode.Permanent
                    ? scriptPath + ".bak." + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                    : Path.Combine(
                        Path.GetTempPath(),
                        "ps1run-upgrade-" + Guid.NewGuid().ToString("N") + ".bak");

                File.Copy(scriptPath, backupPath, overwrite: true);
                File.WriteAllText(scriptPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

                DiagnosticsLog.Info(
                    "脚本编码已升级：" + scriptPath
                    + " ANSI → UTF-8 BOM"
                    + " 模式=" + mode
                    + " 备份=" + backupPath);
                return new ScriptUpgradeResult(true, backupPath, null);
            }
            catch (IOException ex)
            {
                DiagnosticsLog.Error("脚本编码升级失败：" + scriptPath + " → " + ex.Message, ex);
                return new ScriptUpgradeResult(false, null, ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                DiagnosticsLog.Error("脚本编码升级失败：" + scriptPath + " → " + ex.Message, ex);
                return new ScriptUpgradeResult(false, null, ex.Message);
            }
            catch (NotSupportedException ex)
            {
                DiagnosticsLog.Error("脚本编码升级失败：" + scriptPath + " → " + ex.Message, ex);
                return new ScriptUpgradeResult(false, null, ex.Message);
            }
        }

        /// <summary>临时升级结束后用备份还原原文件；还原失败时保留备份并记录日志。</summary>
        public static void Restore(string scriptPath, string? backupPath)
        {
            if (string.IsNullOrEmpty(backupPath) || !File.Exists(backupPath))
            {
                return;
            }

            try
            {
                File.Copy(backupPath, scriptPath, overwrite: true);
                File.Delete(backupPath);
                DiagnosticsLog.Info("脚本已还原为原始编码：" + scriptPath);
            }
            catch (IOException ex)
            {
                DiagnosticsLog.Error(
                    "脚本还原失败，请从备份手动恢复：" + scriptPath + " 备份=" + backupPath
                    + " → " + ex.Message,
                    ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                DiagnosticsLog.Error(
                    "脚本还原失败，请从备份手动恢复：" + scriptPath + " 备份=" + backupPath
                    + " → " + ex.Message,
                    ex);
            }
        }
    }
}

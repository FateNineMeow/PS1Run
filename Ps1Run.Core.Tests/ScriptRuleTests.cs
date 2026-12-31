using System;
using System.IO;
using System.Text;
using Ps1Run.Core.Dispatch;
using Ps1Run.Core.Rules;
using Ps1Run.Core.Settings;
using Ps1Run.Core.Infrastructure;

namespace Ps1Run.Core.Tests
{
    internal static class ScriptRuleTests
    {
        public static void RunAll()
        {
            StoresSixColumns();
            LoadsLegacyFiveColumns();
            ElevatedRuleRoundTrip();
            DispatcherPersistsElevationPreference();
            UpsertAndRemove();
            SkipsBrokenLines();
            MatchesByPathCaseInsensitive();
            ShortCircuitsOnSizeAndTime();
            MatchesWithHashEnabled();
            IgnoresDisabledCriteria();
            ValidatesPathAndExistence();
        }

        private static string NewTempDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ps1run-rule-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void StoresSixColumns()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\one.ps1";
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host 1"),
                new DateTime(2026, 11, 26, 3, 0, 0, DateTimeKind.Utc));

            var rule = ScriptRuleFingerprint.Create(path, LaunchAction.Run, AppSettings.Default, fs);
            ScriptRuleStore.Save(ruleFile, new[] { rule });

            var lines = File.ReadAllLines(ruleFile);
            Assert.Equal(2, lines.Length, "表头 + 一条规则");
            Assert.Equal(ScriptRuleStore.Header, lines[0], "表头应为 6 列");
            Assert.True(lines[1].EndsWith("|0|0", StringComparison.Ordinal), "HASH 与管理员默认写 0");

            var loaded = ScriptRuleStore.Load(ruleFile);
            Assert.Equal(1, loaded.Count, "应读回一条规则");
            Assert.Equal(path, loaded[0].Path, "路径应往返一致");
            Assert.Equal(LaunchAction.Run, loaded[0].Action, "动作应往返一致");
            Assert.Equal(rule.Size, loaded[0].Size, "大小应往返一致");
            Assert.True(!loaded[0].Elevated, "默认不应标记管理员运行");
        }

        private static void LoadsLegacyFiveColumns()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var path = @"C:\scripts\legacy.ps1";
            File.WriteAllText(ruleFile,
                "文件路径|动作|文件大小|修改时间|文件HASH\r\n"
                + path + "|Run|12|0|0\r\n",
                new UTF8Encoding(false));

            var rules = ScriptRuleStore.Load(ruleFile);
            Assert.Equal(1, rules.Count, "旧 5 列规则应能正常读取");
            Assert.Equal(path, rules[0].Path, "旧规则路径应正确");
            Assert.True(!rules[0].Elevated, "旧规则管理员偏好应为 false");

            ScriptRuleStore.Save(ruleFile, rules);
            var lines = File.ReadAllLines(ruleFile);
            Assert.Equal(ScriptRuleStore.Header, lines[0], "保存后表头升级为 6 列");
            Assert.True(lines[1].EndsWith("|0|0", StringComparison.Ordinal), "保存后补上管理员列");
        }

        private static void ElevatedRuleRoundTrip()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\admin.ps1";
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host admin"));

            var rule = ScriptRuleFingerprint.Create(
                path, LaunchAction.Run, AppSettings.Default, fs, elevated: true);
            ScriptRuleStore.Upsert(rule, ruleFile);

            var lines = File.ReadAllLines(ruleFile);
            Assert.True(lines[1].EndsWith("|1", StringComparison.Ordinal), "管理员规则末列应写 1");

            var loaded = ScriptRuleStore.Load(ruleFile);
            Assert.Equal(1, loaded.Count, "应读回一条规则");
            Assert.True(loaded[0].Elevated, "管理员偏好应往返一致");

            var matcher = new ScriptRuleMatcher(fs, ruleFile);
            Assert.True(matcher.TryMatch(path, AppSettings.Default, out var matched, out _),
                "管理员规则仍应能命中指纹");
            Assert.True(matched!.Elevated, "命中结果应保留管理员偏好");

            var refreshed = ScriptRuleFingerprint.Refresh(matched, AppSettings.Default with { RuleMatchSize = false }, fs);
            Assert.True(refreshed.Elevated, "刷新指纹时不应丢失管理员偏好");
        }

        private static void DispatcherPersistsElevationPreference()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\always-admin.ps1";
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host admin"));

            var settings = AppSettings.Default with { AllowElevatedRun = true };
            var picker = new DelegatePicker();
            string? rememberedPath = null;
            LaunchAction rememberedAction = LaunchAction.Cancel;
            var rememberedElevated = false;
            var clearedPath = string.Empty;

            LaunchDispatcher NewDispatcher() => new LaunchDispatcher(
                settings,
                picker,
                fs,
                ruleMatcher: new ScriptRuleMatcher(fs, ruleFile),
                onRememberScript: (p, a, e) =>
                {
                    rememberedPath = p;
                    rememberedAction = a;
                    rememberedElevated = e;
                    ScriptRuleStore.Upsert(
                        ScriptRuleFingerprint.Create(p, a, settings, fs, elevated: e), ruleFile);
                },
                onClearElevatedRule: p =>
                {
                    clearedPath = p;
                    var normalized = ScriptRuleFingerprint.Normalize(p);
                    foreach (var rule in ScriptRuleStore.Load(ruleFile))
                    {
                        if (string.Equals(rule.Path, normalized, StringComparison.OrdinalIgnoreCase) && rule.Elevated)
                        {
                            ScriptRuleStore.Remove(rule.Path, ruleFile);
                        }
                    }
                });

            // 第一次：勾选「以后都以管理员运行」并点击执行 → 写入 rule.txt 且本次提权
            picker.NextResult = rules => new PickResult(
                LaunchAction.Run, false, false, elevated: false, alwaysElevate: true);
            var decision = NewDispatcher().Decide(CommandLineOptions.Parse(new[] { path }));
            Assert.Equal(LaunchAction.Run, decision.Action, "第一次应选择执行");
            Assert.True(decision.Elevated, "勾选管理员选项后应提权执行");
            Assert.Equal(path, rememberedPath, "应回调写入 rule.txt");
            Assert.Equal(LaunchAction.Run, rememberedAction, "写入的动作应为执行");
            Assert.True(rememberedElevated, "写入的管理员列应为 true");

            // 第二次：命中管理员规则 → 不跳过弹窗，选择窗带出默认勾选状态
            picker.NextResult = rules => new PickResult(
                LaunchAction.Run, false, false, elevated: false, alwaysElevate: rules.ElevatedByRule);
            decision = NewDispatcher().Decide(CommandLineOptions.Parse(new[] { path }));
            Assert.Equal(LaunchAction.Run, decision.Action, "第二次仍由选择窗决定动作");
            Assert.True(picker.LastRequest!.ElevatedByRule, "选择窗应收到默认勾选管理员选项的标记");
            Assert.True(decision.Elevated, "默认勾选状态下直接执行也应提权");

            // 第三次：取消勾选管理员选项 → 清除规则，下次不再默认显示
            picker.NextResult = rules => new PickResult(LaunchAction.Run, false, false, alwaysElevate: false);
            decision = NewDispatcher().Decide(CommandLineOptions.Parse(new[] { path }));
            Assert.True(!decision.Elevated, "取消勾选后应普通执行");
            Assert.Equal(path, clearedPath, "应清除管理员规则");
            Assert.Equal(0, ScriptRuleStore.Load(ruleFile).Count, "清除后 rule.txt 应无规则");

            // 第四次：选择窗不再收到默认勾选标记
            picker.NextResult = rules => new PickResult(LaunchAction.Run, false, false);
            NewDispatcher().Decide(CommandLineOptions.Parse(new[] { path }));
            Assert.True(!picker.LastRequest!.ElevatedByRule, "清除后不再默认勾选管理员选项");
        }

        private sealed class DelegatePicker : IActionPicker
        {
            public Func<PickRequest, PickResult>? NextResult { get; set; }

            public PickRequest? LastRequest { get; private set; }

            public PickResult? Pick(PickRequest request)
            {
                LastRequest = request;
                return NextResult?.Invoke(request) ?? PickResult.Cancel;
            }
        }

        private static void UpsertAndRemove()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\two.ps1";
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host 2"));

            var run = ScriptRuleFingerprint.Create(path, LaunchAction.Run, AppSettings.Default, fs);
            var edit = ScriptRuleFingerprint.Create(path, LaunchAction.Edit, AppSettings.Default, fs);
            ScriptRuleStore.Upsert(run, ruleFile);
            ScriptRuleStore.Upsert(edit, ruleFile);

            var rules = ScriptRuleStore.Load(ruleFile);
            Assert.Equal(1, rules.Count, "同一路径只保留一条规则");
            Assert.Equal(LaunchAction.Edit, rules[0].Action, "后写入的规则应覆盖旧规则");
            Assert.True(ScriptRuleStore.Remove(path, ruleFile), "删除应成功");
            Assert.Equal(0, ScriptRuleStore.Load(ruleFile).Count, "删除后应无规则");
            Assert.True(!ScriptRuleStore.Remove(path, ruleFile), "重复删除返回 false");
        }

        private static void SkipsBrokenLines()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var path = @"C:\scripts\three.ps1";
            File.WriteAllText(ruleFile,
                ScriptRuleStore.Header + "\r\n"
                + path + "|Run|12|0|0\r\n"
                + "bad|line|without|enough|columns|extra\r\n",
                new UTF8Encoding(false));

            var rules = ScriptRuleStore.Load(ruleFile);
            Assert.Equal(1, rules.Count, "坏行应被跳过");
            Assert.Equal(path, rules[0].Path, "合法行应保留");
        }

        private static void MatchesByPathCaseInsensitive()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\Four.ps1";
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host 4"));

            var rule = ScriptRuleFingerprint.Create(path, LaunchAction.Edit, AppSettings.Default, fs);
            ScriptRuleStore.Save(ruleFile, new[] { rule });

            var matcher = new ScriptRuleMatcher(fs, ruleFile);
            Assert.True(matcher.TryMatch(@"c:\SCRIPTS\four.ps1", AppSettings.Default, out var matched, out var reason),
                "路径比较应不区分大小写");
            Assert.Equal(LaunchAction.Edit, matched!.Action, "命中动作应正确");
            Assert.True(reason!.Contains("文件路径"), "命中原因应包含文件路径");
        }

        private static void ShortCircuitsOnSizeAndTime()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\five.ps1";
            var original = Encoding.UTF8.GetBytes("Write-Host 5");
            var modified = new DateTime(2026, 11, 26, 3, 0, 0, DateTimeKind.Utc);
            fs.Add(path, original, modified);

            var rule = ScriptRuleFingerprint.Create(path, LaunchAction.Run, AppSettings.Default, fs);
            ScriptRuleStore.Save(ruleFile, new[] { rule });
            var matcher = new ScriptRuleMatcher(fs, ruleFile);

            Assert.True(matcher.TryMatch(path, AppSettings.Default, out _, out _), "原始文件应命中");

            // 仅大小变化
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host 5 -- longer"), modified);
            Assert.True(!matcher.TryMatch(path, AppSettings.Default, out _, out _), "大小不符不应命中");

            // 大小恢复、修改时间变化
            fs.Add(path, original, modified.AddMinutes(1));
            Assert.True(!matcher.TryMatch(path, AppSettings.Default, out _, out _), "修改时间不符不应命中");
        }

        private static void MatchesWithHashEnabled()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\six.ps1";
            var modified = new DateTime(2026, 11, 26, 4, 0, 0, DateTimeKind.Utc);
            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host 6"), modified);

            var settings = AppSettings.Default with { RuleMatchHash = true };
            var rule = ScriptRuleFingerprint.Create(path, LaunchAction.Edit, settings, fs);
            Assert.True(rule.Hash.Length == 64, "HASH 应为 SHA-256");
            ScriptRuleStore.Save(ruleFile, new[] { rule });

            var matcher = new ScriptRuleMatcher(fs, ruleFile);
            Assert.True(matcher.TryMatch(path, settings, out _, out var reason), "HASH 一致应命中");
            Assert.True(reason!.Contains("HASH"), "命中原因应含 HASH");

            fs.Add(path, Encoding.UTF8.GetBytes("Write-Host 6 changed"), modified);
            Assert.True(!matcher.TryMatch(path, settings, out _, out _), "HASH 不符不应命中");
        }

        private static void IgnoresDisabledCriteria()
        {
            var ruleFile = Path.Combine(NewTempDirectory(), "rule.txt");
            var fs = new FakeFileSystem();
            var path = @"C:\scripts\seven.ps1";
            fs.Add(path, Encoding.UTF8.GetBytes("old"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            var settings = AppSettings.Default with
            {
                RuleMatchSize = false,
                RuleMatchModifiedTime = false,
                RuleMatchHash = false,
            };
            var rule = ScriptRuleFingerprint.Create(path, LaunchAction.Run, settings, fs);
            Assert.Equal(0, rule.Size, "关闭大小时指纹写 0");
            Assert.Equal("0", rule.ModifiedTimeUtc, "关闭修改时间时指纹写 0");
            ScriptRuleStore.Save(ruleFile, new[] { rule });

            fs.Add(path, Encoding.UTF8.GetBytes("completely different content"),
                new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var matcher = new ScriptRuleMatcher(fs, ruleFile);
            Assert.True(matcher.TryMatch(path, settings, out _, out _), "关闭全部标准后仅按路径命中");
        }

        private static void ValidatesPathAndExistence()
        {
            var fs = new FakeFileSystem();
            Assert.True(!ScriptRuleFingerprint.IsPowerShellScript(@"C:\scripts\not-ps1.txt"), "非 .ps1 扩展名应被拒绝");
            Assert.True(ScriptRuleFingerprint.IsPowerShellScript(@"C:\scripts\OK.PS1"), "扩展名比较应不区分大小写");

            var threw = false;
            try
            {
                ScriptRuleFingerprint.Create(@"C:\scripts\missing.ps1", LaunchAction.Run, AppSettings.Default, fs);
            }
            catch (FileNotFoundException)
            {
                threw = true;
            }

            Assert.True(threw, "文件不存在时应拒绝生成指纹");

            threw = false;
            try
            {
                ScriptRuleFingerprint.Create(@"C:\scripts\bad.txt", LaunchAction.Run, AppSettings.Default, fs);
            }
            catch (ArgumentException)
            {
                threw = true;
            }

            Assert.True(threw, "非 .ps1 文件应拒绝生成规则");
        }
    }
}

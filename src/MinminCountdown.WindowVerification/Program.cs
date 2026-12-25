using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using MinminCountdown;

namespace MinminCountdown.WindowVerification;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        ValidationHostOptions options;
        try
        {
            options = ValidationHostOptions.Parse(args);
        }
        catch (Exception exception)
        {
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }

        return options.Mode switch
        {
            ValidationHostMode.ListFacts => RunListFacts(),
            ValidationHostMode.ValidateOnly => ValidationEntryPoint.Run(options),
            ValidationHostMode.SourceSmoke => ValidationEntryPoint.RunSourceSmoke(options),
            ValidationHostMode.StandaloneBatchA => ValidationReport.RunStandaloneBatchACli(
                options.BatchAssetRoot!,
                options.BatchGateFile),
            ValidationHostMode.StandaloneBatchB => ValidationReport.RunStandaloneBatchBCli(
                options.BatchAssetRoot!,
                options.BatchRestoreUtcIso!,
                options.BatchPopupsDoneFile,
                options.BatchGateFile),
            ValidationHostMode.StandaloneBatchC => ValidationReport.RunStandaloneBatchCCli(
                options.BatchAssetRoot!),
            ValidationHostMode.StandaloneFacts => RunStandaloneFacts(options),
            _ => throw new InvalidOperationException($"未知验证模式：{options.Mode}")
        };
    }

    private static int RunListFacts()
    {
        try
        {
            Console.Out.Write(FactRegistry.BuildManifestJson());
            return 0;
        }
        catch (Exception exception)
        {
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
    }

    private static int RunStandaloneFacts(ValidationHostOptions options)
    {
        ApplicationValidation.PrepareRuntime();
        var facts = new Dictionary<string, bool>(StringComparer.Ordinal);
        var failures = new List<string>();
        var progressPath = Environment.GetEnvironmentVariable("MINMIN_WINDOW_VERIFICATION_PROGRESS");

        void Trace(string message)
        {
            if (!string.IsNullOrWhiteSpace(progressPath))
            {
                File.AppendAllText(progressPath, $"[window-fact] {DateTimeOffset.UtcNow:o} {message}{Environment.NewLine}");
            }
        }

        void ExecuteUnit(ApplicationTheme theme, FactExecutionUnit unit)
        {
            Trace($"START {unit.UnitName}");
            try
            {
                var result = unit.Run(theme);
                facts[unit.UnitName] = result.Passed;
                Trace($"END {unit.UnitName} passed={result.Passed}");
                if (!result.Passed)
                {
                    failures.Add(result.Explanation);
                }
            }
            catch (Exception exception)
            {
                facts[unit.UnitName] = false;
                Trace($"ERROR {unit.UnitName} {exception.GetType().Name}");
                failures.Add($"{unit.Meaning}；{exception}");
            }
        }

        try
        {
            var app = new App();
            app.InitializeComponent();
            var productionStartup = typeof(App).GetMethod(
                "OnStartup",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                ?.CreateDelegate<StartupEventHandler>(app)
                ?? throw new MissingMethodException(typeof(App).FullName, "OnStartup");
            // App.xaml 的事件接线只服务生产宿主；独立 runner 加载资源后解除它，避免误进生产启动。
            app.Startup -= productionStartup;
            using var theme = new ApplicationTheme(app.Resources);
            theme.Apply();

            var selected = FactRegistry.SelectUnits(options.FactFilter, options.ShardIndex, options.ShardTotal);
            if (options.FactFilter is not null && selected.Count == 0)
            {
                failures.Add($"未找到指定独立验证事实：{options.FactFilter}");
            }

            foreach (var unit in selected)
            {
                facts[unit.UnitName] = false;
            }

            foreach (var unit in selected)
            {
                ExecuteUnit(theme, unit);
            }
        }
        catch (Exception exception)
        {
            failures.Add($"独立窗口验证宿主初始化失败：{exception}");
        }

        Console.Out.Write(JsonSerializer.Serialize(facts));
        foreach (var failure in failures)
        {
            Console.Error.WriteLine(failure);
        }

        return facts.Count > 0 && facts.Values.All(passed => passed) ? 0 : 1;
    }
}

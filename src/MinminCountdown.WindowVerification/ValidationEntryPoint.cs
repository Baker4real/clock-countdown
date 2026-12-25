using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using MinminCountdown.Core;

namespace MinminCountdown;

internal static class ValidationEntryPoint
{
    internal static int Run(ValidationHostOptions options)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (!options.ValidateOnly)
        {
            CliOutput.WriteError("System.ArgumentException: 窗口验证报告必须显式使用 --validate-only。");
            return 1;
        }

        DiagnosticLogger? logger = null;
        ValidationUnhandledExceptionHandler? unhandledExceptions = null;
        try
        {
            ApplicationValidation.PrepareRuntime();
            var app = new App();
            app.InitializeComponent();
            var productionStartup = typeof(App).GetMethod(
                "OnStartup",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                ?.CreateDelegate<StartupEventHandler>(app)
                ?? throw new MissingMethodException(typeof(App).FullName, "OnStartup");
            // The validation host loads the real application resources but never enters
            // the product Startup path or its interactive single-instance activation.
            app.Startup -= productionStartup;
            ApplicationTheme.WriteDayPalette(app.Resources);

            var applicationRoot = ApplicationPaths.ResolveApplicationRoot();
            var diagnosticPath = options.DiagnosticLogPath ??
                                 Path.Combine(applicationRoot, "logs", "application.jsonl");
            logger = new DiagnosticLogger(diagnosticPath);
            logger.Info("ProcessStarted");
            unhandledExceptions = new ValidationUnhandledExceptionHandler(app, logger);
            var settingsPath = options.SettingsFile ?? Path.Combine(applicationRoot, "settings.json");
            var settingsExisted = File.Exists(settingsPath);
            var settingsBytes = settingsExisted ? File.ReadAllBytes(settingsPath) : null;
            var settingsMigrated = false;
            try
            {
                if (options.ExerciseFatalDiagnostic)
                {
                    throw new InvalidOperationException("Synthetic fatal diagnostic probe.");
                }

                var report = ApplicationValidation.Run(
                    options, applicationRoot, logger, app.Resources, unhandledExceptions);
                if (unhandledExceptions.FatalExitRequested)
                {
                    return 1;
                }
                settingsMigrated =
                    report.TryGetValue("SettingsWereMigrated", out var migratedValue) &&
                    migratedValue is true;
                CliOutput.WriteJson(report);
                logger.Info("ValidationCompleted");
                return 0;
            }
            finally
            {
                // Ordinary reports restore the original bytes. Explicit note/tag
                // exercises keep their persistence writes, and migration keeps the
                // canonical rewritten settings instead of restoring legacy bytes.
                if (settingsBytes is not null &&
                    !options.ExerciseNoteAdd &&
                    !options.ExerciseTagInteractions &&
                    !settingsMigrated)
                {
                    // The negative fixture uses a real sharing violation, not a
                    // synthetic throw, and the outermost catch still owns the failure.
                    using FileStream? restoreFailureLock = options.ExerciseRestoreWriteFailure
                        ? new FileStream(settingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                        : null;
                    File.WriteAllBytes(settingsPath, settingsBytes);
                }
            }
        }
        catch (SettingsRecoveryDeclinedException exception)
        {
            logger?.Info("SettingsRecoveryDeclinedExit");
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
        catch (SettingsRecoveryException exception)
        {
            logger?.Warning("SettingsRecoveryAborted");
            SettingsRecoveryFailurePresentation.TryPresent(
                exception,
                SettingsRecoveryWindow.ShowFailure);
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
        catch (Exception) when (unhandledExceptions?.FatalExitRequested == true)
        {
            // The runner-local Dispatcher handler already logged and wrote stderr.
            return 1;
        }
        catch (Exception exception)
        {
            logger?.Error("FatalUnhandledException", exception);
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
        finally
        {
            unhandledExceptions?.Dispose();
        }
    }

    internal static int RunSourceSmoke(ValidationHostOptions options)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (!options.SourceSmoke)
        {
            CliOutput.WriteError("System.ArgumentException: 源码冒烟必须显式使用 --source-smoke。");
            return 1;
        }

        DiagnosticLogger? logger = null;
        ValidationUnhandledExceptionHandler? unhandledExceptions = null;
        try
        {
            ApplicationValidation.PrepareRuntime();
            var app = new App();
            app.InitializeComponent();
            var productionStartup = typeof(App).GetMethod(
                "OnStartup",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                ?.CreateDelegate<StartupEventHandler>(app)
                ?? throw new MissingMethodException(typeof(App).FullName, "OnStartup");
            app.Startup -= productionStartup;
            ApplicationTheme.WriteDayPalette(app.Resources);

            var applicationRoot = ApplicationPaths.ResolveApplicationRoot();
            var settingsPath = ApplicationValidation.ResolveSettingsPath(options, applicationRoot);
            if (File.Exists(settingsPath))
            {
                throw new InvalidOperationException($"--source-smoke 要求空设置临时路径，但文件已存在：{settingsPath}");
            }

            var diagnosticPath = options.DiagnosticLogPath ??
                                 Path.Combine(applicationRoot, "logs", "application.jsonl");
            logger = new DiagnosticLogger(diagnosticPath);
            logger.Info("ProcessStarted");
            unhandledExceptions = new ValidationUnhandledExceptionHandler(app, logger);

            var report = ApplicationValidation.RunSourceSmoke(
                options,
                applicationRoot,
                logger,
                app.Resources,
                unhandledExceptions);
            if (unhandledExceptions.FatalExitRequested)
            {
                return 1;
            }

            var commandArgs = Environment.GetCommandLineArgs();
            var runnerPath = commandArgs.Length > 0 && File.Exists(commandArgs[0])
                ? Path.GetFullPath(commandArgs[0])
                : Path.GetFullPath(Environment.ProcessPath ?? string.Empty);
            var productDllCandidate = Path.Combine(
                Path.GetDirectoryName(runnerPath) ?? AppContext.BaseDirectory,
                "MinminCountdown.dll");
            var productPath = File.Exists(productDllCandidate)
                ? Path.GetFullPath(productDllCandidate)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "MinminCountdown.dll"));

            var enriched = new Dictionary<string, object?>(report, StringComparer.Ordinal)
            {
                ["RunnerAssemblyPath"] = runnerPath,
                ["RunnerAssemblySha256"] = ComputeFileSha256(runnerPath),
                ["ProductAssemblyPath"] = productPath,
                ["ProductAssemblySha256"] = File.Exists(productPath) ? ComputeFileSha256(productPath) : null,
                ["EmptySettingsConserved"] = !File.Exists(settingsPath)
            };
            if (enriched["EmptySettingsConserved"] is not true)
            {
                throw new InvalidOperationException($"--source-smoke 意外写入了空设置文件：{settingsPath}");
            }

            CliOutput.WriteJson(enriched);
            logger.Info("SourceSmokeCompleted");
            return 0;
        }
        catch (Exception) when (unhandledExceptions?.FatalExitRequested == true)
        {
            return 1;
        }
        catch (Exception exception)
        {
            logger?.Error("FatalUnhandledException", exception);
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
        finally
        {
            unhandledExceptions?.Dispose();
        }
    }

    private static string ComputeFileSha256(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}

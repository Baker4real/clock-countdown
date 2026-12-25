# Countdown.Core.Tests.ps1 的 MainDomain 分段：入口按开关点源执行，共用入口的参数、断言函数与已建立的状态，不单独运行。

# #218 悬浮窗底部状态解析（纯函数 seam）：直接编译现役 src\MinminCountdown\FloatingBottomStatus.cs，
# 覆盖 月薪 >0 / =0 与 日历就绪 / 加载中 / 未就绪 的组合；日历未就绪必须返回说明影响范围与
# 恢复方式的新文案，而不是旧状态文本或鼓励文案。
$holidayUnavailableCopy = '节假日安排未就绪：距离下班和今日已赚暂不可用，联网后自动恢复'
$floatingBottomStatusSource = [System.IO.File]::ReadAllText(
    (Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingBottomStatus.cs'),
    [System.Text.Encoding]::UTF8)
# Apply 的参数是应用内的 InteractiveStatusTextBlock 与 SilentTextBlock。这里只验证 Resolve，
# 编进仅承载 Apply 所需成员的同名类型，避免把整份 UiControls 拉进这个纯函数编译。
$floatingBottomStatusPeerStub = @"
internal sealed class InteractiveStatusTextBlock : System.Windows.Controls.TextBlock
{
    internal bool IsInvokable { get; set; }
    internal void UpdatePrivacyHint() { }
}

internal sealed class SilentTextBlock : System.Windows.Controls.TextBlock
{
}

"@
$floatingBottomStatusCompileSource = [regex]::Replace(
    $floatingBottomStatusSource,
    'namespace MinminCountdown;\r?\n',
    { param($match) $match.Value + $floatingBottomStatusPeerStub },
    1)
Import-Module (Join-Path $PSScriptRoot 'tools\Countdown.BuildPreflight.psm1') -Force
$floatingBottomStatusDotnet = (Resolve-CountdownBuildDotnet -RepositoryRoot $PSScriptRoot).Path
$floatingBottomStatusDotnetRoot = Split-Path -Parent $floatingBottomStatusDotnet
$netCoreRefPackRoot = Join-Path $floatingBottomStatusDotnetRoot 'packs\Microsoft.NETCore.App.Ref'
$windowsDesktopRefPackRoot = Join-Path $floatingBottomStatusDotnetRoot 'packs\Microsoft.WindowsDesktop.App.Ref'
$netCoreRefPack = Join-Path $netCoreRefPackRoot (
    Get-ChildItem -LiteralPath $netCoreRefPackRoot -Directory |
        Sort-Object { [version] $_.Name } -Descending |
        Select-Object -First 1 -ExpandProperty Name)
$windowsDesktopRefPack = Join-Path $windowsDesktopRefPackRoot (
    Get-ChildItem -LiteralPath $windowsDesktopRefPackRoot -Directory |
        Sort-Object { [version] $_.Name } -Descending |
        Select-Object -First 1 -ExpandProperty Name)
$floatingBottomStatusRefs = @(
    Get-ChildItem -LiteralPath (Join-Path $netCoreRefPack 'ref\net10.0') -Filter '*.dll' -File |
        ForEach-Object { $_.FullName }
) + @(
    'PresentationFramework.dll', 'PresentationCore.dll', 'WindowsBase.dll', 'System.Xaml.dll' |
        ForEach-Object { Join-Path $windowsDesktopRefPack "ref\net10.0\$_" }
)
$compiledBottomStatusTypes = Add-Type -TypeDefinition ("using System;`n" + $floatingBottomStatusCompileSource) `
    -ReferencedAssemblies $floatingBottomStatusRefs -IgnoreWarnings -PassThru
$floatingBottomStatusType = @($compiledBottomStatusTypes |
    Where-Object { $_.FullName -eq 'MinminCountdown.FloatingBottomStatus' })[0]
Assert-Equal $true ($null -ne $floatingBottomStatusType) 'Floating bottom status resolver compiles from current source'
$encouragementSentinel = 'ENCOURAGEMENT-SENTINEL'
$bottomEarningsReady = $floatingBottomStatusType::Resolve([decimal]41.13, [decimal]6200, 'Ready', 'STATUS-SENTINEL', $encouragementSentinel)
Assert-Equal 'Earnings' ([string] $bottomEarningsReady.Kind) 'Bottom status shows earnings for positive salary and ready calendar'
Assert-Equal '今日已赚 ¥41.13' ([string] $bottomEarningsReady.Text) 'Bottom status formats earnings amount'
$bottomEarningsExample = $floatingBottomStatusType::Resolve([decimal]128.50, [decimal]6200, 'Ready', 'STATUS-SENTINEL', $encouragementSentinel)
Assert-Equal '今日已赚 ¥128.50' ([string] $bottomEarningsExample.Text) 'Bottom status keeps the half-width currency sign and trailing zero'
$bottomEarningsHidden = $floatingBottomStatusType::Resolve([decimal]41.13, [decimal]6200, 'Ready', 'STATUS-SENTINEL', $encouragementSentinel, $true)
Assert-Equal 'Earnings' ([string] $bottomEarningsHidden.Kind) 'Hidden earnings retain their earnings presentation kind'
Assert-Equal '今日已赚 ¥••••' ([string] $bottomEarningsHidden.Text) 'Hidden earnings presentation contains no amount'
Assert-Equal '今日已赚 ¥41.13' ([string] $bottomEarningsHidden.StableWidthText) 'Hidden earnings retain plain text for stable width measurement'
$bottomEarningsGroupedHidden = $floatingBottomStatusType::Resolve([decimal]12345.68, [decimal]283950.64, 'Ready', 'STATUS-SENTINEL', $encouragementSentinel, $true)
Assert-Equal 'Earnings' ([string] $bottomEarningsGroupedHidden.Kind) 'Hidden comma-grouped earnings retain their earnings presentation kind'
Assert-Equal '今日已赚 ¥••••' ([string] $bottomEarningsGroupedHidden.Text) 'Hidden comma-grouped earnings presentation contains no amount'
Assert-Equal '今日已赚 ¥12,345.68' ([string] $bottomEarningsGroupedHidden.StableWidthText) 'Hidden comma-grouped earnings retain grouped plain text for stable width measurement'
$bottomEarningsSuppressed = $floatingBottomStatusType::Resolve([decimal]213.48, [decimal]4910.04, 'Ready', 'STATUS-SENTINEL', $encouragementSentinel, $true, $true)
Assert-Equal 'Encouragement' ([string] $bottomEarningsSuppressed.Kind) 'Suppressed earnings switch to encouragement presentation'
Assert-Equal $encouragementSentinel ([string] $bottomEarningsSuppressed.Text) 'Suppressed earnings use encouragement text'
Assert-Equal $true ($null -eq $bottomEarningsSuppressed.StableWidthText) 'Suppressed earnings do not retain plain amount width text'
$bottomLoadingPositiveSalary = $floatingBottomStatusType::Resolve($null, [decimal]6200, 'Pending', '节假日日历正在加载', $encouragementSentinel)
Assert-Equal 'Status' ([string] $bottomLoadingPositiveSalary.Kind) 'Bottom status keeps calendar status while loading with positive salary'
Assert-Equal '节假日日历正在加载' ([string] $bottomLoadingPositiveSalary.Text) 'Bottom status passes through the loading text with positive salary'
$bottomUnavailablePositiveSalary = $floatingBottomStatusType::Resolve($null, [decimal]6200, 'Unavailable', '节假日日历未就绪', $encouragementSentinel)
Assert-Equal 'Status' ([string] $bottomUnavailablePositiveSalary.Kind) 'Bottom status stays a calendar status when unavailable with positive salary'
Assert-Equal $holidayUnavailableCopy ([string] $bottomUnavailablePositiveSalary.Text) 'Bottom status explains the unavailable calendar with positive salary'
$bottomEncouragementReady = $floatingBottomStatusType::Resolve($null, [decimal]0, 'Ready', 'STATUS-SENTINEL', $encouragementSentinel)
Assert-Equal 'Encouragement' ([string] $bottomEncouragementReady.Kind) 'Bottom status shows encouragement for zero salary and ready calendar'
Assert-Equal $encouragementSentinel ([string] $bottomEncouragementReady.Text) 'Bottom status uses the workspace encouragement text for zero salary'
$bottomLoadingZeroSalary = $floatingBottomStatusType::Resolve($null, [decimal]0, 'Pending', '节假日日历正在加载', $encouragementSentinel)
Assert-Equal 'Status' ([string] $bottomLoadingZeroSalary.Kind) 'Bottom status keeps calendar status while loading with zero salary'
Assert-Equal '节假日日历正在加载' ([string] $bottomLoadingZeroSalary.Text) 'Bottom status passes through the loading text with zero salary'
$bottomUnavailableZeroSalary = $floatingBottomStatusType::Resolve($null, [decimal]0, 'Unavailable', '节假日日历未就绪', $encouragementSentinel)
Assert-Equal 'Status' ([string] $bottomUnavailableZeroSalary.Kind) 'Bottom status does not show encouragement when the calendar is unavailable'
Assert-Equal $holidayUnavailableCopy ([string] $bottomUnavailableZeroSalary.Text) 'Bottom status explains the unavailable calendar with zero salary'

# #218 节假日年度覆盖守卫（纯函数）：注入北京时间与随包覆盖年份集合；北京时间进入 12 月且
# 缺少下一年随包数据时守卫必须失败，失败信息指明缺失年份与补数据流程。
$holidayGuardNovember = Test-CountdownHolidayYearCoverage -BeijingNow ([DateTimeOffset]'2026-11-30T23:59:00+08:00') -PackagedYears @(2026)
Assert-Equal $true ([bool] $holidayGuardNovember.Covered) 'Holiday year guard passes before December'
$holidayGuardDecemberReady = Test-CountdownHolidayYearCoverage -BeijingNow ([DateTimeOffset]'2026-12-01T00:00:00+08:00') -PackagedYears @(2026, 2027)
Assert-Equal $true ([bool] $holidayGuardDecemberReady.Covered) 'Holiday year guard passes when the next year is packaged'
$holidayGuardDecemberMissing = Test-CountdownHolidayYearCoverage -BeijingNow ([DateTimeOffset]'2026-12-01T00:00:00+08:00') -PackagedYears @(2026)
Assert-Equal $false ([bool] $holidayGuardDecemberMissing.Covered) 'Holiday year guard fails in December without the next year'
Assert-Equal 2027 ([int] $holidayGuardDecemberMissing.MissingYear) 'Holiday year guard names the missing year'
Assert-Equal $true ([string] $holidayGuardDecemberMissing.Message.Contains('2027')) 'Holiday year guard message names the missing year'
Assert-Equal $true ([string] $holidayGuardDecemberMissing.Message.Contains('holiday-data/README.md')) 'Holiday year guard message points to the data refresh runbook'
$holidayGuardLateDecember = Test-CountdownHolidayYearCoverage -BeijingNow ([DateTimeOffset]'2026-12-31T23:00:00+08:00') -PackagedYears @(2026)
Assert-Equal $false ([bool] $holidayGuardLateDecember.Covered) 'Holiday year guard still fails at the end of December without the next year'
Assert-Equal 2027 ([int] $holidayGuardLateDecember.MissingYear) 'Holiday year guard names the missing year at the end of December'

# #397 TimeInputBehavior 纯逻辑单测：编译现役 src\MinminCountdown\TimeInputBehavior.cs，
# 覆盖 HH:mm:ss / HH:mm 严格解析、非法值拒绝、光标分段判定、逐段上下步进回绕与选区范围。
$timeInputSource = [System.IO.File]::ReadAllText(
    (Join-Path $PSScriptRoot 'src\MinminCountdown\TimeInputBehavior.cs'),
    [System.Text.Encoding]::UTF8)
$compiledTimeInputTypes = Add-Type -TypeDefinition ("using System;`n" + $timeInputSource) `
    -ReferencedAssemblies $floatingBottomStatusRefs -IgnoreWarnings -PassThru
$timeInputType = @($compiledTimeInputTypes |
    Where-Object { $_.FullName -eq 'MinminCountdown.TimeInputBehavior' })[0]
$timeFormatType = @($compiledTimeInputTypes |
    Where-Object { $_.FullName -eq 'MinminCountdown.TimeInputFormat' })[0]
$timeSegmentType = @($compiledTimeInputTypes |
    Where-Object { $_.FullName -eq 'MinminCountdown.TimeInputSegment' })[0]
Assert-Equal $true ($null -ne $timeInputType) 'TimeInputBehavior compiles cleanly from current source'
$nonPublicStatic = [System.Reflection.BindingFlags]'NonPublic, Static'
$tryParseMethod = $timeInputType.GetMethod('TryParseStrict', $nonPublicStatic)
$resolveSegMethod = $timeInputType.GetMethod('ResolveSegment', $nonPublicStatic)
$stepMethod = $timeInputType.GetMethod('ComputeStepped', $nonPublicStatic)
$formatMethod = $timeInputType.GetMethod('FormatTime', $nonPublicStatic)
$fmtHms = [Enum]::Parse($timeFormatType, 'HourMinuteSecond')
$fmtHm = [Enum]::Parse($timeFormatType, 'HourMinute')
$segHour = [Enum]::Parse($timeSegmentType, 'Hour')
$segMinute = [Enum]::Parse($timeSegmentType, 'Minute')
$segSecond = [Enum]::Parse($timeSegmentType, 'Second')

$parseArgsValid = [object[]]@('23:59:59', $fmtHms, [TimeSpan]::Zero)
Assert-Equal $true ([bool] $tryParseMethod.Invoke($null, $parseArgsValid)) 'TryParseStrict accepts 23:59:59 in HH:mm:ss'
Assert-Equal ([TimeSpan]::new(23, 59, 59)) ([TimeSpan] $parseArgsValid[2]) 'TryParseStrict parses exact HH:mm:ss TimeSpan'
foreach ($badTime in @('', '24:00:00', '12:60:00', '12:34:60', '12:34', '9:05:01', 'ab:cd:ef')) {
    $badArgs = [object[]]@($badTime, $fmtHms, [TimeSpan]::Zero)
    Assert-Equal $false ([bool] $tryParseMethod.Invoke($null, $badArgs)) "TryParseStrict rejects invalid HH:mm:ss '$badTime'"
}
$parseArgsHm = [object[]]@('09:30', $fmtHm, [TimeSpan]::Zero)
Assert-Equal $true ([bool] $tryParseMethod.Invoke($null, $parseArgsHm)) 'TryParseStrict accepts 09:30 in HH:mm'
Assert-Equal ([TimeSpan]::new(9, 30, 0)) ([TimeSpan] $parseArgsHm[2]) 'TryParseStrict parses exact HH:mm TimeSpan'

Assert-Equal 'Hour' ([string] $resolveSegMethod.Invoke($null, [object[]]@('16:31:24', 0, $fmtHms))) 'Caret 0 resolves to Hour'
Assert-Equal 'Hour' ([string] $resolveSegMethod.Invoke($null, [object[]]@('16:31:24', 2, $fmtHms))) 'Caret 2 resolves to Hour'
Assert-Equal 'Minute' ([string] $resolveSegMethod.Invoke($null, [object[]]@('16:31:24', 3, $fmtHms))) 'Caret 3 resolves to Minute'
Assert-Equal 'Minute' ([string] $resolveSegMethod.Invoke($null, [object[]]@('16:31:24', 5, $fmtHms))) 'Caret 5 resolves to Minute'
Assert-Equal 'Second' ([string] $resolveSegMethod.Invoke($null, [object[]]@('16:31:24', 6, $fmtHms))) 'Caret 6 resolves to Second'
Assert-Equal 'Second' ([string] $resolveSegMethod.Invoke($null, [object[]]@('16:31:24', 8, $fmtHms))) 'Caret 8 resolves to Second'

$baseSpan = [TimeSpan]::new(23, 59, 59)
Assert-Equal '00:59:59' ([string] $formatMethod.Invoke($null, [object[]]@($stepMethod.Invoke($null, [object[]]@($baseSpan, $segHour, 1, $fmtHms)), $fmtHms))) 'Hour +1 wraps 23->00'
Assert-Equal '23:00:59' ([string] $formatMethod.Invoke($null, [object[]]@($stepMethod.Invoke($null, [object[]]@($baseSpan, $segMinute, 1, $fmtHms)), $fmtHms))) 'Minute +1 wraps 59->00'
Assert-Equal '23:59:00' ([string] $formatMethod.Invoke($null, [object[]]@($stepMethod.Invoke($null, [object[]]@($baseSpan, $segSecond, 1, $fmtHms)), $fmtHms))) 'Second +1 wraps 59->00'
$zeroSpan = [TimeSpan]::Zero
Assert-Equal '23:00:00' ([string] $formatMethod.Invoke($null, [object[]]@($stepMethod.Invoke($null, [object[]]@($zeroSpan, $segHour, -1, $fmtHms)), $fmtHms))) 'Hour -1 wraps 00->23'
Assert-Equal '00:59:00' ([string] $formatMethod.Invoke($null, [object[]]@($stepMethod.Invoke($null, [object[]]@($zeroSpan, $segMinute, -1, $fmtHms)), $fmtHms))) 'Minute -1 wraps 00->59'
Assert-Equal '00:00:59' ([string] $formatMethod.Invoke($null, [object[]]@($stepMethod.Invoke($null, [object[]]@($zeroSpan, $segSecond, -1, $fmtHms)), $fmtHms))) 'Second -1 wraps 00->59'

# #393 便签整批完成、整批删除、单次写盘、状态变更/缺失拒绝、ID 冲突整批拒绝与完成撤销不补发历史（DesktopWorkspace seam）
$batchCoreCandidates = @(
    (Join-Path $PSScriptRoot 'verification\MinminCountdown.Core.dll'),
    (Join-Path $PSScriptRoot 'window-verification\MinminCountdown.Core.dll'),
    (Join-Path $PSScriptRoot 'app\MinminCountdown.Core.dll'),
    (Join-Path $PSScriptRoot 'src\MinminCountdown.Verification\bin\Release\net10.0-windows\MinminCountdown.Core.dll'),
    (Join-Path $PSScriptRoot 'src\MinminCountdown.Verification\bin\Debug\net10.0-windows\MinminCountdown.Core.dll')
)
$batchCoreDll = @($batchCoreCandidates | Where-Object {
    (Test-Path -LiteralPath $_ -PathType Leaf) -and
    (Test-Path -LiteralPath (Join-Path ([System.IO.Path]::GetDirectoryName($_)) 'Ical.Net.dll') -PathType Leaf)
})[0]
Assert-Equal $true (-not [string]::IsNullOrWhiteSpace($batchCoreDll)) 'Built MinminCountdown.Core.dll exists for #393 batch domain tests'
if (-not [string]::IsNullOrWhiteSpace($batchCoreDll)) {
    $batchCoreDir = [System.IO.Path]::GetDirectoryName($batchCoreDll)
    $batchCoreResolver = [System.ResolveEventHandler]{
        param($sender, $eventArgs)
        $assemblyName = ([System.Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll'
        $sibling = [System.IO.Path]::Combine($batchCoreDir, $assemblyName)
        if ([System.IO.File]::Exists($sibling)) {
            return [System.Reflection.Assembly]::LoadFrom($sibling)
        }
        return $null
    }
    [System.AppDomain]::CurrentDomain.add_AssemblyResolve($batchCoreResolver)
    try {
        [void][System.Reflection.Assembly]::LoadFrom($batchCoreDll)
        $batchProbeClass = 'MinminBatchDomainProbe393_' + ([guid]::NewGuid().ToString('N'))
        $batchProbeSource = (@'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MinminCountdown.Core;

public sealed class __CLASS__
{
    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class CountingFaultFiles(string settingsPath) : ISettingsFileOperations
    {
        private static readonly UTF8Encoding Utf8NoBom = new(false);
        private readonly string _target = Path.GetFullPath(settingsPath);
        public bool FailNextWrite { get; set; }
        public int CommitCount { get; private set; }

        private bool IsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _target, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                return (attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0
                    ? SettingsPathState.Occupied
                    : SettingsPathState.RegularFile;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return SettingsPathState.Absent;
            }
        }

        public bool FileExists(string path) => File.Exists(path);
        public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);
        public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);
        public void WriteUtf8NoBomText(string path, string content)
        {
            if (FailNextWrite) throw new IOException("模拟磁盘写入失败");
            File.WriteAllText(path, content, Utf8NoBom);
        }
        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);
        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            if (FailNextWrite) throw new IOException("模拟磁盘写入失败");
            File.Move(sourcePath, destinationPath, overwrite);
            if (IsTarget(destinationPath)) CommitCount++;
        }
        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors)
        {
            if (FailNextWrite) throw new IOException("模拟磁盘写入失败");
            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);
            if (IsTarget(destinationPath)) CommitCount++;
        }
        public void DeleteFile(string path) => File.Delete(path);
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);
        public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
    }

    public static string[] Run(string tempDir)
    {
        var failures = new List<string>();
        void Check(bool ok, string msg) { if (!ok) failures.Add(msg); }

        var path = Path.Combine(tempDir, "settings.json");
        var baseUtc = new DateTimeOffset(2026, 7, 17, 8, 30, 0, TimeSpan.Zero); // 16:30 +08:00
        var clock = new MutableClock(baseUtc);
        var files = new CountingFaultFiles(path);
        var store = new SettingsStore(fileOperations: files, clock: clock);
        var ws = DesktopWorkspace.Load(path, store);

        var repeatRule = new FixedIntervalReminderRule("r393-repeat", baseUtc.AddMinutes(5), new ReminderInterval(15));
        var calRule = new CalendarReminderRule(
            "r393-cal",
            CalendarFrequency.Daily,
            1,
            new DateOnly(2026, 7, 17),
            new TimeOnly(16, 40),
            new DailyCalendarSelector());
        var futureOnceRule = new AbsoluteOnceReminderRule("r393-once", baseUtc.AddHours(3));

        Check(ws.Apply(new SaveNoteChange(null, "批一-今天", new DateTime(2026, 7, 17), false, Array.Empty<string>(), new ReminderRule[] { repeatRule })).Succeeded, "seed n1");
        Check(ws.Apply(new SaveNoteChange(null, "批二-今天", new DateTime(2026, 7, 17), false, Array.Empty<string>(), new ReminderRule[] { calRule, futureOnceRule })).Succeeded, "seed n2");
        Check(ws.Apply(new SaveNoteChange(null, "批三-无日期", null, false, Array.Empty<string>(), Array.Empty<ReminderRule>())).Succeeded, "seed n3");
        Check(ws.Apply(new SaveNoteChange(null, "批四-已完成", new DateTime(2026, 7, 10), true, Array.Empty<string>(), Array.Empty<ReminderRule>())).Succeeded, "seed n4");

        string IdOf(string text) => ws.Snapshot.Settings.Notes.Single(n => n.Text == text).Id;
        var n1 = IdOf("批一-今天");
        var n2 = IdOf("批二-今天");
        var n3 = IdOf("批三-无日期");
        var n4 = IdOf("批四-已完成");

        // 1. State-changed target in batch complete: 0 writes, 0 half-batch, no undo offer
        var writesBefore = files.CommitCount;
        var staleStateRes = ws.ApplyWithUndo(new SetNotesCompletionChange(new[] { n1, n4 }, true), WorkspaceUndoSurface.Main);
        Check(!staleStateRes.Succeeded && files.CommitCount == writesBefore &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == n1).IsCompleted &&
              ws.UndoOffer is null,
              $"batch complete with already-completed target must reject atomically: ok={staleStateRes.Succeeded} writes={files.CommitCount - writesBefore}");

        // 2. Missing target in batch complete: 0 writes, 0 half-batch, no undo offer
        var missingRes = ws.ApplyWithUndo(new SetNotesCompletionChange(new[] { n1, "missing-393" }, true), WorkspaceUndoSurface.Main);
        Check(!missingRes.Succeeded && files.CommitCount == writesBefore &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == n1).IsCompleted &&
              ws.UndoOffer is null,
              "batch complete with missing target must reject atomically");

        // 3. Disk write failure in batch complete: 0 persisted commits, no undo offer
        files.FailNextWrite = true;
        var faultComplete = ws.ApplyWithUndo(new SetNotesCompletionChange(new[] { n1, n2 }, true), WorkspaceUndoSurface.Main);
        files.FailNextWrite = false;
        Check(!faultComplete.Succeeded && files.CommitCount == writesBefore &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == n1).IsCompleted &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == n2).IsCompleted &&
              ws.UndoOffer is null,
              "disk failure on batch complete must reject atomically");

        // 4. Duplicate IDs in batch complete: single write, deduplicated undo count (2 not 3)
        clock.UtcNow = baseUtc.AddMinutes(5); // 16:35: repeat fires
        Check(ws.ConfirmReminderDisplayed(ReminderSourceKind.Note, n1, repeatRule.Id, repeatRule.FirstDueUtc).Succeeded, "deliver repeat");
        Check(ws.SnoozeReminder(ReminderSourceKind.Note, n1, repeatRule.Id, repeatRule.FirstDueUtc, ReminderSnoozeOption.TenMinutes, null).Succeeded, "snooze repeat");
        clock.UtcNow = baseUtc.AddMinutes(6); // 16:36
        writesBefore = files.CommitCount;
        var dupComplete = ws.ApplyWithUndo(new SetNotesCompletionChange(new[] { n1, n1.ToUpperInvariant(), n2 }, true), WorkspaceUndoSurface.Main);
        Check(dupComplete.Succeeded && files.CommitCount == writesBefore + 1 &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: CompletedNotesUndo { Ids.Count: 2 } } &&
              ws.UndoOffer.Payload.OfferedMessage == "已完成 2 条便签 ·" &&
              ws.Snapshot.Settings.ReminderStates[repeatRule.Id].ActiveSnooze is null,
              $"batch complete with duplicate IDs must commit once with deduplicated count: ok={dupComplete.Succeeded} writes={files.CommitCount - writesBefore} msg={ws.UndoOffer?.Payload.OfferedMessage}");

        // 5. Undo from non-initiating surface rejected (0 writes)
        writesBefore = files.CommitCount;
        var wrongSurface = ws.Undo(WorkspaceUndoSurface.Floating);
        Check(!wrongSurface.Succeeded && files.CommitCount == writesBefore && ws.UndoOffer is not null,
              "undo from floating must be rejected when initiated on main");

        // 6. Advance across missed repeat (16:50, 17:05) and calendar (16:40) occurrences -> Undo completion MUST NOT backfill
        ws.SetUndoFocused(WorkspaceUndoSurface.Main, true);
        clock.UtcNow = baseUtc.AddMinutes(37); // 17:07 (+08:00), missed 16:40 cal, 16:50 & 17:05 repeat
        ws.ExpireUndoIfDue();
        Check(ws.UndoOffer is not null, "focused undo must pause expiry");
        writesBefore = files.CommitCount;
        var undoComplete = ws.Undo(WorkspaceUndoSurface.Main);
        ws.SetUndoFocused(WorkspaceUndoSurface.Main, false);
        Check(undoComplete.Succeeded && files.CommitCount == writesBefore + 1 &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == n1).IsCompleted &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == n2).IsCompleted &&
              ws.GetDueReminderOccurrences(clock.UtcNow).Count == 0 &&
              ws.Snapshot.Settings.ReminderStates[repeatRule.Id].HandledThroughUtc == baseUtc.AddMinutes(35) &&
              ws.Snapshot.Settings.ReminderStates[calRule.Id].HandledThroughUtc == baseUtc.AddMinutes(10),
              $"batch completion undo must reopen atomically without backfilling missed occurrences: due={ws.GetDueReminderOccurrences(clock.UtcNow).Count}");

        // Future occurrences still fire strictly in the future (17:20 repeat, 19:30 once)
        Check(ws.GetDueReminderOccurrences(baseUtc.AddMinutes(50)).Any(o => o.Rule.Id == repeatRule.Id),
              "next future repeating occurrence after undo must still fire");
        Check(ws.GetDueReminderOccurrences(futureOnceRule.ScheduledUtc).Any(o => o.Rule.Id == futureOnceRule.Id),
              "future absolute once rule after undo must still fire");

        // 7. Batch delete: single write, order + reminder state snapshot, ID conflict whole-batch rejection
        var orderBeforeDelete = ws.Snapshot.Settings.Notes.Select(n => n.Id).ToArray();
        var statesBeforeDelete = ws.Snapshot.Settings.ReminderStates.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var snapN1 = ws.Snapshot.Settings.Notes.Single(n => n.Id == n1);
        writesBefore = files.CommitCount;
        var missingDelete = ws.ApplyWithUndo(new DeleteNotesChange(new[] { n1, "missing-del" }), WorkspaceUndoSurface.Main);
        Check(!missingDelete.Succeeded && files.CommitCount == writesBefore && ws.Snapshot.Settings.Notes.Count == 4,
              "batch delete with missing ID must reject atomically");

        var delOk = ws.ApplyWithUndo(new DeleteNotesChange(new[] { n3, n1 }), WorkspaceUndoSurface.Main);
        Check(delOk.Succeeded && files.CommitCount == writesBefore + 1 &&
              ws.Snapshot.Settings.Notes.Count == 2 &&
              !ws.Snapshot.Settings.ReminderStates.ContainsKey(repeatRule.Id),
              "batch delete must commit in 1 write and clear reminder states");

        // Insert a conflicting note with n1's ID -> undo MUST reject whole batch (0 writes, n3 NOT restored, colliding note intact)
        Check(ws.Apply(new RestoreDeletedNoteChange(snapN1 with { Text = "冲突占位" }, new Dictionary<string, ReminderRuleState>())).Succeeded, "seed collision");
        writesBefore = files.CommitCount;
        var conflictUndo = ws.Undo(WorkspaceUndoSurface.Main);
        Check(!conflictUndo.Succeeded && files.CommitCount == writesBefore &&
              ws.Snapshot.Settings.Notes.Count == 3 &&
              ws.Snapshot.Settings.Notes.Single(n => n.Id == n1).Text == "冲突占位" &&
              ws.Snapshot.Settings.Notes.All(n => n.Id != n3) &&
              ws.UndoOffer is not null,
              "ID collision on batch delete undo must reject whole batch with 0 writes");

        // Clear collision and add a new note in between -> undo restores exact original relative order & reminder states in 1 write
        Check(ws.Apply(new DeleteNoteChange(n1)).Succeeded, "remove collision");
        Check(ws.Apply(new SaveNoteChange(null, "删除后新加", null, false, Array.Empty<string>(), Array.Empty<ReminderRule>())).Succeeded, "add after delete");
        var addedAfterId = IdOf("删除后新加");
        writesBefore = files.CommitCount;
        var undoDelOk = ws.Undo(WorkspaceUndoSurface.Main);
        var restoredOrder = ws.Snapshot.Settings.Notes.Select(n => n.Id).ToArray();
        Check(undoDelOk.Succeeded && files.CommitCount == writesBefore + 1 &&
              restoredOrder.SequenceEqual(orderBeforeDelete.Append(addedAfterId)) &&
              ws.Snapshot.Settings.ReminderStates[repeatRule.Id] == statesBeforeDelete[repeatRule.Id] &&
              ws.UndoOffer is null,
              $"batch delete undo must restore exact order and reminder states in 1 write: ok={undoDelOk.Succeeded} writes={files.CommitCount - writesBefore}");

        // 8. #396 display precision invariance & invalid/write-fault preferences atomicity
        var prefsNowUtc = baseUtc.AddSeconds(84); // 16:31:24 +08:00
        clock.UtcNow = prefsNowUtc;
        Check(ws.Apply(new SavePreferencesChange("Second", 4600.00m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0))).Succeeded, "seed prefs 396");
        var cNearUtc = prefsNowUtc.AddSeconds(30);
        var cFarUtc = prefsNowUtc.AddDays(3).AddHours(3).AddMinutes(13).AddSeconds(46);
        var cExpiredUtc = prefsNowUtc.AddSeconds(-1);
        Check(ws.Apply(new SaveCountdownChange(null, "396-近目标", cNearUtc, Array.Empty<string>())).Succeeded, "seed cNear");
        Check(ws.Apply(new SaveCountdownChange(null, "396-远目标", cFarUtc, Array.Empty<string>())).Succeeded, "seed cFar");
        Check(ws.Apply(new SaveCountdownChange(null, "396-已过期", cExpiredUtc, Array.Empty<string>())).Succeeded, "seed cExp");

        var expectedOrder396 = ws.Snapshot.VisibleCountdowns.Select(c => c.Name + "@" + c.TargetUtc.UtcTicks).ToArray();
        var workEndUtc = CountdownFormatting.ToUtc(new DateTime(2026, 7, 17), 18, 0, 0);
        foreach (var pair in new[] {
            ("Day", "0 天", "0 天", "3 天"),
            ("Hour", "0 天 01 小时", "0 天 00 小时", "3 天 03 小时"),
            ("Minute", "0 天 01 小时 28 分钟", "0 天 00 小时 00 分钟", "3 天 03 小时 13 分钟"),
            ("Second", "0 天 01 小时 28 分钟 36 秒", "0 天 00 小时 00 分钟 30 秒", "3 天 03 小时 13 分钟 46 秒")
        })
        {
            Check(ws.Apply(new SavePreferencesChange(pair.Item1, 4600.00m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0))).Succeeded, "save precision " + pair.Item1);
            var afterOrder = ws.Snapshot.VisibleCountdowns.Select(c => c.Name + "@" + c.TargetUtc.UtcTicks).ToArray();
            var view = FloatingCountdownProjection.Project(ws.Snapshot, prefsNowUtc, workEndUtc, workdayComplete: false);
            Check(afterOrder.SequenceEqual(expectedOrder396) &&
                  view.Rows.Count == 3 &&
                  view.Rows[0].Name == FloatingCountdownProjection.WorkdayEndName && view.Rows[0].Remaining == pair.Item2 &&
                  view.Rows[1].Name == "396-近目标" && view.Rows[1].TargetUtc == cNearUtc && view.Rows[1].Remaining == pair.Item3 &&
                  view.Rows[2].Name == "396-远目标" && view.Rows[2].TargetUtc == cFarUtc && view.Rows[2].Remaining == pair.Item4 &&
                  view.UserRemainingTexts.Count == 2,
                  $"precision {pair.Item1} must only change remaining text format while keeping deadline/expiry/order invariant");
        }

        // Invalid preferences & disk write fault must never pollute persisted or in-memory preferences
        var persistedPrefs396 = ws.Snapshot.Settings.Preferences;
        var persistedBytes396 = File.ReadAllBytes(path);
        writesBefore = files.CommitCount;
        foreach (var badChange in new[] {
            new SavePreferencesChange("Second", -1m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0)),
            new SavePreferencesChange("Second", 4600m, new TimeSpan(18, 0, 0), new TimeSpan(18, 0, 0)),
            new SavePreferencesChange("Second", 4600m, new TimeSpan(19, 0, 0), new TimeSpan(18, 0, 0)),
            new SavePreferencesChange("InvalidUnit", 4600m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0))
        })
        {
            var badRes = ws.Apply(badChange);
            Check(!badRes.Succeeded && files.CommitCount == writesBefore &&
                  ws.Snapshot.Settings.Preferences == persistedPrefs396 &&
                  File.ReadAllBytes(path).SequenceEqual(persistedBytes396),
                  $"invalid preference change must reject with 0 commits: {badChange}");
        }

        files.FailNextWrite = true;
        var diskFailPref = ws.Apply(new SavePreferencesChange("Minute", 5520m, new TimeSpan(9, 30, 0), new TimeSpan(18, 30, 0)));
        files.FailNextWrite = false;
        Check(!diskFailPref.Succeeded && files.CommitCount == writesBefore &&
              ws.Snapshot.Settings.Preferences == persistedPrefs396 &&
              File.ReadAllBytes(path).SequenceEqual(persistedBytes396),
              "disk write failure on preferences must not pollute memory or disk");

        // #395 filter count, match mode exclusion, undated normalization, note-only workday exit,
        // no disk write on filter/search, and floating filter summary formatting.
        var tLife = ws.Apply(new CreateTagChange("生活", null)).CreatedTag!;
        var tWork = ws.Apply(new CreateTagChange("工作", null)).CreatedTag!;
        var tTrip = ws.Apply(new CreateTagChange("出行", null)).CreatedTag!;
        var bytesBeforeFilter395 = File.ReadAllBytes(path);
        var writesBeforeFilter395 = files.CommitCount;

        Check(DesktopWorkspaceFilter.Empty.AppliedCount == 0, "empty filter count must be 0");
        var twoAny = DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id, tWork.Id }, MatchMode = TagMatchMode.Any };
        var twoAll = twoAny with { MatchMode = TagMatchMode.All };
        Check(twoAny.AppliedCount == 2 && twoAll.AppliedCount == 2,
              $"match mode must not add to AppliedCount: any={twoAny.AppliedCount} all={twoAll.AppliedCount}");

        ws.ApplyFilter(DesktopWorkspaceFilter.Empty with
        {
            SelectedTagIds = new[] { tLife.Id, tWork.Id, tLife.Id },
            MatchMode = TagMatchMode.All,
            CountdownStatus = CountdownStatusFilter.Expired,
            NoteStatus = NoteStatusFilter.Active,
            NoteSearch = "海边灯塔",
            NoteDate = "2026-07-17",
            UndatedNotesOnly = true
        });
        var f395 = ws.Snapshot.Filter;
        Check(f395.SelectedTagIds.Count == 2 &&
              f395.NoteDate is null &&
              f395.UndatedNotesOnly &&
              f395.AppliedCount == 6 &&
              ws.Snapshot.AppliedFilterCount == 6,
              $"normalized filter must dedupe tags, clear NoteDate when UndatedNotesOnly, and count 6 (not 7): count={f395.AppliedCount} date={f395.NoteDate}");
        Check((DesktopWorkspaceFilter.Empty with { NoteSearch = "   " }).AppliedCount == 0,
              "whitespace NoteSearch must count as 0");
        Check(files.CommitCount == writesBeforeFilter395 &&
              File.ReadAllBytes(path).SequenceEqual(bytesBeforeFilter395) &&
              !File.ReadAllText(path).Contains("海边灯塔", StringComparison.Ordinal),
              "applying filter and NoteSearch must never write settings.json");
        var reloaded395 = DesktopWorkspace.Load(path, new SettingsStore(fileOperations: files, clock: clock));
        Check(string.IsNullOrEmpty(reloaded395.Snapshot.Filter.NoteSearch) &&
              reloaded395.Snapshot.AppliedFilterCount == 0,
              "fresh workspace load must not persist NoteSearch");

        // Note-only filter constraints must still exit workday countdown and workday completion
        var activePersonal395 = ws.Apply(new SaveCountdownChange(null, "395-进行中", clock.UtcNow.AddHours(4), new[] { tLife.Id }));
        var expiredPersonal395 = ws.Apply(new SaveCountdownChange(null, "395-已到期", clock.UtcNow.AddHours(-2), new[] { tLife.Id }));
        Check(activePersonal395.Succeeded && expiredPersonal395.Succeeded, "seed 395 countdowns");
        var workdayEnd395 = clock.UtcNow.AddHours(1);
        foreach (var noteOnlyFilter in new[]
        {
            DesktopWorkspaceFilter.Empty with { NoteSearch = "仅搜索" },
            DesktopWorkspaceFilter.Empty with { NoteStatus = NoteStatusFilter.Active },
            DesktopWorkspaceFilter.Empty with { NoteDate = "2026-07-17" },
            DesktopWorkspaceFilter.Empty with { UndatedNotesOnly = true }
        })
        {
            ws.ApplyFilter(noteOnlyFilter);
            var activeDayView = FloatingCountdownProjection.Project(ws.Snapshot, clock.UtcNow, workdayEnd395, workdayComplete: false);
            var completeDayView = FloatingCountdownProjection.Project(ws.Snapshot, clock.UtcNow, null, workdayComplete: true);
            Check(!activeDayView.Rows.Any(r => r.Kind == FloatingCountdownRowKind.WorkdayEnd) &&
                  !completeDayView.ShowsWorkdayCompletion &&
                  activeDayView.Rows.All(r => r.TargetUtc > clock.UtcNow) &&
                  !FloatingCountdownProjection.CountdownConstraintsActive(noteOnlyFilter),
                  $"note-only filter must exit workday countdown/completion and keep only active personal rows: {noteOnlyFilter}");
        }
        ws.ApplyFilter(DesktopWorkspaceFilter.Empty);
        var restoredDayView = FloatingCountdownProjection.Project(ws.Snapshot, clock.UtcNow, workdayEnd395, workdayComplete: false);
        Check(restoredDayView.Rows.Count >= 1 && restoredDayView.Rows[0].Kind == FloatingCountdownRowKind.WorkdayEnd,
              "clearing note-only filter must restore workday countdown");

        // Floating filter summary formatting & NoteConstraintsActive
        var tags395 = ws.Snapshot.Settings.Tags;
        Check(!FloatingCountdownProjection.NoteConstraintsActive(DesktopWorkspaceFilter.Empty) &&
              !FloatingCountdownProjection.NoteConstraintsActive(DesktopWorkspaceFilter.Empty with { NoteSearch = "仅搜索" }) &&
              !FloatingCountdownProjection.NoteConstraintsActive(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Active }) &&
              FloatingCountdownProjection.NoteConstraintsActive(DesktopWorkspaceFilter.Empty with { UndatedNotesOnly = true }) &&
              FloatingCountdownProjection.NoteConstraintsActive(DesktopWorkspaceFilter.Empty with { NoteDate = "2026-07-19" }) &&
              FloatingCountdownProjection.NoteConstraintsActive(DesktopWorkspaceFilter.Empty with { NoteStatus = NoteStatusFilter.Active }),
              "NoteConstraintsActive semantics must match note filter constraints without NoteSearch");
        Check(FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty, tags395) is null &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id } }, tags395) == "生活" &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id, tWork.Id }, MatchMode = TagMatchMode.Any }, tags395) == "生活、工作" &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id, tWork.Id }, MatchMode = TagMatchMode.All }, tags395) == "生活+工作" &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id, tWork.Id, tTrip.Id }, MatchMode = TagMatchMode.Any }, tags395) == "生活等3标签" &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id, tWork.Id, tTrip.Id }, MatchMode = TagMatchMode.All }, tags395) == "生活等3标签(全)" &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { UntaggedOnly = true }, tags395) == "无标签" &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id }, CountdownStatus = CountdownStatusFilter.Active }, tags395) == "生活 · 未到期",
              "FormatCountdownFilterSummary must format tag, match mode, untagged, and status accurately");
        Check(FloatingCountdownProjection.FormatNoteFilterSummary(DesktopWorkspaceFilter.Empty, tags395) is null &&
              FloatingCountdownProjection.FormatNoteFilterSummary(DesktopWorkspaceFilter.Empty with { NoteSearch = "仅搜索" }, tags395) is null &&
              FloatingCountdownProjection.FormatNoteFilterSummary(DesktopWorkspaceFilter.Empty with { UndatedNotesOnly = true }, tags395) == "未设日期" &&
              FloatingCountdownProjection.FormatNoteFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id }, NoteStatus = NoteStatusFilter.Active, NoteDate = "2026-07-19" }, tags395) == "生活 · 未完成 · 7 月 19 日",
              "FormatNoteFilterSummary must format undated, date, status, and tag accurately");
        Check(ws.Apply(new RenameTagChange(tLife.Id, "旅行", null)).Succeeded &&
              FloatingCountdownProjection.FormatCountdownFilterSummary(DesktopWorkspaceFilter.Empty with { SelectedTagIds = new[] { tLife.Id } }, ws.Snapshot.Settings.Tags) == "旅行",
              "FormatCountdownFilterSummary must reflect tag rename immediately");

        // --- #403: ConfirmationCopy.Complete & three-path note reminder completion semantics ---
        var completeCopy403 = ConfirmationCopy.Complete("回家路上取冲洗好的照片。");
        Check(completeCopy403 == "确定完成「回家路上取冲洗好的照片。」吗？完成后将停止后续提醒，并清除该便签在提醒中心的全部条目。" &&
              completeCopy403.Contains("停止后续提醒", StringComparison.Ordinal),
              $"#403 ConfirmationCopy.Complete must state subject and stopping future reminders: '{completeCopy403}'");

        var due403 = clock.UtcNow.AddMinutes(5);
        var ackRule403 = new FixedIntervalReminderRule("prd403-ack-rule", due403, new ReminderInterval(30));
        var snoozeRule403 = new FixedIntervalReminderRule("prd403-snooze-rule", due403, new ReminderInterval(30));
        var completeRuleA403 = new FixedIntervalReminderRule("prd403-complete-a", due403, new ReminderInterval(30));
        var completeRuleB403 = new FixedIntervalReminderRule("prd403-complete-b", due403, new ReminderInterval(45));
        Check(ws.Apply(new SaveNoteChange(null, "403-知道了便签", new DateTime(2026, 7, 17), false, Array.Empty<string>(), new ReminderRule[] { ackRule403 })).Succeeded &&
              ws.Apply(new SaveNoteChange(null, "403-稍后便签", new DateTime(2026, 7, 17), false, Array.Empty<string>(), new ReminderRule[] { snoozeRule403 })).Succeeded &&
              ws.Apply(new SaveNoteChange(null, "403-完成便签", new DateTime(2026, 7, 17), false, Array.Empty<string>(), new ReminderRule[] { completeRuleA403, completeRuleB403 })).Succeeded,
              "#403 seed three-path reminder notes");
        var ackNote403 = ws.Snapshot.Settings.Notes.Single(n => n.Text == "403-知道了便签");
        var snoozeNote403 = ws.Snapshot.Settings.Notes.Single(n => n.Text == "403-稍后便签");
        var completeNote403 = ws.Snapshot.Settings.Notes.Single(n => n.Text == "403-完成便签");

        clock.UtcNow = due403;
        Check(ws.ConfirmReminderDisplayed(ackNote403, ackRule403.Id, due403).Succeeded &&
              ws.ConfirmReminderDisplayed(snoozeNote403, snoozeRule403.Id, due403).Succeeded &&
              ws.ConfirmReminderDisplayed(completeNote403, completeRuleA403.Id, due403).Succeeded &&
              ws.ConfirmReminderDisplayed(completeNote403, completeRuleB403.Id, due403).Succeeded,
              "#403 confirm delivery for three-path notes");

        // Pre-snooze second rule of completeNote403 to verify atomic completion clears same-source active snooze
        Check(ws.SnoozeReminder(completeNote403, completeRuleB403.Id, due403, ReminderSnoozeOption.TenMinutes, null).Succeeded &&
              ws.Snapshot.Settings.ReminderStates[completeRuleB403.Id].ActiveSnooze is not null,
              "#403 seed same-source active snooze on second rule");

        // Path 1: Acknowledge -> never completes note; repeating rule continues at +30m
        Check(ws.AcknowledgeReminder(ReminderSourceKind.Note, ackNote403.Id, ackRule403.Id, due403).Succeeded &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == ackNote403.Id).IsCompleted,
              "#403 Acknowledge must not complete note");

        // Path 2: Snooze -> never completes note; active snooze persisted
        Check(ws.SnoozeReminder(ReminderSourceKind.Note, snoozeNote403.Id, snoozeRule403.Id, due403, ReminderSnoozeOption.TenMinutes, null).Succeeded &&
              !ws.Snapshot.Settings.Notes.Single(n => n.Id == snoozeNote403.Id).IsCompleted &&
              ws.Snapshot.Settings.ReminderStates[snoozeRule403.Id].ActiveSnooze is not null,
              "#403 Snooze must not complete note");

        // Path 3: Complete -> single atomic write completes note, clears same-source active snooze, stops future reminders
        var writesBeforeComplete403 = files.CommitCount;
        Check(ws.Apply(new SetNoteCompletionChange(completeNote403.Id, true)).Succeeded &&
              files.CommitCount == writesBeforeComplete403 + 1 &&
              ws.Snapshot.Settings.Notes.Single(n => n.Id == completeNote403.Id).IsCompleted &&
              ws.Snapshot.Settings.ReminderStates[completeRuleA403.Id].ActiveSnooze is null &&
              ws.Snapshot.Settings.ReminderStates[completeRuleB403.Id].ActiveSnooze is null &&
              ws.Snapshot.Settings.ReminderStates[completeRuleA403.Id].LastDispositionOccurrenceKey == ReminderOccurrenceKey.Create(completeRuleA403, due403).ToString() &&
              ws.Snapshot.Settings.ReminderStates[completeRuleB403.Id].LastDispositionOccurrenceKey == ReminderOccurrenceKey.Create(completeRuleB403, due403).ToString(),
              "#403 Complete must atomically complete note, dispose delivered occurrences, and clear same-source snoozes");

        var futureDue403 = ws.GetDueReminderOccurrences(due403.AddHours(2));
        Check(!futureDue403.Any(o => o.Source.Kind == ReminderSourceKind.Note && o.Source.Id == completeNote403.Id) &&
              futureDue403.Any(o => o.Source.Kind == ReminderSourceKind.Note && o.Source.Id == ackNote403.Id) &&
              futureDue403.Any(o => o.Source.Kind == ReminderSourceKind.Note && o.Source.Id == snoozeNote403.Id),
              "#403 Complete must stop future reminders while Acknowledge and Snooze continue scheduling");

        // --- #404: single delete order preservation, commit-time snapshot race, write failure preserves offer, alternating cross-surface undo ---
        var t404 = ws.Apply(new CreateTagChange("404标签", "#E0DAF1")).CreatedTag!;
        var base404 = new DateTimeOffset(2026, 8, 1, 2, 0, 0, TimeSpan.Zero); // 10:00 +08:00
        clock.UtcNow = base404;
        var singleDelRepeatRule = new FixedIntervalReminderRule("r404-del-repeat", base404.AddMinutes(5), new ReminderInterval(20));
        var singleCompleteRepeatRule = new FixedIntervalReminderRule("r404-comp-repeat", base404.AddMinutes(5), new ReminderInterval(15));
        var singleCompleteCalRule = new CalendarReminderRule(
            "r404-comp-cal",
            CalendarFrequency.Daily,
            1,
            new DateOnly(2026, 8, 1),
            new TimeOnly(10, 10),
            new DailyCalendarSelector());
        var singleCompleteFutureRule = new AbsoluteOnceReminderRule("r404-comp-once", base404.AddHours(4));
        var noteDate404 = new DateTime(2026, 8, 1);
        Check(ws.Apply(new SaveNoteChange(null, "404-同日甲", noteDate404, false, new[] { t404.Id }, new ReminderRule[] { singleDelRepeatRule })).Succeeded &&
              ws.Apply(new SaveNoteChange(null, "404-同日乙", noteDate404, false, new[] { t404.Id }, new ReminderRule[] { singleCompleteRepeatRule, singleCompleteCalRule, singleCompleteFutureRule })).Succeeded &&
              ws.Apply(new SaveNoteChange(null, "404-同日丙", noteDate404, false, Array.Empty<string>(), Array.Empty<ReminderRule>())).Succeeded,
              "#404 seed 3 same-date notes");
        var id404A = IdOf("404-同日甲");
        var id404B = IdOf("404-同日乙");
        var id404C = IdOf("404-同日丙");

        // 1. Single delete of first/middle same-date note + commit-time reminder change -> undo restores exact index, display order, tags, and commit-time ReminderRuleState
        var noteOrderBeforeSingleDel = ws.Snapshot.Settings.Notes.Select(n => n.Id).ToArray();
        var visibleOrderBeforeSingleDel = ws.Snapshot.AllNotes.Select(n => n.Id).ToArray();
        // Simulate reminder delivered & snoozed DURING confirmation dialog open (after dialog opened, before commit)
        clock.UtcNow = base404.AddMinutes(5); // 10:05
        Check(ws.ConfirmReminderDisplayed(ReminderSourceKind.Note, id404A, singleDelRepeatRule.Id, singleDelRepeatRule.FirstDueUtc).Succeeded &&
              ws.SnoozeReminder(ReminderSourceKind.Note, id404A, singleDelRepeatRule.Id, singleDelRepeatRule.FirstDueUtc, ReminderSnoozeOption.TenMinutes, null).Succeeded,
              "#404 deliver & snooze during confirmation");
        var commitTimeState404 = ws.Snapshot.Settings.ReminderStates[singleDelRepeatRule.Id];
        Check(ws.ApplyWithUndo(new DeleteNoteChange(id404A), WorkspaceUndoSurface.Floating).Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating } &&
              !ws.Snapshot.Settings.ReminderStates.ContainsKey(singleDelRepeatRule.Id),
              "#404 single delete must succeed and offer undo on Floating");

        // Write failure on another completion MUST NOT overwrite or clear existing active Floating undo offer
        files.FailNextWrite = true;
        var failedComp404 = ws.ApplyWithUndo(new SetNoteCompletionChange(id404B, true), WorkspaceUndoSurface.Main);
        files.FailNextWrite = false;
        Check(!failedComp404.Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating, Payload: DeletedRecordUndo { Note.Id: var keptId } } &&
              keptId == id404A,
              "#404 failed completion write must not overwrite or clear existing active undo offer");

        // External delete of already-missing note during confirmation -> fails cleanly, does not resurrect or overwrite active undo
        var missingSingleDel404 = ws.ApplyWithUndo(new DeleteNoteChange("non-existent-404"), WorkspaceUndoSurface.Main);
        Check(!missingSingleDel404.Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating, Payload: DeletedRecordUndo { Note.Id: var stillKeptId } } &&
              stillKeptId == id404A,
              "#404 deleting already-missing note must fail without producing invalid undo or overwriting active undo");

        // Write failure on Undo MUST preserve payload and exact remaining time, then retry succeeds with exact original list order & state
        clock.UtcNow = base404.AddMinutes(5).AddSeconds(4); // 4s elapsed, 6s remaining
        ws.SetUndoHovered(WorkspaceUndoSurface.Floating, true); // paused with 6s left
        clock.UtcNow = base404.AddMinutes(5).AddSeconds(20); // 16s while hovered -> still paused
        ws.ExpireUndoIfDue();
        Check(ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating }, "#404 hover must pause expiry");
        files.FailNextWrite = true;
        var failedUndo404 = ws.Undo(WorkspaceUndoSurface.Floating);
        files.FailNextWrite = false;
        Check(!failedUndo404.Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating } &&
              !ws.Snapshot.Settings.Notes.Any(n => n.Id == id404A),
              "#404 failed undo must retain payload without consuming it");
        ws.SetUndoHovered(WorkspaceUndoSurface.Floating, false); // resume with 6s left
        clock.UtcNow = base404.AddMinutes(5).AddSeconds(25); // 5s of remaining 6s -> still alive
        ws.ExpireUndoIfDue();
        Check(ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating }, "#404 undo must remain alive during exact remaining 6s after failed retry");
        var retryUndo404 = ws.Undo(WorkspaceUndoSurface.Floating);
        var restoredNote404 = ws.Snapshot.Settings.Notes.FirstOrDefault(n => n.Id == id404A);
        Check(retryUndo404.Succeeded &&
              restoredNote404 is not null &&
              restoredNote404.TagIds.SequenceEqual(new[] { t404.Id }) &&
              ws.Snapshot.Settings.Notes.Select(n => n.Id).SequenceEqual(noteOrderBeforeSingleDel) &&
              ws.Snapshot.AllNotes.Select(n => n.Id).SequenceEqual(visibleOrderBeforeSingleDel) &&
              ws.Snapshot.Settings.ReminderStates[singleDelRepeatRule.Id] == commitTimeState404 &&
              ws.UndoOffer is null,
              $"#404 single note delete undo must restore exact insertion/display order, tags, and commit-time reminder state: rawMatch={ws.Snapshot.Settings.Notes.Select(n => n.Id).SequenceEqual(noteOrderBeforeSingleDel)} displayMatch={ws.Snapshot.AllNotes.Select(n => n.Id).SequenceEqual(visibleOrderBeforeSingleDel)}");

        // 2. Single countdown delete undo restores exact order even among equal-TargetUtc countdowns
        var sameTarget404 = base404.AddDays(10);
        Check(ws.Apply(new SaveCountdownChange(null, "404-同刻倒计时甲", sameTarget404, new[] { t404.Id })).Succeeded &&
              ws.Apply(new SaveCountdownChange(null, "404-同刻倒计时乙", sameTarget404, Array.Empty<string>())).Succeeded,
              "#404 seed equal-target countdowns");
        var cdOrderBefore404 = ws.Snapshot.Settings.Countdowns.Select(c => c.Id).ToArray();
        var cdFirst404 = ws.Snapshot.Settings.Countdowns.Single(c => c.Name == "404-同刻倒计时甲").Id;
        Check(ws.ApplyWithUndo(new DeleteCountdownChange(cdFirst404), WorkspaceUndoSurface.Main).Succeeded &&
              ws.Undo(WorkspaceUndoSurface.Main).Succeeded &&
              ws.Snapshot.Settings.Countdowns.Select(c => c.Id).SequenceEqual(cdOrderBefore404),
              "#404 single countdown delete undo must restore exact original list order");

        // 3. Single completion undo reopens note and advances cursors without backfilling missed occurrences
        clock.UtcNow = base404.AddMinutes(6); // 10:06
        Check(ws.ApplyWithUndo(new SetNoteCompletionChange(id404B, true), WorkspaceUndoSurface.Floating).Succeeded, "#404 complete single note B");
        ws.SetUndoFocused(WorkspaceUndoSurface.Floating, true);
        clock.UtcNow = base404.AddMinutes(37); // 10:37 (missed 10:10 cal, 10:20 & 10:35 repeat)
        ws.ExpireUndoIfDue();
        Check(ws.Undo(WorkspaceUndoSurface.Floating).Succeeded, "#404 undo single note B completion");
        ws.SetUndoFocused(WorkspaceUndoSurface.Floating, false);
        var dueNow404 = ws.GetDueReminderOccurrences(clock.UtcNow)
            .Where(o => o.Rule.Id is "r404-comp-repeat" or "r404-comp-cal" or "r404-comp-once")
            .ToArray();
        Check(!ws.Snapshot.Settings.Notes.Single(n => n.Id == id404B).IsCompleted &&
              dueNow404.Length == 0 &&
              ws.Snapshot.Settings.ReminderStates[singleCompleteRepeatRule.Id].HandledThroughUtc == base404.AddMinutes(35) &&
              ws.Snapshot.Settings.ReminderStates[singleCompleteCalRule.Id].HandledThroughUtc == base404.AddMinutes(10) &&
              ws.GetDueReminderOccurrences(base404.AddMinutes(50)).Any(o => o.Rule.Id == singleCompleteRepeatRule.Id) &&
              ws.GetDueReminderOccurrences(singleCompleteFutureRule.ScheduledUtc).Any(o => o.Rule.Id == singleCompleteFutureRule.Id),
              $"#404 single completion undo must reopen without backfilling missed occurrences while preserving future ones: dueNow={dueNow404.Length}");

        // 4. Alternating single <-> batch <-> Main <-> Floating sequence: old offer immediately superseded
        Check(ws.ApplyWithUndo(new SetNoteCompletionChange(id404C, true), WorkspaceUndoSurface.Floating).Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating, Payload: CompletedNoteUndo },
              "#404 step1 floating single complete");
        Check(ws.ApplyWithUndo(new DeleteCountdownChange(cdFirst404), WorkspaceUndoSurface.Main).Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: DeletedRecordUndo } &&
              !ws.Undo(WorkspaceUndoSurface.Floating).Succeeded,
              "#404 step2 main single delete supersedes floating single complete");
        Check(ws.ApplyWithUndo(new SetNotesCompletionChange(new[] { id404A, id404B }, true), WorkspaceUndoSurface.Main).Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: CompletedNotesUndo },
              "#404 step3 main batch complete supersedes main single delete");
        Check(ws.ApplyWithUndo(new DeleteNotesChange(new[] { id404A, id404B }), WorkspaceUndoSurface.Main).Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: DeletedNotesUndo },
              "#404 step4 main batch delete supersedes main batch complete");
        // Undo batch delete restores A & B, then floating completes A -> supersedes
        Check(ws.Undo(WorkspaceUndoSurface.Main).Succeeded && ws.UndoOffer is null, "#404 undo batch delete");
        Check(ws.Apply(new SetNoteCompletionChange(id404A, false)).Succeeded &&
              ws.ApplyWithUndo(new SetNoteCompletionChange(id404A, true), WorkspaceUndoSurface.Floating).Succeeded &&
              ws.UndoOffer is { Surface: WorkspaceUndoSurface.Floating, Payload: CompletedNoteUndo } &&
              !ws.Undo(WorkspaceUndoSurface.Main).Succeeded,
              "#404 step5 floating single complete exclusively active on Floating");

        return failures.ToArray();
    }
}
'@).Replace('__CLASS__', $batchProbeClass)
        $batchCoreRefs = @(
            Get-ChildItem -LiteralPath (Join-Path $netCoreRefPack 'ref\net10.0') -Filter '*.dll' -File |
                ForEach-Object { $_.FullName }
        ) + @($batchCoreDll)
        Add-Type -TypeDefinition $batchProbeSource -ReferencedAssemblies $batchCoreRefs -IgnoreWarnings -WarningAction SilentlyContinue | Out-Null
        $batchProbeDir = Join-Path ([System.IO.Path]::GetTempPath()) ('MinminCountdown-batch-domain-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $batchProbeDir -Force | Out-Null
        try {
            $batchProbeFailures = @(([type]$batchProbeClass)::Run($batchProbeDir))
            Assert-Equal 0 $batchProbeFailures.Count ("#393 batch note domain atomicity, conflict rejection, and undo cursor tests: " + ($batchProbeFailures -join ' | '))
        }
        finally {
            Remove-CountdownIsolatedTestTree -Path $batchProbeDir -AllowedRoot ([System.IO.Path]::GetTempPath())
        }
    }
    finally {
        [System.AppDomain]::CurrentDomain.remove_AssemblyResolve($batchCoreResolver)
    }
}

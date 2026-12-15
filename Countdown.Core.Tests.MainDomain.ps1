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
$floatingBottomStatusDotnet = if ($isCIEnvironment) {
    (Get-Command dotnet -ErrorAction Stop).Path
} else {
    'D:\Codex\tools\dotnet\10.0\dotnet.exe'
}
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

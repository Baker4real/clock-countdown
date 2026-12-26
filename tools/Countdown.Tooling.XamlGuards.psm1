#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ToolingApplicationXamlByName {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $xamlByName = [ordered]@{}
    foreach ($xamlFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.xaml' -File | Sort-Object Name) {
        $xamlByName[$xamlFile.Name] = [System.IO.File]::ReadAllText($xamlFile.FullName)
    }
    $xamlByName
}

function Get-ToolingApplicationCodeByName {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $codeByName = [ordered]@{}
    foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
        $codeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
    }
    $codeByName
}

# 模板自己画焦点的样式要在样式里清掉 FocusVisualStyle，否则键盘获焦时 WPF 另画一层系统默认虚线框（DESIGN.md §4 常驻焦点环）。
function Get-FocusVisualStyleLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $styles = @(foreach ($entry in $XamlByName.GetEnumerator()) {
            foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
                [pscustomobject]@{ File = $entry.Key; Element = $style }
            }
        })
    $stylesByKey = @{}
    foreach ($style in $styles) {
        $key = $style.Element.GetAttribute('Key', $xamlNamespace)
        if (-not $key) { $key = $style.Element.GetAttribute('TargetType') -replace '^\{x:Type\s+|\}$', '' }
        if ($key) { $stylesByKey[$key] = $style.Element }
    }
    $setters = { param($element) @($element.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' }) }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $selfDrawing = 0
    foreach ($style in $styles) {
        $template = @(& $setters $style.Element | Where-Object { $_.GetAttribute('Property') -eq 'Template' } |
            ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
        if ($template.Count -eq 0) { continue }
        $drawsFocus = @($template[0].SelectNodes('.//*') | Where-Object {
                $_.GetAttribute('Name', $xamlNamespace) -eq 'FocusRing' -or
                $_.GetAttribute('Property') -match 'FocusVisualState\.IsKeyboardFocusVisible$'
            }).Count -gt 0
        if (-not $drawsFocus) { continue }
        $selfDrawing++
        $cleared = $false
        $current = $style.Element
        for ($depth = 0; $null -ne $current -and -not $cleared -and $depth -lt 16; $depth++) {
            $cleared = @(& $setters $current | Where-Object {
                    $_.GetAttribute('Property') -eq 'FocusVisualStyle' -and $_.GetAttribute('Value') -eq '{x:Null}'
                }).Count -gt 0
            $basedOn = [regex]::Match($current.GetAttribute('BasedOn'), '^\{StaticResource\s+(?:\{x:Type\s+)?([^\s{}]+)\}?\}$')
            $current = if ($basedOn.Success) { $stylesByKey[$basedOn.Groups[1].Value] } else { $null }
        }
        if (-not $cleared) {
            $name = $style.Element.GetAttribute('Key', $xamlNamespace)
            if (-not $name) { $name = "TargetType=$($style.Element.GetAttribute('TargetType'))" }
            $leaks.Add("$($style.File) 的样式 $name 模板自己画焦点，却没清掉 FocusVisualStyle")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); SelfDrawing = $selfDrawing }
}

function Invoke-ToolingFocusVisualStyleCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    $focusXamlRoot = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
        'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:focus="clr-namespace:MinminCountdown">{0}</ResourceDictionary>'
    $focusRingTemplate = '<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border x:Name="FocusRing" /></ControlTemplate></Setter.Value></Setter>'
    $focusTriggerTemplate = '<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox"><Border x:Name="Box" />' +
        '<ControlTemplate.Triggers><MultiTrigger><MultiTrigger.Conditions><Condition Property="focus:FocusVisualState.IsKeyboardFocusVisible" Value="True" />' +
        '</MultiTrigger.Conditions></MultiTrigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>'
    $focusNullSetter = '<Setter Property="FocusVisualStyle" Value="{x:Null}" />'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'missing-setter'; Leaks = 1; Body = "<Style x:Key=""A"" TargetType=""Button"">$focusRingTemplate</Style>" },
            @{ Name = 'has-setter'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""Button"">$focusNullSetter$focusRingTemplate</Style>" },
            @{ Name = 'trigger-only'; Leaks = 1; Body = "<Style TargetType=""{x:Type CheckBox}"">$focusTriggerTemplate</Style>" },
            @{ Name = 'based-on'; Leaks = 0; Body = "<Style x:Key=""Base"" TargetType=""Button"">$focusNullSetter</Style><Style x:Key=""Derived"" TargetType=""Button"" BasedOn=""{StaticResource Base}"">$focusRingTemplate</Style>" },
            @{ Name = 'element-binding'; Leaks = 0; Body = '<Style TargetType="Border"><Style.Triggers><MultiDataTrigger><MultiDataTrigger.Conditions><Condition Binding="{Binding Path=(focus:FocusVisualState.IsKeyboardFocusVisible), ElementName=Income}" Value="True" /></MultiDataTrigger.Conditions></MultiDataTrigger></Style.Triggers></Style>' }
        )) {
        $caseLeaks = @((Get-FocusVisualStyleLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
    }
    $scan = Get-FocusVisualStyleLeaks -XamlByName $XamlByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) { "扫描 $($XamlByName.Count) 个 XAML，$($scan.SelfDrawing) 个自画焦点的样式都清了 FocusVisualStyle；自检 5 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 挂载 MotionBehavior.IsEnabled="True" 的控件样式，其模板 Surface/Box 若保留非零边框厚度且未由宿主代画焦点，
# 样式（含 BasedOn 链）必须显式设置 BorderBrush（无边框填 Transparent）。
function Get-MotionSurfaceBorderBrushLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $styles = @(foreach ($entry in $XamlByName.GetEnumerator()) {
            foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
                [pscustomobject]@{ File = $entry.Key; Element = $style }
            }
        })
    $stylesByKey = @{}
    foreach ($style in $styles) {
        $key = $style.Element.GetAttribute('Key', $xamlNamespace)
        if (-not $key) { $key = $style.Element.GetAttribute('TargetType') -replace '^\{x:Type\s+|\}$', '' }
        if ($key) { $stylesByKey[$key] = $style.Element }
    }
    $setters = { param($element) @($element.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' }) }
    $resolveChainSetter = {
        param($startElement, [regex] $propertyPattern)
        $current = $startElement
        for ($depth = 0; $null -ne $current -and $depth -lt 16; $depth++) {
            $hit = @(& $setters $current | Where-Object { $_.GetAttribute('Property') -match $propertyPattern } | Select-Object -First 1)
            if ($hit.Count -gt 0) { return $hit[0].GetAttribute('Value') }
            $basedOn = [regex]::Match($current.GetAttribute('BasedOn'), '^\{StaticResource\s+(?:\{x:Type\s+)?([^\s{}]+)\}?\}$')
            $current = if ($basedOn.Success) { $stylesByKey[$basedOn.Groups[1].Value] } else { $null }
        }
        return $null
    }
    $isZeroThickness = {
        param([string] $raw)
        -not [string]::IsNullOrWhiteSpace($raw) -and $raw.Trim() -match '^0(?:\s*,\s*0){0,3}$'
    }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedStyles = 0
    foreach ($style in $styles) {
        $template = @(& $setters $style.Element | Where-Object { $_.GetAttribute('Property') -eq 'Template' } |
            ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
        if ($template.Count -eq 0) { continue }
        $allNodes = @($template[0].SelectNodes('.//*'))
        $motionEnabled = @($allNodes | Where-Object {
                @($_.Attributes | Where-Object { $_.LocalName -eq 'MotionBehavior.IsEnabled' -and $_.Value -eq 'True' }).Count -gt 0
            }).Count -gt 0
        if (-not $motionEnabled) { continue }
        $hostDraws = & $resolveChainSetter $style.Element '(?:^|:|\.)FocusVisualState\.HostDrawsFocus$'
        if ($hostDraws -eq 'True') { continue }
        $surface = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'Surface' } | Select-Object -First 1)
        if ($surface.Count -eq 0) {
            $surface = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'Box' } | Select-Object -First 1)
        }
        if ($surface.Count -eq 0) { continue }
        $surfaceThickness = $surface[0].GetAttribute('BorderThickness')
        if (& $isZeroThickness $surfaceThickness) { continue }
        if ($surfaceThickness -match '^\{TemplateBinding\s+BorderThickness\}$') {
            $styleThickness = & $resolveChainSetter $style.Element '^(?:Control\.)?BorderThickness$'
            if (& $isZeroThickness $styleThickness) { continue }
        }
        $checkedStyles++
        $borderBrushValue = & $resolveChainSetter $style.Element '^(?:Control\.)?BorderBrush$'
        if ([string]::IsNullOrWhiteSpace($borderBrushValue)) {
            $name = $style.Element.GetAttribute('Key', $xamlNamespace)
            if (-not $name) { $name = "TargetType=$($style.Element.GetAttribute('TargetType'))" }
            $leaks.Add("$($style.File):$name")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedStyles = $checkedStyles }
}

function Invoke-ToolingMotionSurfaceBorderBrushCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    $focusXamlRoot = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
        'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:focus="clr-namespace:MinminCountdown">{0}</ResourceDictionary>'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    $motionSurfaceTemplate = '<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToggleButton">' +
        '<Grid focus:MotionBehavior.IsEnabled="True"><Border x:Name="Surface" BorderThickness="{0}" BorderBrush="Transparent" /></Grid>' +
        '</ControlTemplate></Setter.Value></Setter>'
    foreach ($case in @(
            @{ Name = 'missing-borderbrush'; Leaks = 1; Body = "<Style x:Key=""A"" TargetType=""ToggleButton""><Setter Property=""BorderThickness"" Value=""0"" />$($motionSurfaceTemplate -f '1')</Style>" },
            @{ Name = 'explicit-transparent'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""ToggleButton""><Setter Property=""BorderBrush"" Value=""Transparent"" />$($motionSurfaceTemplate -f '1')</Style>" },
            @{ Name = 'based-on-inherits'; Leaks = 0; Body = "<Style x:Key=""Base"" TargetType=""ToggleButton""><Setter Property=""BorderBrush"" Value=""Transparent"" /></Style><Style x:Key=""Derived"" TargetType=""ToggleButton"" BasedOn=""{StaticResource Base}"">$($motionSurfaceTemplate -f '1')</Style>" },
            @{ Name = 'zero-template-bound'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""Button""><Setter Property=""BorderThickness"" Value=""0"" />$($motionSurfaceTemplate -f '{TemplateBinding BorderThickness}')</Style>" },
            @{ Name = 'host-draws-focus'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""Button""><Setter Property=""focus:FocusVisualState.HostDrawsFocus"" Value=""True"" />$($motionSurfaceTemplate -f '1')</Style>" }
        )) {
        $caseLeaks = @((Get-MotionSurfaceBorderBrushLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
    }
    $knownExemptions = [System.Collections.Generic.HashSet[string]]::new([string[]] @(), [System.StringComparer]::Ordinal)
    $scan = Get-MotionSurfaceBorderBrushLeaks -XamlByName $XamlByName
    $actualSet = [System.Collections.Generic.HashSet[string]]::new([string[]] @($scan.Leaks), [System.StringComparer]::Ordinal)
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($leak in $scan.Leaks) {
        if (-not $knownExemptions.Contains($leak)) {
            $failures.Add("$leak 启用了 MotionBehavior 且模板表面有非零边框，样式未显式设置 BorderBrush（会泄漏系统默认 #707070 冷灰边）")
        }
    }
    foreach ($exempt in $knownExemptions) {
        if (-not $actualSet.Contains($exempt)) {
            $failures.Add("豁免项 $exempt 已补齐 BorderBrush：请从 motionBorderKnownExemptions 移除以收紧棘轮")
        }
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "检查 $($scan.CheckedStyles) 个有边框 MotionBehavior 样式（存量豁免 $($knownExemptions.Count) 项）；自检 5 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# WPF TextBoxBase.OnApplyTemplate 在 PART_ContentHost 为 ScrollViewer 时会把控件自身的 Padding 复制给它。
function Get-ContentHostDoublePaddingLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $styles = @(foreach ($entry in $XamlByName.GetEnumerator()) {
            foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
                [pscustomobject]@{ File = $entry.Key; Element = $style }
            }
        })
    $stylesByKey = @{}
    foreach ($style in $styles) {
        $key = $style.Element.GetAttribute('Key', $xamlNamespace)
        if (-not $key) { $key = $style.Element.GetAttribute('TargetType') -replace '^\{x:Type\s+|\}$', '' }
        if ($key) { $stylesByKey[$key] = $style.Element }
    }
    $setters = { param($element) @($element.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' }) }
    $resolveChainSetter = {
        param($startElement, [regex] $propertyPattern)
        $current = $startElement
        for ($depth = 0; $null -ne $current -and $depth -lt 16; $depth++) {
            $hit = @(& $setters $current | Where-Object { $_.GetAttribute('Property') -match $propertyPattern } | Select-Object -First 1)
            if ($hit.Count -gt 0) { return $hit[0].GetAttribute('Value') }
            $basedOn = [regex]::Match($current.GetAttribute('BasedOn'), '^\{StaticResource\s+(?:\{x:Type\s+)?([^\s{}]+)\}?\}$')
            $current = if ($basedOn.Success) { $stylesByKey[$basedOn.Groups[1].Value] } else { $null }
        }
        return $null
    }
    $isZeroThickness = {
        param([string] $raw)
        -not [string]::IsNullOrWhiteSpace($raw) -and $raw.Trim() -match '^0(?:\s*,\s*0){0,3}$'
    }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedHosts = 0
    foreach ($style in $styles) {
        $template = @(& $setters $style.Element | Where-Object { $_.GetAttribute('Property') -eq 'Template' } |
            ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
        if ($template.Count -eq 0) { continue }
        $hosts = @($template[0].SelectNodes('.//*') | Where-Object {
                $_.GetAttribute('Name', $xamlNamespace) -eq 'PART_ContentHost' -and $_.LocalName -eq 'ScrollViewer'
            })
        foreach ($hostNode in $hosts) {
            $checkedHosts++
            $marginAttr = $hostNode.GetAttribute('Margin')
            if ($marginAttr -notmatch '^\{TemplateBinding\s+(?:Control\.)?Padding\}$') { continue }
            $hostPadding = $hostNode.GetAttribute('Padding')
            if (& $isZeroThickness $hostPadding) { continue }
            $stylePadding = & $resolveChainSetter $style.Element '^(?:Control\.)?Padding$'
            if (& $isZeroThickness $stylePadding) { continue }
            $name = $style.Element.GetAttribute('Key', $xamlNamespace)
            if (-not $name) { $name = "TargetType=$($style.Element.GetAttribute('TargetType'))" }
            $leaks.Add("$($style.File):$name")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedHosts = $checkedHosts }
}

function Invoke-ToolingContentHostSinglePaddingCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    $focusXamlRoot = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
        'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:focus="clr-namespace:MinminCountdown">{0}</ResourceDictionary>'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'double-margin-padding'; Leaks = 1; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" /></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'margin-with-zero-host-padding'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" Padding="0" /></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'host-padding-only'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" /></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'zero-style-padding'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Padding" Value="0" /><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" /></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'decorator-host'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><Decorator x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" /></ControlTemplate></Setter.Value></Setter></Style>' }
        )) {
        $caseLeaks = @((Get-ContentHostDoublePaddingLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
    }
    $scan = Get-ContentHostDoublePaddingLeaks -XamlByName $XamlByName
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($leak in $scan.Leaks) {
        $failures.Add("$leak 的 ScrollViewer PART_ContentHost 绑定了 Margin={TemplateBinding Padding} 却未显式设 Padding=""0""，会叠加双重内边距")
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "检查 $($scan.CheckedHosts) 个 ScrollViewer PART_ContentHost 模板；自检 5 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# Button 样式模板含 FocusRing 时可见 Surface 不得设非零内缩 Margin，避免同行按钮矮于输入框。
function Get-ButtonSurfaceInsetMarginLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $isZeroOrNegativeThickness = {
        param([string] $raw)
        [string]::IsNullOrWhiteSpace($raw) -or
        $raw.Trim() -match '^0(?:\s*,\s*0){0,3}$' -or
        $raw.Trim() -match '^-'
    }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedButtons = 0
    foreach ($entry in $XamlByName.GetEnumerator()) {
        foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
            $targetType = $style.GetAttribute('TargetType')
            if ($targetType -notmatch '(?:^|\{x:Type\s+)Button\}?$') { continue }
            $template = @($style.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' -and $_.GetAttribute('Property') -eq 'Template' } |
                ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
            if ($template.Count -eq 0) { continue }
            $allNodes = @($template[0].SelectNodes('.//*'))
            $hasFocusRing = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'FocusRing' }).Count -gt 0
            if (-not $hasFocusRing) { continue }
            $surface = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'Surface' } | Select-Object -First 1)
            if ($surface.Count -eq 0) { continue }
            $checkedButtons++
            $surfaceMargin = $surface[0].GetAttribute('Margin')
            if (& $isZeroOrNegativeThickness $surfaceMargin) { continue }
            $key = $style.GetAttribute('Key', $xamlNamespace)
            $name = if ($key) { $key } else { "TargetType=$targetType" }
            $leaks.Add("$($entry.Key):$name")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedButtons = $checkedButtons }
}

function Invoke-ToolingButtonSurfaceZeroMarginCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    $focusXamlRoot = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
        'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:focus="clr-namespace:MinminCountdown">{0}</ResourceDictionary>'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'numeric-inset-margin'; Leaks = 1; Body = '<Style x:Key="A" TargetType="{x:Type Button}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type Button}"><Grid><Border x:Name="FocusRing" /><Border x:Name="Surface" Margin="2" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'resource-inset-margin'; Leaks = 1; Body = '<Style TargetType="{x:Type Button}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type Button}"><Grid><Border x:Name="FocusRing" /><Border x:Name="Surface" Margin="{DynamicResource FocusBorderThickness}" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'explicit-zero-margin'; Leaks = 0; Body = '<Style x:Key="A" TargetType="{x:Type Button}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type Button}"><Grid><Border x:Name="FocusRing" Margin="-3" /><Border x:Name="Surface" Margin="0" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'omitted-margin'; Leaks = 0; Body = '<Style x:Key="A" TargetType="Button"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Grid><Border x:Name="FocusRing" Margin="-3" /><Border x:Name="Surface" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
            @{ Name = 'toggle-segment-ignored'; Leaks = 0; Body = '<Style x:Key="Seg" TargetType="{x:Type ToggleButton}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type ToggleButton}"><Grid><Border x:Name="FocusRing" /><Border x:Name="Surface" Margin="3" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' }
        )) {
        $caseLeaks = @((Get-ButtonSurfaceInsetMarginLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
    }
    $scan = Get-ButtonSurfaceInsetMarginLeaks -XamlByName $XamlByName
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($leak in $scan.Leaks) {
        $failures.Add("$leak 的 Button 模板同时含 FocusRing 与非零内缩 Surface Margin，会导致同行按钮可见高度矮于输入框")
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "检查 $($scan.CheckedButtons) 个带 FocusRing 的 Button 模板；自检 5 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 每个 XAML 窗口根和纯代码 : Window 子类都必须显式绑定 UiFontFamily。
function Get-WindowUiFontFamilyLeaks {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName
    )
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $leaks = [System.Collections.Generic.List[string]]::new()
    $xamlWindowClasses = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $checkedWindows = 0
    foreach ($entry in $XamlByName.GetEnumerator()) {
        $doc = [xml] $entry.Value
        $root = $doc.DocumentElement
        if ($null -eq $root -or $root.LocalName -ne 'Window') { continue }
        $checkedWindows++
        $className = $root.GetAttribute('Class', $xamlNamespace)
        if (-not [string]::IsNullOrWhiteSpace($className)) {
            [void] $xamlWindowClasses.Add(($className -split '\.')[-1])
        }
        $fontFamily = $root.GetAttribute('FontFamily')
        if ($fontFamily -notmatch '^\{(DynamicResource|StaticResource)\s+UiFontFamily\}$') {
            $leaks.Add("$($entry.Key) 的 <Window> 根缺少 FontFamily=""{DynamicResource UiFontFamily}""")
        }
    }
    $classDeclPattern = [regex]'(?m)\bclass\s+(?<name>[A-Za-z_]\w*)\b'
    $windowSubclassPattern = [regex]'(?m)\bclass\s+(?<name>[A-Za-z_]\w*)\s*:\s*(?:System\.Windows\.)?Window\b'
    $fontBindingPattern = [regex]'SetResourceReference\s*\(\s*(?:(?:Window|Control|TextElement)\.)?FontFamilyProperty\s*,\s*"UiFontFamily"\s*\)|FontFamily\s*=\s*\(FontFamily\)FindResource\(\s*"UiFontFamily"\s*\)'
    foreach ($entry in $CodeByName.GetEnumerator()) {
        $source = [string] $entry.Value
        $allClasses = @($classDeclPattern.Matches($source))
        foreach ($match in $windowSubclassPattern.Matches($source)) {
            $name = $match.Groups['name'].Value
            if ($xamlWindowClasses.Contains($name)) { continue }
            $checkedWindows++
            $nextClass = $allClasses | Where-Object { $_.Index -gt $match.Index } | Select-Object -First 1
            $sliceLength = if ($null -ne $nextClass) { $nextClass.Index - $match.Index } else { $source.Length - $match.Index }
            $slice = $source.Substring($match.Index, $sliceLength)
            if (-not $fontBindingPattern.IsMatch($slice)) {
                $leaks.Add("$($entry.Key) 的 Window 子类 $name 缺少 UiFontFamily 资源绑定（SetResourceReference(Window.FontFamilyProperty, ""UiFontFamily"")）")
            }
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedWindows = $checkedWindows }
}

function Invoke-ToolingWindowUiFontFamilyCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    if ($null -eq $CodeByName) { $CodeByName = Get-ToolingApplicationCodeByName -RepositoryRoot $RepositoryRoot }
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'xaml-missing'; Leaks = 1; Xaml = @{ 'A.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" />' }; Code = @{ 'A.xaml.cs' = 'public sealed partial class WinA : Window { }' } },
            @{ Name = 'xaml-valid'; Leaks = 0; Xaml = @{ 'A.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" FontFamily="{DynamicResource UiFontFamily}" />' }; Code = @{ 'A.xaml.cs' = 'public sealed partial class WinA : Window { }' } },
            @{ Name = 'code-missing'; Leaks = 1; Xaml = @{}; Code = @{ 'B.cs' = 'internal sealed class WinB : Window { public WinB() { Title = "B"; } }' } },
            @{ Name = 'code-valid'; Leaks = 0; Xaml = @{}; Code = @{ 'B.cs' = 'internal sealed class WinB : Window { public WinB() { SetResourceReference(Window.FontFamilyProperty, "UiFontFamily"); } }' } },
            @{ Name = 'two-classes-second-missing'; Leaks = 1; Xaml = @{}; Code = @{ 'Pair.cs' = 'internal sealed class Win1 : Window { public Win1() { SetResourceReference(Window.FontFamilyProperty, "UiFontFamily"); } } internal sealed class Win2 : Window { public Win2() { Title = "2"; } }' } }
        )) {
        $caseLeaks = @((Get-WindowUiFontFamilyLeaks -XamlByName $case.Xaml -CodeByName $case.Code).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
    }
    $scan = Get-WindowUiFontFamilyLeaks -XamlByName $XamlByName -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) { "检查 $($scan.CheckedWindows) 个 Window 子类均显式绑定 UiFontFamily；自检 5 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# XAML 中的纯装饰图像必须使用 local:SilentDecorativeImage（OnCreateAutomationPeer() => null），
# 禁止使用裸 <Image> 避免向讲述人暴露无意义的空 ImageAutomationPeer（#424）。
function Get-RawDecorativeImageLeaks {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName,
        [AllowEmptyCollection()] [string[]] $AllowedLegacyKeys = @()
    )
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $allowedSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $AllowedLegacyKeys, [System.StringComparer]::Ordinal)
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedRawImages = 0
    $silentImages = 0

    foreach ($entry in $XamlByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $doc = [xml]$entry.Value
        $silentImages += @($doc.SelectNodes('//*[local-name()="SilentDecorativeImage"]')).Count
        foreach ($img in @($doc.GetElementsByTagName('Image', $presentation))) {
            $name = $img.GetAttribute('Name', $xamlNamespace)
            if ([string]::IsNullOrWhiteSpace($name)) { $name = $img.GetAttribute('Name') }
            $label = if ([string]::IsNullOrWhiteSpace($name)) { '<unnamed>' } else { $name }
            $key = "${fileName}:${label}"
            if ($allowedSet.Contains($key)) { continue }
            $checkedRawImages++

            $autoName = $img.GetAttribute('AutomationProperties.Name')
            $isNonHitTest = $false
            $cursor = $img
            while ($null -ne $cursor -and $cursor -is [System.Xml.XmlElement]) {
                if ($cursor.GetAttribute('IsHitTestVisible') -ieq 'False') {
                    $isNonHitTest = $true
                    break
                }
                $cursor = $cursor.ParentNode
            }
            $isInformative = (-not [string]::IsNullOrWhiteSpace($autoName)) -and (-not $isNonHitTest)
            if (-not $isInformative) {
                $leaks.Add("${key} 使用了裸装饰 <Image>，请改用 <local:SilentDecorativeImage>")
            }
        }
    }

    [pscustomobject]@{
        Leaks = @($leaks)
        CheckedRawImages = $checkedRawImages
        SilentImages = $silentImages
    }
}

function Invoke-ToolingNoRawDecorativeImageCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    $xamlRoot = '<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
        'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:local="clr-namespace:MinminCountdown">{0}</Grid>'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'raw-unnamed-image'; Leaks = 1; Body = '<Image Source="deco.png" />' },
            @{ Name = 'raw-nonhit-image'; Leaks = 1; Body = '<Image x:Name="Mascot" IsHitTestVisible="False" />' },
            @{ Name = 'raw-named-inside-nonhit-canvas'; Leaks = 1; Body = '<Canvas IsHitTestVisible="False"><Image x:Name="Bg" AutomationProperties.Name="装饰" /></Canvas>' },
            @{ Name = 'silent-decorative-image'; Leaks = 0; Body = '<local:SilentDecorativeImage x:Name="Mascot" Stretch="Uniform" />' },
            @{ Name = 'informative-named-image'; Leaks = 0; Body = '<Image x:Name="Chart" AutomationProperties.Name="月度趋势图" />' }
        )) {
        $caseLeaks = @((Get-RawDecorativeImageLeaks -XamlByName @{ 'Case.xaml' = ($xamlRoot -f $case.Body) }).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }
    $scan = Get-RawDecorativeImageLeaks -XamlByName $XamlByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($XamlByName.Count) 个 XAML，$($scan.SilentImages) 处装饰图均使用 SilentDecorativeImage（裸装饰 <Image>=0，零豁免）；自检 5 例通过"
    } else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 固定尺寸透明分层窗口（<Window AllowsTransparency="True" ResizeMode="NoResize">）在 Windows SetDisplayConfig /
# 跨 DPI WM_DPICHANGED 切换时容易采信缩水建议矩形导致内容硬切；要求 XAML 锁定 Min/Max 尺寸并在后台接入物理 HWND 对账。
function Get-TransparentFixedWindowDpiGuardLeaks {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName
    )
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedWindows = 0

    foreach ($entry in $XamlByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $doc = [xml]$entry.Value
        $root = $doc.DocumentElement
        if ($null -eq $root -or $root.LocalName -ne 'Window') { continue }
        if ($root.GetAttribute('AllowsTransparency') -ine 'True') { continue }
        if ($root.GetAttribute('ResizeMode') -ine 'NoResize') { continue }

        $checkedWindows++
        $w = 0.0; $h = 0.0; $minW = 0.0; $maxW = 0.0; $minH = 0.0; $maxH = 0.0
        $wOk = [double]::TryParse($root.GetAttribute('Width'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$w)
        $hOk = [double]::TryParse($root.GetAttribute('Height'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$h)
        $minWOk = [double]::TryParse($root.GetAttribute('MinWidth'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$minW)
        $maxWOk = [double]::TryParse($root.GetAttribute('MaxWidth'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$maxW)
        $minHOk = [double]::TryParse($root.GetAttribute('MinHeight'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$minH)
        $maxHOk = [double]::TryParse($root.GetAttribute('MaxHeight'), [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$maxH)

        $sizeLocked = $wOk -and $hOk -and $minWOk -and $maxWOk -and $minHOk -and $maxHOk -and
            ([Math]::Abs($minW - $w) -le 0.01) -and ([Math]::Abs($maxW - $w) -le 0.01) -and
            ([Math]::Abs($minH - $h) -le 0.01) -and ([Math]::Abs($maxH - $h) -le 0.01)
        if (-not $sizeLocked) {
            $leaks.Add("${fileName} 是固定尺寸透明窗，但未在 XAML 同时锁定与 Width/Height 一致的 MinWidth/MaxWidth/MinHeight/MaxHeight")
        }

        $classAttr = $root.GetAttribute('Class', $xamlNamespace)
        $baseName = if (-not [string]::IsNullOrWhiteSpace($classAttr)) {
            ($classAttr -split '\.')[-1]
        } else {
            [System.IO.Path]::GetFileNameWithoutExtension($fileName)
        }
        $matchingCode = @(foreach ($codeEntry in $CodeByName.GetEnumerator()) {
                if ($codeEntry.Key -eq "${baseName}.xaml.cs" -or $codeEntry.Key -like "${baseName}.*.cs") {
                    [string]$codeEntry.Value
                }
            }) -join "`n"
        $hasDpiWire = $matchingCode -match '\bDpiChanged\s*\+='
        $hasPhysicalReconcile = ($matchingCode -match '\bSetWindowPos\s*\(') -and ($matchingCode -match '\bGetWindowRect\s*\(')
        if (-not ($hasDpiWire -and $hasPhysicalReconcile)) {
            $leaks.Add("${fileName} 对应后台（${baseName}*.cs）未接入 DpiChanged 物理 HWND 尺寸对账（需同时调用 GetWindowRect 与 SetWindowPos）")
        }
    }

    [pscustomobject]@{
        Leaks = @($leaks)
        CheckedWindows = $checkedWindows
    }
}

function Invoke-ToolingTransparentFixedWindowDpiGuardCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $XamlByName,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $XamlByName) { $XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $RepositoryRoot }
    if ($null -eq $CodeByName) { $CodeByName = Get-ToolingApplicationCodeByName -RepositoryRoot $RepositoryRoot }
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    $goodCode = @{ 'WinA.xaml.cs' = 'public sealed partial class WinA : Window { WinA() { DpiChanged += (_, _) => Reconcile(); } void Reconcile() { PInvoke.GetWindowRect(h, out var r); PInvoke.SetWindowPos(h, default, 0, 0, w, hh, flags); } }' }
    foreach ($case in @(
            @{ Name = 'missing-minmax-lock'; Leaks = 1; Xaml = @{ 'WinA.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" AllowsTransparency="True" ResizeMode="NoResize" Width="520" Height="390" />' }; Code = $goodCode },
            @{ Name = 'missing-dpi-physical-reconcile'; Leaks = 1; Xaml = @{ 'WinA.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" AllowsTransparency="True" ResizeMode="NoResize" Width="520" Height="390" MinWidth="520" MaxWidth="520" MinHeight="390" MaxHeight="390" />' }; Code = @{ 'WinA.xaml.cs' = 'public sealed partial class WinA : Window { }' } },
            @{ Name = 'popup-transparent-allowed'; Leaks = 0; Xaml = @{ 'Main.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.Main"><Popup AllowsTransparency="True" /></Window>' }; Code = @{} },
            @{ Name = 'non-transparent-noresize-allowed'; Leaks = 0; Xaml = @{ 'Dlg.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.Dlg" ResizeMode="NoResize" Width="400" Height="300" />' }; Code = @{} },
            @{ Name = 'locked-and-reconciled-allowed'; Leaks = 0; Xaml = @{ 'WinA.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" AllowsTransparency="True" ResizeMode="NoResize" Width="520" Height="390" MinWidth="520" MaxWidth="520" MinHeight="390" MaxHeight="390" />' }; Code = $goodCode }
        )) {
        $caseLeaks = @((Get-TransparentFixedWindowDpiGuardLeaks -XamlByName $case.Xaml -CodeByName $case.Code).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }
    $scan = Get-TransparentFixedWindowDpiGuardLeaks -XamlByName $XamlByName -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($XamlByName.Count) 个 XAML，$($scan.CheckedWindows) 个固定尺寸透明窗均锁定 Min/Max 并接入物理 HWND DPI 对账；自检 5 例通过"
    } else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

Export-ModuleMember -Function `
    Get-ToolingApplicationXamlByName,
    Get-ToolingApplicationCodeByName,
    Get-FocusVisualStyleLeaks,
    Invoke-ToolingFocusVisualStyleCheck,
    Get-MotionSurfaceBorderBrushLeaks,
    Invoke-ToolingMotionSurfaceBorderBrushCheck,
    Get-ContentHostDoublePaddingLeaks,
    Invoke-ToolingContentHostSinglePaddingCheck,
    Get-ButtonSurfaceInsetMarginLeaks,
    Invoke-ToolingButtonSurfaceZeroMarginCheck,
    Get-WindowUiFontFamilyLeaks,
    Invoke-ToolingWindowUiFontFamilyCheck,
    Get-RawDecorativeImageLeaks,
    Invoke-ToolingNoRawDecorativeImageCheck,
    Get-TransparentFixedWindowDpiGuardLeaks,
    Invoke-ToolingTransparentFixedWindowDpiGuardCheck

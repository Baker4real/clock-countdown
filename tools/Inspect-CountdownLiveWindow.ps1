#requires -Version 7.0
<#
.SYNOPSIS
只读检查当前桌面运行中的 MinminCountdown 窗口物理尺寸、显示器 DPI、工作区边界与可选 PrintWindow 实拍。
.DESCRIPTION
面向 implement-spec 活面核验与 retro 盲区抽检的只读诊断入口，不修改应用状态、不移动窗口、不改注册表或设置。
通过 Win32 GetWindowRect / GetDpiForWindow / GetMonitorInfoW 核对悬浮窗物理像素是否与 520x390 DIP × (DPI/96) 匹配，
并在传入 -CapturePath 时经 PrintWindow(PW_RENDERFULLCONTENT) 与纯托管 ZLib PNG 编码写出 PNG 截图（零 WPF/System.Drawing 依赖）。
传 -SelfTest 时仅验证几何裁切判定逻辑（含 120 DPI 542x407 历史缩水反例）与 PNG 编码，不查询真实桌面进程。
#>
[CmdletBinding()]
param(
    [int] $ProcessId = 0,
    [string] $CapturePath = '',
    [double] $ExpectedLogicalWidth = 520.0,
    [double] $ExpectedLogicalHeight = 390.0,
    [int] $TolerancePx = 1,
    [switch] $SelfTest,
    [switch] $Json
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$nativeHelpersPath = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Countdown.NativeHelpers.psm1'))
$loadedNativeHelpers = @(Get-Module -Name 'Countdown.NativeHelpers')
if (-not ($loadedNativeHelpers.Count -eq 1 -and -not [string]::IsNullOrWhiteSpace($loadedNativeHelpers[0].Path) -and
        [string]::Equals([System.IO.Path]::GetFullPath($loadedNativeHelpers[0].Path), $nativeHelpersPath, [System.StringComparison]::OrdinalIgnoreCase))) {
    Import-Module -Name $nativeHelpersPath -Force
}

function Initialize-CountdownLiveWindowInspectorNative {
    if ('CountdownLiveWindowInspectorNative' -as [type]) { return }
    $source = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

public sealed class CountdownLiveWindowSnapshot
{
    public long Hwnd { get; set; }
    public int ProcessId { get; set; }
    public string Title { get; set; } = string.Empty;
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int Dpi { get; set; }
    public int WorkLeft { get; set; }
    public int WorkTop { get; set; }
    public int WorkRight { get; set; }
    public int WorkBottom { get; set; }
}

public static class CountdownLiveWindowInspectorNative
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint PW_RENDERFULLCONTENT = 2;
    private const int BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    public static CountdownLiveWindowSnapshot[] ListVisibleWindows(int targetProcessId)
    {
        var results = new List<CountdownLiveWindowSnapshot>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (targetProcessId > 0 && (int)pid != targetProcessId) return true;
            if (!GetWindowRect(hWnd, out RECT rect)) return true;
            if (rect.Right - rect.Left <= 0 || rect.Bottom - rect.Top <= 0) return true;

            var sb = new StringBuilder(256);
            GetWindowTextW(hWnd, sb, sb.Capacity);
            int dpi = (int)GetDpiForWindow(hWnd);
            if (dpi <= 0) dpi = 96;

            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            var mon = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
            if (mon != IntPtr.Zero) GetMonitorInfoW(mon, ref mi);

            results.Add(new CountdownLiveWindowSnapshot
            {
                Hwnd = hWnd.ToInt64(),
                ProcessId = (int)pid,
                Title = sb.ToString(),
                Left = rect.Left,
                Top = rect.Top,
                Right = rect.Right,
                Bottom = rect.Bottom,
                Dpi = dpi,
                WorkLeft = mi.rcWork.Left,
                WorkTop = mi.rcWork.Top,
                WorkRight = mi.rcWork.Right,
                WorkBottom = mi.rcWork.Bottom
            });
            return true;
        }, IntPtr.Zero);
        return results.ToArray();
    }

    public static bool CaptureWindowPng(long hwndValue, string outputPath)
    {
        IntPtr hWnd = new IntPtr(hwndValue);
        if (!GetWindowRect(hWnd, out RECT rect)) return false;
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) return false;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        IntPtr memDc = IntPtr.Zero;
        IntPtr bmp = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;
            bmp = CreateCompatibleBitmap(screenDc, width, height);
            if (bmp == IntPtr.Zero) return false;
            oldObj = SelectObject(memDc, bmp);
            bool rendered = PrintWindow(hWnd, memDc, PW_RENDERFULLCONTENT);
            if (!rendered) rendered = PrintWindow(hWnd, memDc, 0);
            if (!rendered) return false;

            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB
            };
            byte[] bgra = new byte[width * height * 4];
            int scanLines = GetDIBits(memDc, bmp, 0, (uint)height, bgra, ref bmi, DIB_RGB_COLORS);
            if (scanLines != height) return false;
            WriteRgbaPngFromBgra(outputPath, width, height, bgra);
            return true;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldObj);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static void WriteRgbaPngFromBgra(string outputPath, int width, int height, byte[] bgra)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (bgra == null || bgra.Length < width * height * 4) throw new ArgumentException("BGRA buffer too small.", nameof(bgra));

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        byte[] raw = new byte[height * (1 + width * 4)];
        int dst = 0;
        for (int y = 0; y < height; y++)
        {
            raw[dst++] = 0; // PNG filter type None
            int rowStart = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int src = rowStart + x * 4;
                raw[dst++] = bgra[src + 2]; // R
                raw[dst++] = bgra[src + 1]; // G
                raw[dst++] = bgra[src + 0]; // B
                raw[dst++] = bgra[src + 3]; // A
            }
        }

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }
            compressed = ms.ToArray();
        }

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);

        byte[] ihdr = new byte[13];
        WriteBigEndianUInt32(ihdr, 0, (uint)width);
        WriteBigEndianUInt32(ihdr, 4, (uint)height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(fs, "IHDR", ihdr);
        WriteChunk(fs, "IDAT", compressed);
        WriteChunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        byte[] lenBuf = new byte[4];
        WriteBigEndianUInt32(lenBuf, 0, (uint)data.Length);
        byte[] typeBuf = Encoding.ASCII.GetBytes(type);
        stream.Write(lenBuf, 0, 4);
        stream.Write(typeBuf, 0, 4);
        if (data.Length > 0) stream.Write(data, 0, data.Length);
        uint crc = ComputeCrc32(typeBuf, data);
        byte[] crcBuf = new byte[4];
        WriteBigEndianUInt32(crcBuf, 0, crc);
        stream.Write(crcBuf, 0, 4);
    }

    private static void WriteBigEndianUInt32(byte[] buf, int offset, uint value)
    {
        buf[offset] = (byte)((value >> 24) & 0xFF);
        buf[offset + 1] = (byte)((value >> 16) & 0xFF);
        buf[offset + 2] = (byte)((value >> 8) & 0xFF);
        buf[offset + 3] = (byte)(value & 0xFF);
    }

    private static uint ComputeCrc32(byte[] part1, byte[] part2)
    {
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, part1);
        crc = UpdateCrc32(crc, part2);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc32(uint crc, byte[] data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
            }
        }
        return crc;
    }
}
'@
    Import-CountdownCachedCSharpType `
        -TypeNames @('CountdownLiveWindowSnapshot', 'CountdownLiveWindowInspectorNative') `
        -CacheName 'CountdownLiveWindowInspectorNative' `
        -Source $source
}

function Test-CountdownLiveWindowGeometry {
    param(
        [Parameter(Mandatory)] [int] $PhysicalWidth,
        [Parameter(Mandatory)] [int] $PhysicalHeight,
        [Parameter(Mandatory)] [int] $Dpi,
        [int] $Left = 0,
        [int] $Top = 0,
        [int] $WorkLeft = 0,
        [int] $WorkTop = 0,
        [int] $WorkRight = 3840,
        [int] $WorkBottom = 2160,
        [double] $LogicalWidth = 520.0,
        [double] $LogicalHeight = 390.0,
        [int] $AllowedTolerancePx = 1
    )

    $effectiveDpi = if ($Dpi -gt 0) { $Dpi } else { 96 }
    $expectedWidth = [int] [Math]::Round($LogicalWidth * $effectiveDpi / 96.0, [MidpointRounding]::AwayFromZero)
    $expectedHeight = [int] [Math]::Round($LogicalHeight * $effectiveDpi / 96.0, [MidpointRounding]::AwayFromZero)
    $widthDelta = $PhysicalWidth - $expectedWidth
    $heightDelta = $PhysicalHeight - $expectedHeight
    $sizeMatched = ([Math]::Abs($widthDelta) -le $AllowedTolerancePx) -and ([Math]::Abs($heightDelta) -le $AllowedTolerancePx)
    $clipped = ($PhysicalWidth -lt ($expectedWidth - $AllowedTolerancePx)) -or ($PhysicalHeight -lt ($expectedHeight - $AllowedTolerancePx))
    $right = $Left + $PhysicalWidth
    $bottom = $Top + $PhysicalHeight
    $withinWorkArea = ($WorkRight -le $WorkLeft -or $WorkBottom -le $WorkTop) -or (
        $Left -ge ($WorkLeft - $AllowedTolerancePx) -and
        $Top -ge ($WorkTop - $AllowedTolerancePx) -and
        $right -le ($WorkRight + $AllowedTolerancePx) -and
        $bottom -le ($WorkBottom + $AllowedTolerancePx)
    )

    [pscustomobject]@{
        dpi = $effectiveDpi
        physicalWidth = $PhysicalWidth
        physicalHeight = $PhysicalHeight
        expectedPhysicalWidth = $expectedWidth
        expectedPhysicalHeight = $expectedHeight
        widthDeltaPx = $widthDelta
        heightDeltaPx = $heightDelta
        sizeMatched = $sizeMatched
        clipped = $clipped
        withinWorkArea = $withinWorkArea
    }
}

if ($SelfTest) {
    Initialize-CountdownLiveWindowInspectorNative
    $failures = [System.Collections.Generic.List[string]]::new()

    $ok144 = Test-CountdownLiveWindowGeometry -PhysicalWidth 780 -PhysicalHeight 585 -Dpi 144 -Left 100 -Top 100 -WorkRight 2560 -WorkBottom 1400
    if (-not $ok144.sizeMatched -or $ok144.clipped -or -not $ok144.withinWorkArea) {
        $failures.Add("144 DPI 正常 780x585 应判通过：$($ok144 | ConvertTo-Json -Compress)")
    }

    $ok120 = Test-CountdownLiveWindowGeometry -PhysicalWidth 650 -PhysicalHeight 488 -Dpi 120 -Left 100 -Top 100 -WorkRight 2560 -WorkBottom 1400
    if (-not $ok120.sizeMatched -or $ok120.clipped -or -not $ok120.withinWorkArea) {
        $failures.Add("120 DPI 正常 650x488 应判通过：$($ok120 | ConvertTo-Json -Compress)")
    }

    # 历史真实逃逸缺陷反例：144->120 DPI 切换时悬浮窗二次缩水为 542x407 px，右侧玩偶被硬切。
    $bug120 = Test-CountdownLiveWindowGeometry -PhysicalWidth 542 -PhysicalHeight 407 -Dpi 120 -Left 100 -Top 100 -WorkRight 2560 -WorkBottom 1400
    if ($bug120.sizeMatched -or -not $bug120.clipped -or $bug120.expectedPhysicalWidth -ne 650 -or $bug120.expectedPhysicalHeight -ne 488) {
        $failures.Add("120 DPI 历史缩水反例 542x407 必须检出 clipped=true：$($bug120 | ConvertTo-Json -Compress)")
    }

    $offscreen = Test-CountdownLiveWindowGeometry -PhysicalWidth 780 -PhysicalHeight 585 -Dpi 144 -Left 2000 -Top 100 -WorkRight 2560 -WorkBottom 1400
    if ($offscreen.withinWorkArea) {
        $failures.Add("越出工作区右缘 2780 > 2560 必须检出 withinWorkArea=false：$($offscreen | ConvertTo-Json -Compress)")
    }

    # 验证纯托管 PNG 编码器（无 WPF/System.Drawing 依赖）可输出合法 8 字节 PNG 签名与 IHDR 尺寸。
    $tmpPng = Join-Path ([System.IO.Path]::GetTempPath()) ("minmin-live-inspector-selftest-" + [guid]::NewGuid().ToString('N') + '.png')
    try {
        $bgra = [byte[]] @(255, 128, 64, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255)
        [CountdownLiveWindowInspectorNative]::WriteRgbaPngFromBgra($tmpPng, 2, 2, $bgra)
        $bytes = [System.IO.File]::ReadAllBytes($tmpPng)
        $pngHeaderHex = [Convert]::ToHexString($bytes[0..7])
        if ($pngHeaderHex -ne '89504E470D0A1A0A' -or $bytes.Length -lt 45) {
            $failures.Add("PNG 编码器头签名或长度异常：header=$pngHeaderHex len=$($bytes.Length)")
        }
    }
    finally {
        if (Test-Path -LiteralPath $tmpPng) { [System.IO.File]::Delete($tmpPng) }
    }

    $selfReport = [pscustomobject]@{
        Valid = ($failures.Count -eq 0)
        Cases = 5
        Failures = @($failures)
    }
    if ($Json) { $selfReport | ConvertTo-Json -Depth 6 } else { $selfReport | ConvertTo-Json -Depth 6 }
    if ($failures.Count -gt 0) { exit 1 }
    exit 0
}

Initialize-CountdownLiveWindowInspectorNative
$targetPids = @()
if ($ProcessId -gt 0) {
    $targetPids = @($ProcessId)
}
else {
    $targetPids = @(Get-Process -Name 'MinminCountdown' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
}

$windows = [System.Collections.Generic.List[object]]::new()
foreach ($targetPid in $targetPids) {
    foreach ($snap in @([CountdownLiveWindowInspectorNative]::ListVisibleWindows([int] $targetPid))) {
        $eval = Test-CountdownLiveWindowGeometry `
            -PhysicalWidth $snap.Width `
            -PhysicalHeight $snap.Height `
            -Dpi $snap.Dpi `
            -Left $snap.Left `
            -Top $snap.Top `
            -WorkLeft $snap.WorkLeft `
            -WorkTop $snap.WorkTop `
            -WorkRight $snap.WorkRight `
            -WorkBottom $snap.WorkBottom `
            -LogicalWidth $ExpectedLogicalWidth `
            -LogicalHeight $ExpectedLogicalHeight `
            -AllowedTolerancePx $TolerancePx

        $captured = $false
        $capturedTo = $null
        if (-not [string]::IsNullOrWhiteSpace($CapturePath) -and $windows.Count -eq 0) {
            $captured = [CountdownLiveWindowInspectorNative]::CaptureWindowPng($snap.Hwnd, $CapturePath)
            if ($captured) { $capturedTo = [System.IO.Path]::GetFullPath($CapturePath) }
        }

        $windows.Add([ordered]@{
                processId = $snap.ProcessId
                hwnd = ('0x{0:X}' -f $snap.Hwnd)
                title = $snap.Title
                bounds = [ordered]@{ left = $snap.Left; top = $snap.Top; right = $snap.Right; bottom = $snap.Bottom }
                workArea = [ordered]@{ left = $snap.WorkLeft; top = $snap.WorkTop; right = $snap.WorkRight; bottom = $snap.WorkBottom }
                geometry = $eval
                captured = $captured
                capturePath = $capturedTo
            })
    }
}

$output = [pscustomobject]@{
    schemaVersion = 1
    found = ($windows.Count -gt 0)
    windowCount = $windows.Count
    windows = @($windows)
}
$output | ConvertTo-Json -Depth 8 -EscapeHandling EscapeNonAscii
if ($windows.Count -eq 0) { exit 2 }
exit 0

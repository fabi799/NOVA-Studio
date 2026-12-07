param(
    [string]$OutDir = "",
    [int]$Repetitions = 3,
    [int]$MeasureSeconds = 20,
    [int]$WarmupSeconds = 3,
    [string]$GitExe = "C:\Program Files\Git\cmd\git.exe"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $env:TEMP ("nova_gpu_ab_" + (Get-Date -Format "yyyyMMdd_HHmmss"))
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# Compile deterministic hardware-accelerated OpenGL 3D workload (uncapped via wglSwapIntervalEXT(0))
$glHarnessCs = Join-Path $OutDir "NovaGlWorkload.cs"
$glHarnessExe = Join-Path $OutDir "NovaGlWorkload.exe"

@'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

public static class NovaGlWorkload
{
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint CS_OWNDC = 0x0020;
    private const uint PFD_DRAW_TO_WINDOW = 0x00000004;
    private const uint PFD_SUPPORT_OPENGL = 0x00000020;
    private const uint PFD_DOUBLEBUFFER = 0x00000001;
    private const byte PFD_TYPE_RGBA = 0;
    private const uint GL_COLOR_BUFFER_BIT = 0x00004000;
    private const uint GL_DEPTH_BUFFER_BIT = 0x00000100;
    private const uint GL_TRIANGLES = 0x0004;
    private const uint GL_DEPTH_TEST = 0x0B71;
    private const uint GL_RENDERER = 0x1F01;
    private const uint GL_VENDOR = 0x1F00;
    private const uint PM_REMOVE = 0x0001;
    private const uint WM_QUIT = 0x0012;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style;
        public WndProc lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PIXELFORMATDESCRIPTOR
    {
        public ushort nSize;
        public ushort nVersion;
        public uint dwFlags;
        public byte iPixelType;
        public byte cColorBits;
        public byte cRedBits, cRedShift, cGreenBits, cGreenShift, cBlueBits, cBlueShift;
        public byte cAlphaBits, cAlphaShift, cAccumBits, cAccumRedBits, cAccumGreenBits, cAccumBlueBits, cAccumAlphaBits;
        public byte cDepthBits;
        public byte cStencilBits;
        public byte cAuxBuffers;
        public byte iLayerType;
        public byte bReserved;
        public uint dwLayerMask;
        public uint dwVisibleMask;
        public uint dwDamageMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool WglSwapIntervalEXT(int interval);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS lpWndClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);

    [DllImport("gdi32.dll")] private static extern int ChoosePixelFormat(IntPtr hdc, ref PIXELFORMATDESCRIPTOR ppfd);
    [DllImport("gdi32.dll")] private static extern bool SetPixelFormat(IntPtr hdc, int iPixelFormat, ref PIXELFORMATDESCRIPTOR ppfd);
    [DllImport("gdi32.dll")] private static extern bool SwapBuffers(IntPtr hdc);

    [DllImport("opengl32.dll")] private static extern IntPtr wglCreateContext(IntPtr hdc);
    [DllImport("opengl32.dll")] private static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);
    [DllImport("opengl32.dll")] private static extern bool wglDeleteContext(IntPtr hglrc);
    [DllImport("opengl32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr wglGetProcAddress(string name);
    [DllImport("opengl32.dll")] private static extern void glViewport(int x, int y, int w, int h);
    [DllImport("opengl32.dll")] private static extern void glEnable(uint cap);
    [DllImport("opengl32.dll")] private static extern void glClearColor(float r, float g, float b, float a);
    [DllImport("opengl32.dll")] private static extern void glClear(uint mask);
    [DllImport("opengl32.dll")] private static extern void glLoadIdentity();
    [DllImport("opengl32.dll")] private static extern void glRotatef(float angle, float x, float y, float z);
    [DllImport("opengl32.dll")] private static extern void glBegin(uint mode);
    [DllImport("opengl32.dll")] private static extern void glEnd();
    [DllImport("opengl32.dll")] private static extern void glColor3f(float r, float g, float b);
    [DllImport("opengl32.dll")] private static extern void glVertex3f(float x, float y, float z);
    [DllImport("opengl32.dll")] private static extern IntPtr glGetString(uint name);
    [DllImport("opengl32.dll")] private static extern void glFinish();

    public static int Main(string[] args)
    {
        int warmupSec = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 3;
        int measureSec = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 20;
        string outJson = args.Length > 2 ? args[2] : "gl_result.json";

        IntPtr hInst = GetModuleHandle(null);
        WndProc proc = DefWindowProc;
        WNDCLASS wc = new WNDCLASS
        {
            style = CS_OWNDC,
            lpfnWndProc = proc,
            hInstance = hInst,
            lpszClassName = "NovaGlBenchWnd"
        };
        RegisterClass(ref wc);

        IntPtr hwnd = CreateWindowEx(0, wc.lpszClassName, "NOVA 3D GPU A/B Workload (OpenGL)",
            WS_OVERLAPPEDWINDOW | WS_VISIBLE, 80, 80, 1280, 720, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        IntPtr hdc = GetDC(hwnd);

        PIXELFORMATDESCRIPTOR pfd = new PIXELFORMATDESCRIPTOR
        {
            nSize = (ushort)Marshal.SizeOf(typeof(PIXELFORMATDESCRIPTOR)),
            nVersion = 1,
            dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER,
            iPixelType = PFD_TYPE_RGBA,
            cColorBits = 32,
            cDepthBits = 24
        };
        int pf = ChoosePixelFormat(hdc, ref pfd);
        SetPixelFormat(hdc, pf, ref pfd);
        IntPtr hglrc = wglCreateContext(hdc);
        wglMakeCurrent(hdc, hglrc);

        IntPtr swapPtr = wglGetProcAddress("wglSwapIntervalEXT");
        bool vsyncDisabled = false;
        if (swapPtr != IntPtr.Zero)
        {
            WglSwapIntervalEXT swapFn = (WglSwapIntervalEXT)Marshal.GetDelegateForFunctionPointer(swapPtr, typeof(WglSwapIntervalEXT));
            vsyncDisabled = swapFn(0);
        }

        string renderer = Marshal.PtrToStringAnsi(glGetString(GL_RENDERER)) ?? "unknown";
        string vendor = Marshal.PtrToStringAnsi(glGetString(GL_VENDOR)) ?? "unknown";

        glViewport(0, 0, 1280, 720);
        glEnable(GL_DEPTH_TEST);
        glClearColor(0.05f, 0.06f, 0.09f, 1.0f);

        List<double> frameMs = new List<double>(16384);
        Stopwatch totalSw = Stopwatch.StartNew();
        long prevTick = Stopwatch.GetTimestamp();
        double tickToMs = 1000.0 / Stopwatch.Frequency;
        float angle = 0f;
        double warmupMs = warmupSec * 1000.0;
        double endMs = (warmupSec + measureSec) * 1000.0;

        while (totalSw.Elapsed.TotalMilliseconds < endMs)
        {
            MSG msg;
            while (PeekMessage(out msg, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                if (msg.message == WM_QUIT) break;
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            glClear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
            glLoadIdentity();
            glRotatef(angle, 0.35f, 0.8f, 0.25f);

            // Deterministic 18,000-triangle rotating 3D mesh to create real GPU + CPU draw load
            glBegin(GL_TRIANGLES);
            for (int ring = 0; ring < 90; ring++)
            {
                float z0 = -0.8f + ring * (1.6f / 90f);
                float z1 = z0 + (1.6f / 90f);
                float r0 = 0.25f + 0.35f * (float)Math.Sin(ring * 0.14f + angle * 0.02f);
                for (int seg = 0; seg < 100; seg++)
                {
                    float a0 = seg * (6.2831853f / 100f);
                    float a1 = (seg + 1) * (6.2831853f / 100f);
                    float c0 = (float)Math.Cos(a0), s0 = (float)Math.Sin(a0);
                    float c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
                    float cr = 0.2f + 0.8f * (ring / 90f);
                    float cg = 0.3f + 0.6f * (seg / 100f);
                    float cb = 0.9f - 0.5f * (ring / 90f);

                    glColor3f(cr, cg, cb);
                    glVertex3f(r0 * c0, r0 * s0, z0);
                    glVertex3f(r0 * c1, r0 * s1, z0);
                    glVertex3f(r0 * c1, r0 * s1, z1);

                    glVertex3f(r0 * c0, r0 * s0, z0);
                    glVertex3f(r0 * c1, r0 * s1, z1);
                    glVertex3f(r0 * c0, r0 * s0, z1);
                }
            }
            glEnd();
            SwapBuffers(hdc);
            glFinish();

            long nowTick = Stopwatch.GetTimestamp();
            double dtMs = (nowTick - prevTick) * tickToMs;
            prevTick = nowTick;
            angle += 0.9f;

            if (totalSw.Elapsed.TotalMilliseconds >= warmupMs)
            {
                frameMs.Add(dtMs);
            }
        }

        wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
        wglDeleteContext(hglrc);
        ReleaseDC(hwnd, hdc);
        DestroyWindow(hwnd);

        frameMs.Sort();
        int n = frameMs.Count;
        double sumMs = 0;
        for (int i = 0; i < n; i++) sumMs += frameMs[i];
        double meanMs = sumMs / Math.Max(1, n);
        double medianMs = frameMs[n / 2];
        double p95Ms = frameMs[Math.Min(n - 1, (int)Math.Ceiling(0.95 * n) - 1)];
        double p99Ms = frameMs[Math.Min(n - 1, (int)Math.Ceiling(0.99 * n) - 1)];
        double p999Ms = frameMs[Math.Min(n - 1, (int)Math.Ceiling(0.999 * n) - 1)];

        // 1% low = average of worst 1% frametimes converted to FPS; 0.1% low = worst 0.1%
        int worst1Count = Math.Max(1, (int)Math.Ceiling(n * 0.01));
        double worst1Sum = 0;
        for (int i = n - worst1Count; i < n; i++) worst1Sum += frameMs[i];
        double low1Fps = 1000.0 / (worst1Sum / worst1Count);

        int worst01Count = Math.Max(1, (int)Math.Ceiling(n * 0.001));
        double worst01Sum = 0;
        for (int i = n - worst01Count; i < n; i++) worst01Sum += frameMs[i];
        double low01Fps = 1000.0 / (worst01Sum / worst01Count);

        int stutters = 0;
        double stutterThresh = Math.Max(medianMs * 2.0, 16.67);
        for (int i = 0; i < n; i++) if (frameMs[i] > stutterThresh) stutters++;

        double meanFps = 1000.0 / meanMs;
        string json = string.Format(CultureInfo.InvariantCulture,
            "{{\"renderer\":\"{0}\",\"vendor\":\"{1}\",\"vsyncDisabled\":{2},\"frames\":{3},\"meanFps\":{4:F2},\"low1Fps\":{5:F2},\"low01Fps\":{6:F2},\"meanMs\":{7:F3},\"medianMs\":{8:F3},\"p95Ms\":{9:F3},\"p99Ms\":{10:F3},\"p999Ms\":{11:F3},\"microstutters\":{12}}}",
            renderer.Replace("\\", "\\\\").Replace("\"", "\\\""),
            vendor.Replace("\\", "\\\\").Replace("\"", "\\\""),
            vsyncDisabled ? "true" : "false",
            n, meanFps, low1Fps, low01Fps, meanMs, medianMs, p95Ms, p99Ms, p999Ms, stutters);
        File.WriteAllText(outJson, json);
        return 0;
    }
}
'@ | Set-Content -Path $glHarnessCs -Encoding UTF8

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize+ /platform:x64 /out:$glHarnessExe $glHarnessCs
if ($LASTEXITCODE -ne 0) { throw "Failed to compile NovaGlWorkload.exe" }

$nvidiaSmi = Join-Path $env:SystemRoot "System32\nvidia-smi.exe"
$hasNvidia = Test-Path $nvidiaSmi

function Get-GpuSnapshot {
    if (-not $hasNvidia) { return @{ Util = 0.0; Vram = 0.0; Power = 0.0 } }
    try {
        $l = & $nvidiaSmi --query-gpu=utilization.gpu,memory.used,power.draw --format=csv,noheader,nounits 2>$null | Select-Object -First 1
        $p = $l.Split(",") | ForEach-Object { $_.Trim() }
        return @{ Util = [double]$p[0]; Vram = [double]$p[1]; Power = [double]$p[2] }
    } catch { return @{ Util = 0.0; Vram = 0.0; Power = 0.0 } }
}

# Build temporary v4.0.0 worktree for fair comparison
$wtV4 = Join-Path $OutDir "wt-v4"
if (Test-Path $wtV4) { & $GitExe -C $repoRoot worktree remove --force $wtV4 2>$null | Out-Null }
& $GitExe -C $repoRoot worktree add --detach $wtV4 "v4.0.0-baseline" | Out-Null
$v4App = Join-Path $wtV4 "src\NOVA.Studio\Nova\App.cs"
$v4Src = (Get-Content $v4App -Raw).Replace('new Mutex(initiallyOwned: true, "Local\\NOVA-Studio-Desktop"', 'new Mutex(initiallyOwned: true, "Local\\NOVA-Studio-GpuAB-v4"').Replace('Store.Init();', 'Store.Root = Path.Combine(Path.GetTempPath(), "nova_gpuab_v4"); Store.Init();')
Set-Content -Path $v4App -Value $v4Src -Encoding UTF8
dotnet build (Join-Path $wtV4 "src\NOVA.Studio\NOVA.Studio.csproj") -c Release -p:Platform=x64 -m:1 | Out-Null
$v4Exe = (Get-ChildItem -Path (Join-Path $wtV4 "src\NOVA.Studio\bin") -Filter "NOVA.Studio.dll" -Recurse | Where-Object { $_.FullName -notmatch "\\obj\\" } | Select-Object -First 1).FullName

$rc5Exe = (Resolve-Path (Join-Path $repoRoot "src\NOVA.Studio\bin\x64\Release\net10.0-windows7.0\NOVA.Studio.dll")).Path
$isoDir = Join-Path (Join-Path $env:TEMP "nova_iso_gpuab") "data"
New-Item -ItemType Directory -Path $isoDir -Force | Out-Null
'{"StartHidden":true,"SoftwareRender":true}' | Set-Content -Path (Join-Path $isoDir "performance.json") -Encoding UTF8
$v4Data = Join-Path (Join-Path $env:TEMP "nova_gpuab_v4") "data"
New-Item -ItemType Directory -Path $v4Data -Force | Out-Null
'{"StartHidden":true,"SoftwareRender":true}' | Set-Content -Path (Join-Path $v4Data "performance.json") -Encoding UTF8

$configs = @(
    @{ Name = "1_Closed";            Exe = $null;   Args = "" },
    @{ Name = "2_v4.0.0";            Exe = $v4Exe;  Args = "--startup" },
    @{ Name = "3_RC5_Equilibrado";   Exe = $rc5Exe; Args = "--isolated-instance gpuab --startup --force-simulation --profile-override Equilibrado" },
    @{ Name = "4_RC5_Ultraeficiente";Exe = $rc5Exe; Args = "--isolated-instance gpuab --startup --force-simulation --profile-override Ultraeficiente" },
    @{ Name = "5_RC5_ModoGaming";    Exe = $rc5Exe; Args = "--isolated-instance gpuab --startup --force-simulation --profile-override Gaming" },
    @{ Name = "6_RC5_Visual";        Exe = $rc5Exe; Args = "--isolated-instance gpuab --startup --force-simulation --profile-override `"Rendimiento visual`"" }
)

$rows = New-Object System.Collections.Generic.List[object]
$cores = [Environment]::ProcessorCount

try {
    Write-Host "=== NOVA Studio Real GPU/Gaming A/B Suite (OpenGL 3D on RTX 5070) ===" -ForegroundColor Cyan
    for ($r = 1; $r -le $Repetitions; $r++) {
        foreach ($cfg in $configs) {
            Write-Host "  [Rep $r/$Repetitions] $($cfg.Name)..."
            $novaProc = $null
            if ($cfg.Exe) {
                $novaProc = Start-Process -FilePath "dotnet" -ArgumentList ("`"$($cfg.Exe)`" " + $cfg.Args) -PassThru
                Start-Sleep -Seconds 3
            }
            try {
                $resPath = Join-Path $OutDir ("gl_{0}_r{1}.json" -f $cfg.Name, $r)
                $prevCpu = if ($novaProc -and -not $novaProc.HasExited) { $novaProc.TotalProcessorTime.TotalSeconds } else { 0.0 }
                $t0 = Get-Date
                $glProc = Start-Process -FilePath $glHarnessExe -ArgumentList "$WarmupSeconds $MeasureSeconds `"$resPath`"" -PassThru

                $gpuUtilList = New-Object System.Collections.Generic.List[double]
                $gpuVramList = New-Object System.Collections.Generic.List[double]
                $gpuPowerList = New-Object System.Collections.Generic.List[double]
                while (-not $glProc.HasExited) {
                    $g = Get-GpuSnapshot
                    $gpuUtilList.Add($g.Util); $gpuVramList.Add($g.Vram); $gpuPowerList.Add($g.Power)
                    Start-Sleep -Milliseconds 500
                }
                $elapsed = [Math]::Max(1.0, ((Get-Date) - $t0).TotalSeconds)
                $novaCpuPct = 0.0
                $novaPrivMiB = 0.0
                if ($novaProc -and -not $novaProc.HasExited) {
                    $novaProc.Refresh()
                    $novaCpuPct = [Math]::Round((($novaProc.TotalProcessorTime.TotalSeconds - $prevCpu) / ($elapsed * $cores)) * 100.0, 4)
                    $novaPrivMiB = [Math]::Round($novaProc.PrivateMemorySize64 / 1MB, 2)
                }

                $gl = Get-Content $resPath -Raw | ConvertFrom-Json
                $rows.Add([PSCustomObject]@{
                    Config        = $cfg.Name
                    Repetition    = $r
                    Renderer      = $gl.renderer
                    VsyncDisabled = $gl.vsyncDisabled
                    Frames        = $gl.frames
                    MeanFps       = $gl.meanFps
                    Low1Fps       = $gl.low1Fps
                    Low01Fps      = $gl.low01Fps
                    MeanMs        = $gl.meanMs
                    P95Ms         = $gl.p95Ms
                    P99Ms         = $gl.p99Ms
                    Microstutters = $gl.microstutters
                    NovaCpuPct    = $novaCpuPct
                    NovaPrivMiB   = $novaPrivMiB
                    GpuUtilAvgPct = [Math]::Round(($gpuUtilList | Measure-Object -Average).Average, 2)
                    GpuVramAvgMiB = [Math]::Round(($gpuVramList | Measure-Object -Average).Average, 1)
                    GpuPowerAvgW  = [Math]::Round(($gpuPowerList | Measure-Object -Average).Average, 2)
                })
            }
            finally {
                if ($novaProc -and -not $novaProc.HasExited) {
                    $novaProc.CloseMainWindow() | Out-Null
                    Start-Sleep -Milliseconds 1000
                    if (-not $novaProc.HasExited) { $novaProc.Kill() }
                }
            }
        }
    }
    $rows | Export-Csv -Path (Join-Path $OutDir "gpu_gaming_ab_raw.csv") -NoTypeInformation -Encoding UTF8
    $rows | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutDir "gpu_gaming_ab_raw.json") -Encoding UTF8
    Write-Host "=== GPU/Gaming A/B Suite Complete ===" -ForegroundColor Green
}
finally {
    if (Test-Path $wtV4) {
        & $GitExe -C $repoRoot worktree remove --force $wtV4 2>$null | Out-Null
        if (Test-Path $wtV4) { Remove-Item -Recurse -Force $wtV4 -ErrorAction SilentlyContinue }
    }
}

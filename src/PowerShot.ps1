# ============================================================
# PowerShot v3.3 - PowerShell Launcher & Session Manager
# ============================================================

param([switch]$StartInTray)

# The tray launcher has no interactive console. Keep startup failures visible.
$ErrorActionPreference = 'Stop'
trap {
    $detail = $_.Exception.GetBaseException().Message
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show("PowerShot を起動できませんでした。`n$detail", "PowerShot", "OK", "Error")
    exit 1
}

if ($StartInTray) {
    # Avoid creating a console or a Windows Terminal tab for the resident process.
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = Join-Path $PSHOME 'powershell.exe'
    $start.Arguments = '-NoLogo -NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -File "{0}"' -f $PSCommandPath
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    [System.Diagnostics.Process]::Start($start).Dispose()
    return
}

# --- Resolve Paths ---
$scriptPath = Split-Path $MyInvocation.MyCommand.Path -Parent
$cacheDir = Join-Path $scriptPath ".cache"
if (-not (Test-Path $cacheDir)) { New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null }

# --- Load WPF and Drawing Assemblies ---
$assemblies = @("PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml", "System.Drawing", "System.Windows.Forms")
foreach ($asm in $assemblies) { Add-Type -AssemblyName $asm }

# --- Recompile Guard & Caching Logic ---
if (-not ('PowerShot.App.Program' -as [type])) {
    # Include the shared viewer used by the notification area menu.
    $csFiles = Get-ChildItem -LiteralPath $scriptPath -Recurse -Filter *.cs
    
    if (-not $csFiles) { throw "C# ソースファイルが見つかりません。 $scriptPath" }

    # Generate Hash for Caching based on filenames and last modification dates
    $hashInput = ($csFiles | ForEach-Object { $_.FullName + $_.LastWriteTime.Ticks }) -join "|"
    $hash = [BitConverter]::ToString(([System.Security.Cryptography.SHA1]::Create().ComputeHash([System.Text.Encoding]::UTF8.GetBytes($hashInput)))).Replace("-", "").Substring(0, 12)
    $cacheDll = Join-Path $cacheDir "PowerShot_$hash.dll"

    if (Test-Path $cacheDll) {
        try {
            Add-Type -Path $cacheDll -ErrorAction Stop
        } catch {
            Remove-Item $cacheDll -Force
        }
    }

    # If types are still not loaded, compile
    if (-not ('PowerShot.App.Program' -as [type])) {
        Write-Host "Preparing PowerShot (First run or update)..." -ForegroundColor Cyan
        $refs = @(
            "PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml", 
            "System.Drawing", "System.Windows.Forms", "System.Xml", 
            "System.Runtime.Serialization", "System", "System.Core"
        )
        # Clean up old cache files to keep it tidy
        Get-ChildItem -LiteralPath $cacheDir -Filter "PowerShot_*.dll" | Remove-Item -Force -ErrorAction SilentlyContinue
        Add-Type -Path $csFiles.FullName -ReferencedAssemblies $refs -OutputAssembly $cacheDll -OutputType Library
        Add-Type -Path $cacheDll
    }
}

# --- Launch Application ---
[PowerShot.App.Program]::Run($scriptPath)

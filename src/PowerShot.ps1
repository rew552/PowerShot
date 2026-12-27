# ============================================================
# PowerShot v4.1.1 - PowerShell Launcher & Session Manager
# ============================================================

param([switch]$StartInTray, [switch]$Viewer)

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
    if ($Viewer) { $start.Arguments += ' -Viewer' }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    [System.Diagnostics.Process]::Start($start).Dispose()
    return
}

# --- Resolve Paths ---
if (-not ('PowerShot.App.Program' -as [type])) {
    $compiler = & (Join-Path $PSScriptRoot 'CompilerOptions.ps1')
    $cacheDir = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot '.cache')).FullName

    # Extracting an update can preserve both the source length and its timestamp.
    $hashes = (Get-FileHash -LiteralPath $compiler.LiteralPath -Algorithm SHA256).Hash
    $inputs = ($compiler.ReferencedAssemblies + $hashes) -join '|'
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($inputs))
        $key = [BitConverter]::ToString($digest, 0, 8).Replace('-', '')
    } finally { $sha.Dispose() }
    $cacheName = "PowerShot_$key.dll"
    $cacheDll = Join-Path $cacheDir $cacheName

    if (Test-Path -LiteralPath $cacheDll) {
        try { Add-Type -LiteralPath $cacheDll }
        catch { Remove-Item -LiteralPath $cacheDll -Force }
    }

    if (-not ('PowerShot.App.Program' -as [type])) {
        Write-Host "Preparing PowerShot (First run or update)..." -ForegroundColor Cyan
        # Windows PowerShell expands brackets in -OutputAssembly even with -LiteralPath inputs.
        Push-Location -LiteralPath $cacheDir
        try {
            Add-Type @compiler -OutputAssembly $cacheName -OutputType Library
        } finally {
            Pop-Location
        }
        Add-Type -LiteralPath $cacheDll

        # Retire only old PowerShot assemblies after a successful build.
        Get-ChildItem -LiteralPath $cacheDir -File -Filter 'PowerShot_*.dll' |
            Where-Object { $_.FullName -ne $cacheDll -and $_.Name -match '^PowerShot_([0-9a-f]{12}|[0-9a-f]{16})\.dll$' } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -ErrorAction SilentlyContinue }
    }
}

if ($Viewer) {
    [PowerShot.App.Program]::RunViewer($PSScriptRoot)
} else {
    [PowerShot.App.Program]::Run($PSScriptRoot)
}

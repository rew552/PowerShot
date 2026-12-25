# Compile the same source set and framework references as the resident launcher.
# Usage: powershell.exe -NoProfile -STA -File tests/build-check.ps1
$ErrorActionPreference = 'Stop'
try {
    $compiler = & (Join-Path $PSScriptRoot '..\src\CompilerOptions.ps1')
    Write-Host "Compiling $($compiler.LiteralPath.Count) C# files..." -ForegroundColor Cyan
    Add-Type @compiler
    Write-Host 'OK: Compilation succeeded.' -ForegroundColor Green
}
catch {
    Write-Host 'ERROR: C# compilation failed.' -ForegroundColor Red
    Write-Host $_.Exception.GetBaseException().Message -ForegroundColor Red
    exit 1
}

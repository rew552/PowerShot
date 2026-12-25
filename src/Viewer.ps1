$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $scriptDir

$csFiles = @(
    (Join-Path $scriptDir "Controllers\ViewerController.cs"),
    (Join-Path $scriptDir "Models\AppSettings.cs"),
    (Join-Path $scriptDir "Models\SettingsManager.cs"),
    (Join-Path $scriptDir "Models\ViewerModels.cs")
)

$compiler = @{ Path = $csFiles }
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    $compiler.ReferencedAssemblies = @("System.Core", "System.Xml", "System.Runtime.Serialization")
}
Add-Type @compiler -ErrorAction Stop

$retry = $false
while ($true) {
    try {
        [PowerShot.Controllers.ViewerController]::Run($projectDir, $retry)
        break
    } catch {
        Add-Type -AssemblyName System.Windows.Forms
        $cause = $_.Exception.InnerException
        if ($cause -is [PowerShot.Models.SettingsLoadException]) {
            $choice = [System.Windows.Forms.MessageBox]::Show(
                "$($cause.Message)`n`n設定を修正するか、PowerShot 本体で保存先を選び直してください。",
                'PowerShot ビューア', 'RetryCancel', 'Warning')
            if ($choice -eq 'Retry') {
                $retry = $true
                continue
            }
        } else {
            [void][System.Windows.Forms.MessageBox]::Show(
                "ビューアを開けません。`n$($_.Exception.GetBaseException().Message)",
                'PowerShot ビューア', 'OK', 'Error')
        }
        exit 1
    }
}

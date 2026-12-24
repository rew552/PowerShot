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

[PowerShot.Controllers.ViewerController]::Run($projectDir)

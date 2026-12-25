# Shared Add-Type inputs for the launchers and the build checks.
param([switch]$Viewer)

$ErrorActionPreference = 'Stop'
if ($Viewer) {
    # The standalone viewer does not load WPF or the capture code.
    $files = 'Controllers\ViewerController.cs', 'Models\ViewerModels.cs',
             'Models\AppSettings.cs', 'Models\SettingsManager.cs', 'Utils\StagedFile.cs'
    $options = @{ LiteralPath = @($files | ForEach-Object { Join-Path $PSScriptRoot $_ }) }
    if ($PSVersionTable.PSEdition -eq 'Desktop') {
        $options.ReferencedAssemblies = 'System.Core', 'System.Xml', 'System.Runtime.Serialization'
    }
    return $options
}

$assemblies = 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml',
              'System.Drawing', 'System.Windows.Forms'
foreach ($name in $assemblies) { Add-Type -AssemblyName $name }

$files = @(Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -Filter '*.cs' -File |
    Where-Object { $_.FullName.Substring($PSScriptRoot.Length) -notmatch '\\(obj|bin)\\' } |
    Sort-Object FullName)
if (!$files.Count) { throw "C# ソースファイルが見つかりません。 $PSScriptRoot" }

@{
    LiteralPath = $files.FullName
    ReferencedAssemblies = $assemblies + @('System.Xml', 'System.Runtime.Serialization', 'System',
                                           'System.Core', 'System.Numerics')
}

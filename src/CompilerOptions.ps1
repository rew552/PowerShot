# Shared Add-Type inputs for the launchers and the build checks.
$ErrorActionPreference = 'Stop'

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

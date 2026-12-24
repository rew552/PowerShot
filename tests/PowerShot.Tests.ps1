Describe "PowerShot.ps1" {
    It "Should exist" {
        Test-Path "$PSScriptRoot\..\src\PowerShot.ps1" | Should Be $true
    }

    It "Should contain the main entry point logic" {
        $content = Get-Content "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $content | Should Match "Add-Type"
        $content | Should Match "Windows.Forms"
    }

    It "Starts the resident app without keeping a console open or waiting for hidden input" {
        $launcher = Get-Content -LiteralPath "$PSScriptRoot\..\powershot.bat" -Raw
        $launcher | Should Match '(?im)^\s*start\s+""\s+.*powershell\.exe'
        $launcher | Should Match '-WindowStyle\s+Hidden'
        $launcher | Should Match '-STA\b'
        $launcher | Should Match '-File\s+"%~dp0src\\PowerShot\.ps1"'
        $script = Get-Content -LiteralPath "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $script | Should Not Match '\bRead-Host\b'
    }
}

Describe "Viewer.ps1" {
    It "Should exist" {
        Test-Path "$PSScriptRoot\..\src\Viewer.ps1" | Should Be $true
    }
}

Describe "SettingsManager.PrepareSaveFolder" {
    BeforeAll {
        $files = @("$PSScriptRoot\..\src\Models\AppSettings.cs", "$PSScriptRoot\..\src\Models\SettingsManager.cs")
        $compiler = @{ Path = $files }
        if ($PSVersionTable.PSEdition -eq 'Desktop') {
            $compiler.ReferencedAssemblies = @('System', 'System.Xml', 'System.Runtime.Serialization')
        }
        $settingsManager = Add-Type @compiler -PassThru |
            Where-Object { $_.FullName -eq 'PowerShot.Models.SettingsManager' }
    }

    It "allows a 247-character folder without leaving a probe behind" {
        $root = (Get-PSDrive -Name TestDrive).Root
        $folder = Join-Path $root ('d' * (247 - $root.Length - 1))
        $folder.Length | Should Be 247
        $settingsManager::PrepareSaveFolder((Join-Path $root 'src'), $folder)
        [IO.Directory]::GetFiles($folder).Length | Should Be 0
    }
}

Describe "FileManager.SaveImage" {
    BeforeAll {
        Add-Type -AssemblyName System.Drawing
        $files = @("$PSScriptRoot\..\src\Utils\FileManager.cs", "$PSScriptRoot\..\src\Utils\FileNamingLogic.cs")
        $refs = @([Drawing.Bitmap].Assembly.Location, [Console].Assembly.Location)
        $fileManager = Add-Type -Path $files -ReferencedAssemblies $refs -PassThru |
            Where-Object { $_.FullName -eq 'PowerShot.Utils.FileManager' }
    }

    # Exercise the legacy path limit in Windows PowerShell 5.1, where the app runs.
    It "saves <Name> at a 259-character path" -TestCases @(
        @{ Name = 'SS_20261224_124302.png'; Format = 'png' }
        @{ Name = 'shot_01.jpg'; Format = 'jpg' }
    ) {
        param($Name, $Format)
        $root = (Get-PSDrive -Name TestDrive).Root
        $folder = Join-Path $root ('d' * (259 - $root.Length - $Name.Length - 2))
        $path = [IO.Path]::Combine($folder, $Name)
        $path.Length | Should Be 259
        $image = [Drawing.Bitmap]::new(32, 16)
        try {
            $errorMessage = $fileManager::SaveImage($image, $folder, $Name, $Format, 80)
            if ($errorMessage) { throw $errorMessage }
        } finally {
            $image.Dispose()
        }

        [IO.Directory]::GetFiles($folder).Length | Should Be 1
        $saved = [Drawing.Bitmap]::FromFile($path)
        try {
            $saved.Width | Should Be 32
            $saved.Height | Should Be 16
        } finally {
            $saved.Dispose()
        }
    }
}

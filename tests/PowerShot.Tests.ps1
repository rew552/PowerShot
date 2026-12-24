Describe "PowerShot.ps1" {
    It "Should exist" {
        Test-Path "$PSScriptRoot\..\src\PowerShot.ps1" | Should Be $true
    }

    It "Should contain the main entry point logic" {
        $content = Get-Content "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $content | Should Match "Add-Type"
        $content | Should Match "Windows.Forms"
    }
}

Describe "Viewer.ps1" {
    It "Should exist" {
        Test-Path "$PSScriptRoot\..\src\Viewer.ps1" | Should Be $true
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

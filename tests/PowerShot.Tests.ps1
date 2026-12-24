Describe "PowerShot.ps1" {
    It "Should exist" {
        Test-Path "$PSScriptRoot\..\src\PowerShot.ps1" | Should Be $true
    }

    It "Should contain the main entry point logic" {
        $content = Get-Content "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $content | Should Match "Add-Type"
        $content | Should Match "Windows.Forms"
    }

    It "Reports startup errors without waiting for console input" {
        $script = Get-Content -LiteralPath "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $script | Should Match 'MessageBox\]::Show'
        $script | Should Not Match '\bRead-Host\b'
    }

    It "Runs the BAT entry point on an STA thread without a console" {
        $root = Join-Path (Get-PSDrive -Name TestDrive).Root 'Tray #1'
        $src = [IO.Directory]::CreateDirectory((Join-Path $root 'src')).FullName
        $bat = Join-Path $root 'powershot.bat'
        Copy-Item -LiteralPath "$PSScriptRoot\..\powershot.bat" -Destination $bat

        # Run just the startup code. A test should never load the app DLL or display a dialog.
        $script = Get-Content -LiteralPath "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $launcher = $script.Substring(0, $script.IndexOf('# --- Resolve Paths ---'))
        $launcher = $launcher -replace '(?ms)^trap \{.*?^\}', 'trap { [IO.File]::WriteAllText((Join-Path $PSScriptRoot "probe.txt"), $$_.Exception.Message); exit 1 }'
        $launcher | Should Not Match 'MessageBox'
        $probe = @'
Add-Type -Namespace Test -Name ConsoleWindow -MemberDefinition '[DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();'
$state = [Threading.Thread]::CurrentThread.GetApartmentState().ToString()
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'probe.txt'), "$state/$([Test.ConsoleWindow]::GetConsoleWindow())")
'@
        ($launcher + $probe) | Set-Content -LiteralPath (Join-Path $src 'PowerShot.ps1') -Encoding UTF8
        & $bat
        $LASTEXITCODE | Should Be 0
        $result = Join-Path $src 'probe.txt'
        $limit = [DateTime]::UtcNow.AddSeconds(15)
        while (!(Test-Path -LiteralPath $result) -and [DateTime]::UtcNow -lt $limit) {
            Start-Sleep -Milliseconds 50
        }
        [IO.File]::ReadAllText($result) | Should Be 'STA/0'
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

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

    It "Reuses the DLL only while the C# contents are unchanged in <Folder>" -TestCases @(
        @{ Folder = 'build cache' }
        @{ Folder = 'build [57] #1' }
    ) {
        param($Folder)
        $root = Join-Path (Get-PSDrive -Name TestDrive).Root $Folder
        $src = [IO.Directory]::CreateDirectory((Join-Path $root 'src')).FullName
        $app = [IO.Directory]::CreateDirectory((Join-Path $src 'App')).FullName
        $script = Get-Content -LiteralPath "$PSScriptRoot\..\src\PowerShot.ps1" -Raw
        $script = $script -replace '(?ms)^trap \{.*?^\}', 'trap { [Console]::Error.WriteLine($$_.Exception.Message); exit 1 }'
        $script | Should Not Match 'MessageBox'
        $launcher = Join-Path $src 'PowerShot.ps1'
        Set-Content -LiteralPath $launcher -Value $script -Encoding UTF8
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\CompilerOptions.ps1" -Destination $src

        # Exercise the real launcher without creating a tray icon or attaching to the clipboard.
        $stub = @'
namespace PowerShot.App {
    public static class Program {
        public static void Run(string dir) {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "probe.txt"), "VALUE");
        }
    }
}
'@
        $program = Join-Path $app 'Program.cs'
        $cache = Join-Path $src '.cache'
        $time = [datetime]'2025-01-01'
        $cacheTime = $null
        foreach ($version in 'one','two','two') {
            [IO.File]::WriteAllText($program, $stub.Replace('VALUE', $version))
            [IO.File]::SetLastWriteTimeUtc($program, $time)
            & powershell.exe -NoProfile -NonInteractive -STA -File $launcher | Out-Host
            $LASTEXITCODE | Should Be 0
            [IO.File]::ReadAllText((Join-Path $src 'probe.txt')) | Should Be $version
            $dlls = @(Get-ChildItem -LiteralPath $cache -Filter 'PowerShot_*.dll')
            $dlls.Count | Should Be 1
            if ($version -eq 'two') {
                if ($cacheTime) { $dlls[0].LastWriteTimeUtc | Should Be $cacheTime }
                else {
                    $cacheTime = $time.ToUniversalTime()
                    [IO.File]::SetLastWriteTimeUtc($dlls[0].FullName, $cacheTime)
                }
            }
        }
    }
}

Describe "Viewer.ps1" {
    It "Should exist" {
        Test-Path "$PSScriptRoot\..\src\Viewer.ps1" | Should Be $true
    }
}

Describe "PowerShot file operations" {
    BeforeAll {
        # The settings and image writers share StagedFile. Compile the same assembly as the launcher once.
        $compiler = & (Join-Path $PSScriptRoot '..\src\CompilerOptions.ps1')
        $types = Add-Type @compiler -PassThru -ErrorAction Stop
        $settingsManager = $types | Where-Object { $_.FullName -eq 'PowerShot.Models.SettingsManager' }
        $fileManager = $types | Where-Object { $_.FullName -eq 'PowerShot.Utils.FileManager' }
        $sequences = $types | Where-Object { $_.FullName -eq 'PowerShot.Utils.SequenceManager' }
    }

    It "continues large image numbers in the actual Windows PowerShell assembly" {
        $folder = [IO.Directory]::CreateDirectory((Join-Path (Get-PSDrive -Name TestDrive).Root 'numbers'))
        [IO.File]::WriteAllText((Join-Path $folder.FullName 'Shot_99999999999999999999.png'), 'existing')
        $next = $sequences::GetNextSequence($folder.FullName, 'shot', '')
        $next.ToString('D3') | Should Be '100000000000000000000'
    }

    It "allows a 247-character folder without leaving a probe behind" {
        $root = (Get-PSDrive -Name TestDrive).Root
        $folder = Join-Path $root ('d' * (247 - $root.Length - 1))
        $folder.Length | Should Be 247
        $settingsManager::PrepareSaveFolder((Join-Path $root 'src'), $folder)
        [IO.Directory]::GetFiles($folder).Length | Should Be 0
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

# Windows PowerShell 5.1 / STA. Run the real BAT and cached compiler in an isolated distribution.
Describe 'Standalone WPF viewer' {
    It 'starts on STA without monitoring, filters descendants and saves beside the selected PNG' {
        $root = Join-Path (Get-PSDrive -Name TestDrive).Root '配布 [59] #1'
        $src = [IO.Directory]::CreateDirectory((Join-Path $root 'src')).FullName
        $source = Join-Path $PSScriptRoot '..\src'
        Copy-Item -LiteralPath "$PSScriptRoot\..\powershot-viewer.bat" -Destination $root
        foreach ($dir in 'App','Controllers','Models','Utils','Views') {
            Copy-Item -LiteralPath (Join-Path $source $dir) -Destination $src -Recurse
        }
        foreach ($file in 'CompilerOptions.ps1','Viewer.ps1') {
            Copy-Item -LiteralPath (Join-Path $source $file) -Destination $src
        }

        # Replace the blocking dialog with a check of the same WPF window, never the user's clipboard.
        $launcher = Get-Content -LiteralPath (Join-Path $source 'PowerShot.ps1') -Raw
        $launcher = $launcher -replace '(?ms)^trap \{.*?^\}', 'trap { [IO.File]::WriteAllText((Join-Path $PSScriptRoot "probe.txt"), $$_.Exception.ToString()); exit 1 }'
        $launcher = $launcher.Replace('[PowerShot.App.Program]::RunViewer($PSScriptRoot)', '[ViewerProbe]::Check($PSScriptRoot)')
        $launcher = $launcher.Replace('[PowerShot.App.Program]::Run($PSScriptRoot)', 'throw "Started capture monitoring"')
        $launcher | Should Not Match 'MessageBox|\[PowerShot.App.Program\]::Run\('
        $launcher | Set-Content -LiteralPath (Join-Path $src 'PowerShot.ps1') -Encoding UTF8
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ViewerProbe.cs') -Destination $src

        $folder = [IO.Directory]::CreateDirectory((Join-Path $root 'Screenshots\共通')).FullName
        Add-Type -AssemblyName System.Drawing
        $image = [Drawing.Bitmap]::new(60, 40)
        try {
            $image.Save((Join-Path $folder 'Shot #1 %20.png'), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $image.Dispose() }

        & (Join-Path $root 'powershot-viewer.bat')
        $LASTEXITCODE | Should Be 0
        $result = Join-Path $src 'probe.txt'
        $limit = [DateTime]::UtcNow.AddSeconds(30)
        while (!(Test-Path -LiteralPath $result) -and [DateTime]::UtcNow -lt $limit) {
            Start-Sleep -Milliseconds 80
        }
        [IO.File]::ReadAllText($result) | Should Be 'STA/OK'
        Test-Path -LiteralPath (Join-Path $src 'settings.json') | Should Be $false
        Test-Path -LiteralPath (Join-Path $src '.powershot_viewer.html') | Should Be $false
        Test-Path -LiteralPath (Join-Path $folder 'Shot #1 %20_編集_001.png') | Should Be $true
        [IO.Directory]::GetFiles($folder).Count | Should Be 2
    }
}

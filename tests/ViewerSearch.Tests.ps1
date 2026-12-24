# Run with Windows PowerShell 5.1: Invoke-Pester .\tests\ViewerSearch.Tests.ps1
# Exercise the generated page in a separate, headless Edge or Chrome profile.
Describe 'Viewer folder search' {
    It 'scopes search, sorting and the lightbox to the selected folder and optional descendants' {
        $browser = foreach ($base in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:LOCALAPPDATA)) {
            if (!$base) { continue }
            foreach ($app in 'Microsoft\Edge\Application\msedge.exe', 'Google\Chrome\Application\chrome.exe') {
                $path = Join-Path $base $app
                if (Test-Path -LiteralPath $path) { $path }
            }
        }
        if (!$browser) { throw 'This browser test needs Edge or Chrome.' }

        $root = (Get-PSDrive -Name TestDrive).Root
        $src = Join-Path $root 'src'
        $views = [IO.Directory]::CreateDirectory((Join-Path $src 'Views')).FullName
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\Views\viewer_template.html" -Destination $views
        $paths = 'root.png', 'A\other.png', 'A\共通\Shot #1 %20.png', 'B\共通\Shot #1 %20.png'
        Add-Type -AssemblyName System.Drawing
        $image = [Drawing.Bitmap]::new(2, 2)
        try {
            $date = [datetime]'2025-01-01'
            foreach ($name in $paths) {
                $path = Join-Path $root "Images\$name"
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
                $image.Save($path, [Drawing.Imaging.ImageFormat]::Png)
                [IO.File]::SetLastWriteTime($path, $date)
                $date = $date.AddDays(1)
            }
        } finally { $image.Dispose() }

        $sources = 'Controllers\ViewerController.cs', 'Models\ViewerModels.cs', 'Models\AppSettings.cs', 'Models\SettingsManager.cs'
        $compiler = @{ Path = @($sources | ForEach-Object { "$PSScriptRoot\..\src\$_" }) }
        if ($PSVersionTable.PSEdition -eq 'Desktop') {
            $compiler.ReferencedAssemblies = 'System.Core', 'System.Xml', 'System.Runtime.Serialization'
        }
        $viewer = Add-Type @compiler -PassThru | Where-Object FullName -eq 'PowerShot.Controllers.ViewerController'
        $build = $viewer.GetMethod('BuildPage', [Reflection.BindingFlags]'Static,NonPublic')
        $page = $build.Invoke($null, [string[]]@($src, 'Images'))

        $checks = @'
<script>
try {
    const get = id => document.getElementById(id);
    const cards = () => Array.from(document.querySelectorAll('.thumb-card'));
    const paths = () => cards().map(card => card.querySelector('img').src);
    const check = (ok, message) => { if (!ok) throw Error(message); };
    const scope = get('include-subfolders');
    const search = get('search-input');
    const sort = get('sort-select');
    const query = value => { search.value = value; search.dispatchEvent(new Event('input')); };
    check(scope && !scope.checked, 'missing scope or wrong default');
    check(cards().length === 1 && paths()[0].endsWith('/root.png'), 'root only');
    query('sHoT');
    check(!cards().length, 'local search included nested images');
    scope.click();
    check(cards().length === 2 && get('file-count').textContent.includes('2'), 'nested name match');
    query('');
    check(cards().length === 4, 'all images under root');
    check(cards().every(card => card.querySelector('.thumb-date').getBoundingClientRect().bottom <=
        card.getBoundingClientRect().bottom), 'more rows cropped the file details');
    query('sHoT');
    const folders = cards().map(card => card.querySelector('.thumb-folder').textContent);
    check(folders[0] !== folders[1] && folders.every(name => name.includes('共通')), 'ambiguous duplicate names');
    sort.value = 'newest';
    sort.dispatchEvent(new Event('change'));
    check(paths()[0].includes('/B/') && paths()[1].includes('/A/'), 'global date sort');
    cards()[0].click();
    check(get('lightbox-img').src === paths()[0] && get('lightbox').textContent.includes('B'), 'wrong preview');
    get('nav-next').click();
    check(get('lightbox-img').src === paths()[1] && get('lightbox').textContent.includes('A'), 'wrong next preview');
    get('nav-next').click();
    check(get('lightbox-img').src === paths()[0], 'navigation escaped search results');
    get('lightbox-close').click();
    document.querySelectorAll('.folder-item').forEach(item => { if (item.textContent.trim().endsWith('A')) item.click(); });
    check(scope.checked && search.value === 'sHoT' && paths().length === 1 && paths()[0].includes('/A/'), 'sibling leaked');
    query('');
    check(cards().length === 2, 'empty search omitted images');
    scope.click();
    check(cards().length === 1 && paths()[0].endsWith('/other.png'), 'scope did not reset');
    document.body.textContent = 'PASS';
} catch (error) {
    document.body.textContent = 'FAIL ' + error.message;
}
</script>
'@
        $html = [IO.File]::ReadAllText($page).Replace('</body>', $checks + '</body>')
        $probe = Join-Path $src 'probe.html'
        [IO.File]::WriteAllText($probe, $html, [Text.Encoding]::UTF8)
        $output = Join-Path $root 'result.html'
        $arguments = '--headless --window-size=880,340 --no-first-run --disable-background-networking --disable-extensions --disable-sync ' +
            '--user-data-dir="' + (Join-Path $root 'browser') + '" --dump-dom "' + ([uri]$probe).AbsoluteUri + '"'
        $run = Start-Process -FilePath @($browser)[0] -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput $output
        $run.ExitCode | Should Be 0
        $result = [regex]::Match([IO.File]::ReadAllText($output), '<body>([^<]*)</body>')
        $result.Groups[1].Value.Trim() | Should Be 'PASS'
    }
}

# Run with Windows PowerShell 5.1: Invoke-Pester .\tests\ViewerSearch.Tests.ps1
# Exercise the generated page in a separate, headless Edge or Chrome profile.
Describe 'Viewer folder search' {
    It 'scopes search, sorting and the lightbox to the selected folder and optional descendants' {
        $browser = foreach ($base in @($env:ProgramW6432, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:LOCALAPPDATA)) {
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

        # More than one batch of thumbnails. Leave the two identically named images in separate branches.
        $bulk = [IO.Directory]::CreateDirectory((Join-Path $root 'Images\B\Bulk')).FullName
        foreach ($n in 1..175) {
            [IO.File]::Copy((Join-Path $root 'Images\root.png'), (Join-Path $bulk ('item{0:000}.png' -f $n)))
        }

        # The settings tests already load some of these types. Compile the viewer in a clean process.
        $exe = if ($PSVersionTable.PSEdition -eq 'Desktop') { 'powershell.exe' } else { 'pwsh.exe' }
        $page = & (Join-Path $PSHOME $exe) -NoProfile -NonInteractive -Command {
            param($source, $outputDir)
            $ErrorActionPreference = 'Stop'
            $sources = 'Controllers\ViewerController.cs', 'Models\ViewerModels.cs', 'Models\AppSettings.cs', 'Models\SettingsManager.cs'
            $compiler = @{ Path = @($sources | ForEach-Object { Join-Path $source $_ }) }
            if ($PSVersionTable.PSEdition -eq 'Desktop') {
                $compiler.ReferencedAssemblies = 'System.Core', 'System.Xml', 'System.Runtime.Serialization'
            }
            Add-Type @compiler
            $build = [PowerShot.Controllers.ViewerController].GetMethod('BuildPage', [Reflection.BindingFlags]'Static,NonPublic')
            $build.Invoke($null, [string[]]@($outputDir, 'Images'))
        } -Args "$PSScriptRoot\..\src", $src
        $LASTEXITCODE | Should Be 0

        $checks = @'
<script>
function checkViewer() {
    const get = id => document.getElementById(id);
    const cards = () => Array.from(document.querySelectorAll('.thumb-card'));
    const paths = () => cards().map(card => card.querySelector('img').src);
    const check = (ok, message) => { if (!ok) throw Error(message); };
    const scope = get('include-subfolders');
    const search = get('search-input');
    const sort = get('sort-select');
    const folderSelect = get('folder-select');
    const count = () => parseInt(get('file-count').textContent, 10);
    const key = value => document.dispatchEvent(new KeyboardEvent('keydown', { key: value }));
    const query = value => { search.value = value; search.dispatchEvent(new Event('input')); };
    check(scope && !scope.checked, 'missing scope or wrong default');
    check(cards().length === 1 && paths()[0].endsWith('/root.png'), 'root only');
    if (performance.getEntriesByType('navigation')[0].type === 'back_forward') {
        check(folderSelect.selectedIndex === 0, 'Back restored a different folder from the displayed images');
        check(sort.value === 'name-asc', 'Back restored a different sort order from the displayed images');
        parent.postMessage('PASS', '*');
        return;
    }
    query('sHoT');
    check(!cards().length, 'local search included nested images');
    scope.click();
    check(cards().length === 2 && count() === 2, 'nested name match');
    query('item');
    check(count() === 175, 'incomplete match count');
    cards()[0].click();
    key('ArrowLeft');
    check(get('lightbox-img').src.endsWith('/item175.png'), 'navigation limited to visible thumbnails');
    key('ArrowRight');
    check(get('lightbox-img').src.endsWith('/item001.png'), 'did not wrap to first result');
    key('Escape');
    check(getComputedStyle(get('lightbox')).display === 'none', 'Escape did not close preview');
    check(document.activeElement === cards()[0], 'did not return focus to the search result');
    query('');
    check(count() === 179, 'all images under root');
    check(cards().every(card => card.querySelector('.thumb-date').getBoundingClientRect().bottom <=
        card.getBoundingClientRect().bottom), 'more rows cropped the file details');
    query('#1 %20');
    check(paths().length === 2 && paths().every(path => path.includes('%231%20%2520')), 'literal percent or hash');
    query('sHoT');
    const folders = cards().map(card => card.querySelector('.thumb-folder').textContent);
    check(folders[0] !== folders[1] && folders.every(name => name.includes('共通')), 'ambiguous duplicate names');
    sort.value = 'newest';
    sort.dispatchEvent(new Event('change'));
    check(paths()[0].includes('/B/') && paths()[1].includes('/A/'), 'global date sort');
    cards()[0].click();
    check(get('lightbox-img').src === paths()[0] && get('lightbox').textContent.includes('B'), 'wrong preview');
    search.focus();
    check(document.activeElement !== search, 'search still interactive behind the preview');
    get('nav-next').click();
    check(get('lightbox-img').src === paths()[1] && get('lightbox').textContent.includes('A'), 'wrong next preview');
    get('nav-next').click();
    check(get('lightbox-img').src === paths()[0], 'navigation escaped search results');
    get('lightbox-close').click();
    search.focus();
    check(document.activeElement === search, 'search was not restored after closing preview');
    document.querySelectorAll('.folder-item').forEach(item => { if (item.textContent.trim().endsWith('A')) item.click(); });
    check(scope.checked && search.value === 'sHoT' && paths().length === 1 && paths()[0].includes('/A/'), 'sibling leaked');
    query('');
    check(cards().length === 2, 'empty search omitted images');
    scope.click();
    check(cards().length === 1 && paths()[0].endsWith('/other.png'), 'scope did not reset');
    check(!document.querySelector('.thumb-folder'), 'local view should not repeat the selected path');
    const nested = Array.from(folderSelect.options).find(option => option.value.endsWith('B / 共通'));
    check(nested && nested.label === '共通（B）', 'compact label hides current folder or its parent');
    nested.selected = true;
    folderSelect.dispatchEvent(new Event('change'));
    check(paths().length === 1 && paths()[0].includes('/B/'), 'compact folder selector');
    scope.click();
    check(document.querySelector('.thumb-folder').textContent.includes('B / 共通'), 'lost parent path');
    // At this point a nested folder and newest-first order are selected.
    location.href = 'back.html';
}
addEventListener('pageshow', () => setTimeout(() => {
    try { checkViewer(); }
    catch (error) { parent.postMessage('FAIL ' + error.message, '*'); }
}, 0));
</script>
'@
        # Keep --dump-dom on one page while the viewer traverses its own history.
        $hostPage = @'
<!doctype html><body>
<iframe src="probe.html" width="480" height="340"></iframe>
<script>
onmessage = e => {
    if (e.source === document.querySelector('iframe').contentWindow) document.body.textContent = e.data;
};
</script>
'@
        $back = '<!doctype html><script>onload = () => setTimeout(() => history.back(), 0);</script>'
        $html = [IO.File]::ReadAllText($page).Replace('</body>', $checks + '</body>')
        [IO.File]::WriteAllText((Join-Path $src 'probe.html'), $html, [Text.Encoding]::UTF8)
        [IO.File]::WriteAllText((Join-Path $src 'back.html'), $back)
        $runner = Join-Path $src 'runner.html'
        [IO.File]::WriteAllText($runner, $hostPage)
        $output = Join-Path $root 'result.html'
        $arguments = '--headless --window-size=880,340 --no-first-run --disable-gpu --disable-component-update --disable-background-networking --disable-extensions --disable-sync ' +
            '--user-data-dir="' + (Join-Path $root 'browser') + '" --virtual-time-budget=4000 --dump-dom "' + ([uri]$runner).AbsoluteUri + '"'
        $run = Start-Process -FilePath @($browser)[0] -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput $output
        $run.ExitCode | Should Be 0
        $result = [regex]::Match([IO.File]::ReadAllText($output), '<body>([^<]*)</body>')
        $result.Groups[1].Value.Trim() | Should Be 'PASS'
    }
}

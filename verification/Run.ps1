param(
    [ValidateSet('Smoke','Full','Community','Device','Area','Selected','Matrix','NativeDpi','Loopback')]
    [string]$Mode = 'Smoke',
    [string[]]$Area,
    [string]$Sections,
    [ValidateRange(5,1800)][int]$TimeoutSeconds = 180
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$fixtures = Join-Path $PSScriptRoot 'fixtures'
$catalog = @(Import-Csv -LiteralPath (Join-Path $PSScriptRoot 'catalog.csv'))
$ids = @($catalog.Id)
$registered = @([regex]::Matches([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'cases/EngineTest.cs')),
    '(?m)^\s*\{ (\d+), \w+ \},') | ForEach-Object { ([int]$_.Groups[1].Value).ToString('00') })
if (!$ids.Count -or ($registered -join ',') -cne ($ids -join ',') -or
    @($catalog | Where-Object { !$_.Description -or !$_.Area -or !$_.Tier }).Count) {
    throw 'Case registration and annotated catalog must agree exactly.'
}
if ($Sections) {
    if ($Mode -notin 'Smoke','Selected','Device') { throw 'Use -Sections alone or with -Mode Device.' }
    if ($Sections -notmatch '^\d{1,3}(,\d{1,3})*$') { throw 'Expected comma-separated numeric section IDs.' }
    $selection = @($Sections.Split(',') | ForEach-Object { ([int]$_).ToString('00') } | Select-Object -Unique)
    foreach ($id in $selection) { if ($id -notin $ids) { throw "Unregistered section $id" } }
    if ($Mode -eq 'Smoke') { $Mode = 'Selected' }
} elseif ($Area -or $Mode -eq 'Area') {
    if (!$Area -or $Mode -notin 'Smoke','Area') { throw 'Specify -Area with one or more catalog areas.' }
    foreach ($name in $Area) { if ($name -notin $catalog.Area) { throw "Unknown area $name. Choices: $($catalog.Area | Sort-Object -Unique)" } }
    $Mode = 'Area'
    $selection = @($catalog | Where-Object { $_.Area -in $Area -or $_.Tier -eq '1' } | ForEach-Object Id)
} elseif ($Mode -eq 'Selected') { throw '-Selected requires -Sections.' }
elseif ($Mode -eq 'Smoke') { $selection = @($catalog | Where-Object Tier -eq 1 | ForEach-Object Id) }
elseif ($Mode -eq 'Matrix') { $selection = @('68') }
elseif ($Mode -eq 'NativeDpi') { $selection = @('74','95') }
elseif ($Mode -eq 'Loopback') { $selection = @('58') }
else { $selection = $ids }
if ($Area -and $Sections) { throw '-Area and -Sections cannot be combined.' }
$deviceIds = @('57','58','59','87','90','91','95','98','99')
if ($Mode -eq 'Device' -and !$Sections) { $selection = $deviceIds }
$manifest = @(Import-Csv -LiteralPath (Join-Path $PSScriptRoot 'fixtures.csv'))
# These sections exercise specific reference songs in the maintainer suite.
# Community runs the remaining sections against the redistributable fixtures.
$referenceSections = @('57','58','61','99')
$hasReferenceMedia = @($manifest | Where-Object { $_.Path -match '^audio[\\/]' }).Count -gt 0
if ($Mode -eq 'Community' -or (!$hasReferenceMedia -and $Mode -eq 'Area')) {
    $omitted = @($selection | Where-Object { $_ -in $referenceSections })
    if ($omitted.Count) { Write-Host "Reference-media sections excluded: $($omitted -join ', ')" }
    $selection = @($selection | Where-Object { $_ -notin $referenceSections })
} elseif (!$hasReferenceMedia -and @($selection | Where-Object { $_ -in $referenceSections }).Count) {
    throw 'This selection requires the maintainer reference media. Use -Mode Community for the public regression suite.'
}
function Assert-Fixtures {
    $actualFiles = @(Get-ChildItem -LiteralPath $fixtures -Recurse -File)
    if (!$manifest.Count -or $actualFiles.Count -ne $manifest.Count) { throw 'Fixture inventory mismatch.' }
    foreach ($f in $manifest) {
        if ((Get-FileHash -LiteralPath (Join-Path $fixtures $f.Path)).Hash -cne $f.SHA256) { throw "Fixture changed: $($f.Path)" }
    }
}
Assert-Fixtures
$run = Join-Path $PSScriptRoot ('runs/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,6))
$bin = Join-Path $run 'bin'
$results = New-Object 'System.Collections.Generic.List[object]'
$envKeys = @('SP_VERIFY_FIXTURES','SP_VERIFY_STATION','SP_VERIFY_NATIVE_DPI','SP_AUDIO_TEST','SP_AUDIO_LOOPBACK_TEST','SP_T276_MATRIX')
$previous = @{}
foreach ($key in $envKeys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key) }
$success = $false
$errorMessage = ''
function Invoke-Group([string]$label, [string[]]$chosen, [bool]$hardware, [bool]$privateStation) {
    if (!$chosen.Count) { return }
    $env:SP_AUDIO_TEST = if ($hardware) { '1' } else { $null }
    $env:SP_VERIFY_STATION = if ($privateStation) { 'private' } else { 'desktop' }
    $group = Join-Path $run $label
    Write-Host "$label $($chosen -join ',')"
    & (Join-Path $bin 'IsolatedRunner.exe') $engine $group ($chosen -join ',') $TimeoutSeconds
    $launcherCode = $LASTEXITCODE
    foreach ($id in $chosen) {
        $dir = Join-Path $group $id
        $good = $false
        $passed = 0
        try {
            $lines = @([IO.File]::ReadAllLines((Join-Path $dir 'engine.out.log')))
            $passed = @($lines -cmatch '^PASS ').Count
            $marker = [IO.File]::ReadAllLines((Join-Path $dir 'data/t295_env_marker.txt'))
            $good = $passed -gt 0 -and @($lines -cmatch '^(FAIL |SKIP\b|FATAL )').Count -eq 0 -and
                ($lines -ccontains 'ALL TESTS PASSED') -and ($lines -ccontains "TEST_SECTION_BEGIN=$id") -and
                @($lines -cmatch "^TEST_SECTION_END=$id ").Count -eq 1 -and
                ($marker -contains "TEMP=$dir") -and ($marker -contains "TMP=$dir") -and
                ($marker -contains "SP_DATA=$(Join-Path $dir 'data')") -and
                [string]::IsNullOrWhiteSpace([IO.File]::ReadAllText((Join-Path $dir 'engine.err.log')))
            if ($hardware -and $id -eq '58') { $good = $good -and @($lines -match '^PASS  audio: real waveOut clock @1.0x').Count -eq 1 }
            if ($Mode -eq 'Loopback') { $good = $good -and @($lines -match '^PASS  audio: pause->resume real audible onset').Count -eq 1 }
            if ($id -eq '68' -and $env:SP_T276_MATRIX -eq '1') { $good = $good -and @($lines -match '^MATRIX k=').Count -gt 0 }
        } catch { Write-Warning "$label/$id $($_.Exception.Message)" }
        $results.Add([ordered]@{ Group=$label; Id=$id; Passed=$passed; Success=$good })
        if (!$good) { Write-Warning "FAILED $label/$id (see $dir)" }
    }
    if ($launcherCode) { Write-Warning "Launcher exit $launcherCode in $label"; $script:launcherFailed = $true }
}
$launcherFailed = $false
try {
    New-Item -ItemType Directory -Path $bin -Force | Out-Null
    Write-Host "Verification run $run"
    & (Join-Path $root 'build.ps1') -OutputDirectory $bin
    $engine = Join-Path $bin 'EngineTest.exe'
    $csc = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $csc '/nologo' '/warnaserror' '/r:System.Windows.Forms.dll' "/out:$bin\IsolatedRunner.exe" (Join-Path $PSScriptRoot 'tools/IsolatedRunner.cs')
    if ($LASTEXITCODE) { throw 'Isolation launcher build failed.' }
    $env:SP_VERIFY_FIXTURES = $fixtures
    $env:SP_VERIFY_NATIVE_DPI = if ($Mode -eq 'NativeDpi') { '1' } else { $null }
    $env:SP_AUDIO_LOOPBACK_TEST = if ($Mode -eq 'Loopback') { '1' } else { $null }
    $env:SP_T276_MATRIX = if ($Mode -in 'Full','Matrix') { '1' } else { $null }
    # Clipboard-writing cases use a separate window station. Other native UI cases
    # need WinForms UserInteractive semantics and get their own non-visible desktop.
    $clipboard = @('18','20','41','60','101')
    $deviceMode = $Mode -in 'Device','Loopback'
    Invoke-Group 'desktop' @($selection | Where-Object { $_ -notin $clipboard }) $deviceMode $false
    Invoke-Group 'clipboard' @($selection | Where-Object { $_ -in $clipboard }) $deviceMode $true
    if ($Mode -eq 'Full') {
        Invoke-Group 'device' $deviceIds $true $false
        $env:SP_VERIFY_NATIVE_DPI = '1'
        Invoke-Group 'native-dpi' @('74','95') $false $false
    }
    Assert-Fixtures
    if ($launcherFailed -or !$results.Count -or @($results | Where-Object { !$_.Success }).Count) { throw 'Verification failed. Inspect the section logs.' }
    $success = $true
} catch { $errorMessage = $_.Exception.Message; throw }
finally {
    foreach ($key in $envKeys) { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
    if (Test-Path -LiteralPath $run) {
        $hashes = @(Get-ChildItem -LiteralPath $bin -Filter '*.exe' | ForEach-Object { [ordered]@{ Name=$_.Name; SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash } })
        [ordered]@{ Mode=$Mode; Success=$success; Error=$errorMessage; Binaries=$hashes; Sections=@($results.ToArray()) } |
            ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $run 'summary.json') -Encoding UTF8
        Write-Host "Report $run\summary.json"
    }
}

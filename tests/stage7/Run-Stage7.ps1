param([switch]$KeepStack,[ValidateRange(1,3)][int]$Repeat = 1,[switch]$ApiOnly,[string]$ApiFilter = '')
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
Push-Location $workspace
$runId = [Guid]::NewGuid().ToString('N')
$project = 'ebatteryswap-stage7-' + $runId.Substring(0,8)
$stackAttempted = $false
$previous = @{}
$names = @('STAGE7_SQL_PASSWORD','STAGE7_JWT_KEY','STAGE7_PROJECT','STAGE7_RUN_ID','STAGE7_ITERATION','STAGE7_API_FILTER','BootstrapAdmin__Email','BootstrapAdmin__Password')
foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
function Invoke-Compose([string[]]$Arguments) {
    & docker compose -p $project -f docker-compose.stage7.yml @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'Stage 7 Docker command failed. See preceding output.' }
}
try {
    foreach ($port in @(18180,18173,18150,18025)) {
        $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$port)
        try { $probe.Start() } finally { $probe.Stop() }
    }
    $env:STAGE7_SQL_PASSWORD = 'S7!' + [Guid]::NewGuid().ToString('N') + 'Aa'
    $env:STAGE7_JWT_KEY = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
    $env:STAGE7_PROJECT = $project
    $env:STAGE7_RUN_ID = $runId
    $env:STAGE7_API_FILTER = $ApiFilter
    $env:BootstrapAdmin__Email = 'admin-' + $runId + '@stage7.test'
    $env:BootstrapAdmin__Password = 'S7!' + [Guid]::NewGuid().ToString('N') + 'Aa'
    $reportDirectory = Join-Path $workspace ".stage7/$runId"
    New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
    $manifest = @(& git ls-files --cached --others --exclude-standard | Sort-Object -Unique |
        Where-Object { $_ -match '^(src/|tests/|docker/|docs/database/|Dockerfile$|docker-compose.stage7.yml$|package(-lock)?\.json$)' -and (Test-Path -LiteralPath $_ -PathType Leaf) } |
        ForEach-Object { [ordered]@{ path = $_; sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash } })
    [ordered]@{ runId = $runId; startedAtUtc = [DateTime]::UtcNow.ToString('o');
        head = (& git rev-parse HEAD); dirty = [bool](& git status --porcelain);
        node = (& node --version); timezone = 'Asia/Bangkok'; sourceFiles = $manifest } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $reportDirectory 'source-manifest.json') -Encoding utf8
    $stackAttempted = $true
    Invoke-Compose @('up','-d','--build')
    Invoke-Compose @('exec','-T','-e','BootstrapAdmin__Email','-e','BootstrapAdmin__Password','api','dotnet','EBatterySwap.API.dll','--bootstrap-admin')
    for ($iteration = 1; $iteration -le $Repeat; $iteration++) {
        $env:STAGE7_ITERATION = "$iteration"
        & node tests/stage7/api/deployed.mjs
        if ($LASTEXITCODE -ne 0) { throw 'Deployed API test failed.' }
        if (-not $ApiOnly) {
            & npx playwright test -c tests/e2e/playwright.config.mjs
            if ($LASTEXITCODE -ne 0) { throw 'Web/Simulator E2E failed.' }
        }
    }
} finally {
    if (-not $KeepStack -and $stackAttempted) {
        # This project name is generated above, never taken from a file or user input.
        if ($project -notmatch '^ebatteryswap-stage7-[a-f0-9]{8}$') { throw 'Unexpected project; cleanup refused.' }
        & docker compose -p $project -f docker-compose.stage7.yml down --volumes --remove-orphans
        $runtimeFixture = Join-Path $workspace ".stage7/$runId/browser-fixture.json"
        if (Test-Path -LiteralPath $runtimeFixture) { Remove-Item -LiteralPath $runtimeFixture }
    }
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name,$previous[$name]) }
    Pop-Location
}

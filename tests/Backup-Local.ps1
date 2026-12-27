param([switch]$VerifyRestore)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Push-Location $workspace
try {
    $suffix = [Guid]::NewGuid().ToString('N')
    $directory = Join-Path $workspace ".stage7/backups/$suffix"
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    function Compose([string[]]$Arguments) {
        $result = & docker compose @Arguments
        if ($LASTEXITCODE -ne 0) { throw 'Backup Docker operation failed.' }
        return $result
    }
    function Sql([string]$Query) {
        # Password expansion takes place inside the existing SQL container, never in host output.
        $Query | & docker compose exec -T sqlserver /bin/bash -c 'exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -b -h -1 -W'
        if ($LASTEXITCODE -ne 0) { throw 'Backup SQL operation failed.' }
    }
    $sqlId = (Compose @('ps','-q','sqlserver')).Trim()
    $apiId = (Compose @('ps','-q','api')).Trim()
    if (!$sqlId -or !$apiId) { throw 'Start the development SQL and API containers first.' }
    $remote = "/var/opt/mssql/data/EBS_Backup_$suffix.bak"
    Sql "BACKUP DATABASE [E_BatterySwap] TO DISK=N'$remote' WITH COPY_ONLY, INIT, CHECKSUM;"
    & docker cp "${sqlId}:$remote" (Join-Path $directory 'database.bak')
    if ($LASTEXITCODE -ne 0) { throw 'Database archive copy failed.' }
    & docker cp "${apiId}:/keys" (Join-Path $directory 'keys')
    if ($LASTEXITCODE -ne 0) { throw 'Key-ring archive copy failed.' }
    $verified = $false
    if ($VerifyRestore) {
        $clone = "EBS_BackupVerify_$suffix"
        try {
            $files = @(Sql 'SET NOCOUNT ON; SELECT name FROM E_BatterySwap.sys.database_files ORDER BY file_id;' | Where-Object { $_.Trim() })
            if ($files.Count -ne 2) { throw 'Expected one data and one log file; use manual FILELISTONLY for this database.' }
            $dataName = $files[0].Trim().Replace("'","''"); $logName = $files[1].Trim().Replace("'","''")
            Sql "RESTORE DATABASE [$clone] FROM DISK=N'$remote' WITH MOVE N'$dataName' TO N'/var/opt/mssql/data/$clone.mdf', MOVE N'$logName' TO N'/var/opt/mssql/data/$clone.ldf';"
            Sql "USE [$clone]; DBCC CHECKDB WITH NO_INFOMSGS; SELECT COUNT(*) AS RuntimeTables FROM sys.tables WHERE is_ms_shipped=0;"
            $verified = $true
        } finally {
            if ($clone -notmatch '^EBS_BackupVerify_[a-f0-9]{32}$') { throw 'Unexpected restore target; cleanup refused.' }
            Sql "IF DB_ID(N'$clone') IS NOT NULL BEGIN ALTER DATABASE [$clone] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$clone]; END"
        }
    }
    $files = @(Get-ChildItem -LiteralPath $directory -File -Recurse | ForEach-Object {
        @{ path = [IO.Path]::GetRelativePath($directory,$_.FullName); sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
    @{ createdAtUtc=[DateTime]::UtcNow.ToString('o'); database='E_BatterySwap'; restoredAndChecked=$verified; files=$files } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $directory 'manifest.json') -Encoding utf8
    Write-Output "Private backup saved: $directory"
    Write-Output 'Contains database and sensitive key ring. Keep private; .stage7 is ignored by Git.'
} finally { Pop-Location }

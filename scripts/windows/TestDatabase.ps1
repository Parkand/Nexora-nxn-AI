[CmdletBinding()]
param([string]$PgBin = 'C:\Program Files\PostgreSQL\18\bin')
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$cluster = Join-Path $tempRoot ('nexora-db-' + [guid]::NewGuid().ToString('N'))
$credentialBytes = New-Object byte[] 32
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($credentialBytes)
$rng.Dispose()
$previous = $env:PGPASSWORD
$env:PGPASSWORD = [Convert]::ToBase64String($credentialBytes)
$started = $false
try {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $passwordFile = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($passwordFile,$env:PGPASSWORD,[Text.Encoding]::ASCII)
        & (Join-Path $PgBin 'initdb.exe') -D $cluster -U nexora_test -A scram-sha-256 "--pwfile=$passwordFile" --encoding=UTF8 --locale=C
    } finally { Remove-Item -LiteralPath $passwordFile -Force }
    if ($LASTEXITCODE) { throw 'initdb failed' }
    & (Join-Path $PgBin 'pg_ctl.exe') -D $cluster -l (Join-Path $cluster 'server.log') -o "-p $port -h 127.0.0.1" -w start
    if ($LASTEXITCODE) { throw 'private database start failed' }
    $started = $true
    foreach ($script in @('deploy/db/001_runs.sql','deploy/db/002_events.sql','deploy/db/003_workflow_versions.sql','deploy/db/004_complete_once.sql','deploy/db/005_cancel_run.sql','deploy/db/006_issue_triggers.sql','deploy/db/007_issue_device_consent.sql','deploy/db/008_device_pairing.sql','tests/Database/queue.sql','tests/Database/starts.sql','tests/Database/store-fixture.sql')) {
        & (Join-Path $PgBin 'psql.exe') -X -w -v ON_ERROR_STOP=1 -h 127.0.0.1 -p $port -U nexora_test -d postgres -f (Join-Path $repo $script)
        if ($LASTEXITCODE) { throw "database check failed: $script" }
    }
    & dotnet run -c Release --no-restore --project (Join-Path $repo 'tests/StoreChecks') -- $port
    if ($LASTEXITCODE) { throw 'C# store integration checks failed' }
} finally {
    $env:PGPASSWORD = $previous
    if ($started) {
        & (Join-Path $PgBin 'pg_ctl.exe') -D $cluster -m fast -w stop
        if ($LASTEXITCODE) { throw 'private server not stopped; preserved directory' }
    }
    if (Test-Path -LiteralPath $cluster) {
        $resolved = (Resolve-Path -LiteralPath $cluster).Path
        if ($resolved -eq $cluster -and [IO.Path]::GetFileName($resolved) -match '^nexora-db-[0-9a-f]{32}$' -and
            [IO.Path]::GetDirectoryName($resolved) -eq $tempRoot.TrimEnd('\') -and !(Test-Path -LiteralPath (Join-Path $resolved 'postmaster.pid'))) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}

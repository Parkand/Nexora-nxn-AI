[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$checks = [ordered]@{}
$edition = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$checks.Windows11ProOrEnterprise = ([int]$edition.CurrentBuildNumber -ge 22000 -and $edition.EditionID -in @('Professional','Enterprise'))
$checks.X64 = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -eq 'X64'
$checks.HyperVManagement = $null -ne (Get-Command Get-VM -ErrorAction SilentlyContinue)
$service = Get-Service vmms -ErrorAction SilentlyContinue
$checks.VmManagementRunning = ($null -ne $service -and $service.Status -eq 'Running')
$docker = Get-Command docker.exe -ErrorAction SilentlyContinue
$checks.DockerCli = $null -ne $docker
$checks.Compose = $false
$checks.LinuxEngine = $false
if ($docker) {
    try {
        & $docker.Source compose version *> $null
        $checks.Compose = $LASTEXITCODE -eq 0
        $osType = & $docker.Source info --format '{{.OSType}}' 2>$null
        $checks.LinuxEngine = ($LASTEXITCODE -eq 0 -and $osType -eq 'linux')
    } catch { }
}
[pscustomobject]$checks | ConvertTo-Json
if ($checks.Values -contains $false) {exit 1}

$ErrorActionPreference='Stop'
$pidPath=Join-Path $PSScriptRoot 'artifacts/logs/server.pid'
if(Test-Path -LiteralPath $pidPath) {
    $serverId=[int](Get-Content -LiteralPath $pidPath)
    $server=Get-CimInstance Win32_Process -Filter "ProcessId=$serverId" -ErrorAction SilentlyContinue
    if($server -and $server.Name -eq 'dotnet.exe' -and $server.CommandLine -like '*Airport.Web.dll*') {
        Stop-Process -Id $serverId
        Write-Host 'Сервер Аэропорт остановлен.'
    } else {Write-Host 'Сервер уже остановлен.'}
}

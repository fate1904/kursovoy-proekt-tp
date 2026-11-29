$ErrorActionPreference='Stop'
$env:MSBuildEnableWorkloadResolver='false'
Push-Location $PSScriptRoot
try {
    $appPath=Join-Path $PSScriptRoot 'artifacts/web/Airport.Web.dll'
    if (!(Test-Path -LiteralPath $appPath)) {
        dotnet publish src/Airport.Web -c Release --self-contained false -o artifacts/web -p:NuGetAudit=false
        if ($LASTEXITCODE -ne 0) {throw 'Не удалось собрать приложение. Требуется .NET SDK 9.'}
    }
    $webDirectory=Split-Path -Parent $appPath
    $logDirectory=Join-Path $PSScriptRoot 'artifacts/logs'
    New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
    $server=Start-Process -FilePath 'dotnet' -ArgumentList @('Airport.Web.dll','--urls','http://127.0.0.1:5080') -WorkingDirectory $webDirectory -WindowStyle Hidden -RedirectStandardOutput (Join-Path $logDirectory 'server.log') -RedirectStandardError (Join-Path $logDirectory 'errors.log') -PassThru
    $server.Id | Set-Content -LiteralPath (Join-Path $logDirectory 'server.pid')
    $ready=$false
    for ($attempt=0; $attempt -lt 30; $attempt++) {
        if ($server.HasExited) {throw 'Сервер завершился. Проверьте artifacts/logs/errors.log; порт 5080 может быть занят.'}
        try {$response=Invoke-WebRequest -Uri 'http://127.0.0.1:5080/' -UseBasicParsing -TimeoutSec 1; if ($response.StatusCode -eq 200) {$ready=$true;break}} catch {}
        Start-Sleep -Milliseconds 300
    }
    if (!$ready) {throw 'Сервер не ответил. Проверьте журнал в artifacts/logs.'}
    $access=Join-Path $webDirectory 'data/initial-access.txt'
    if(Test-Path -LiteralPath $access) {Copy-Item -LiteralPath $access -Destination (Join-Path $PSScriptRoot 'Доступ сотрудников.txt') -Force}
    Start-Process 'http://127.0.0.1:5080/'
    Write-Host 'Веб-приложение открыто в браузере: http://127.0.0.1:5080/'
    Write-Host 'Для остановки выполните Stop-Web.ps1.'
} finally {Pop-Location}

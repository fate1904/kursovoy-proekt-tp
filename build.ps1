$ErrorActionPreference='Stop'
$env:MSBuildEnableWorkloadResolver='false'
Push-Location $PSScriptRoot
try {
    # скрипт собирает решение, запускает тесты и публикует сайт локально
    dotnet build Airport.sln -c Release -m:1 -nr:false -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Сборка не выполнена' }
    dotnet test tests/Airport.Tests -c Release --no-build --logger 'trx;LogFileName=tests.trx' --results-directory artifacts/test-results
    if ($LASTEXITCODE -ne 0) { throw 'Обнаружены ошибки в тестах' }
    dotnet publish src/Airport.Web -c Release --no-restore --self-contained false -o artifacts/web
    if ($LASTEXITCODE -ne 0) { throw 'Публикация не выполнена' }
} finally { Pop-Location }

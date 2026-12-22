$ErrorActionPreference = 'Stop'
$mysql = (Get-Command mysql.exe -ErrorAction Stop).Source
$mysqld = Join-Path (Split-Path -Parent $mysql) 'mysqld.exe'
$webData = Join-Path $PSScriptRoot 'src/Airport.Web/data'
$serverDir = Join-Path $env:LOCALAPPDATA 'AirportCoursework/MySql'
$databaseDir = Join-Path $serverDir 'db'
$settingsFile = Join-Path $webData 'mysql.local.json'
$adminFile = Join-Path $serverDir 'admin.cnf'
$port = 3307

# сервер принимает подключения только с этого компьютера
if (!(Test-Path -LiteralPath (Join-Path $databaseDir 'mysql'))) {
    throw "Существующий каталог MySQL не найден: $databaseDir"
}

if (!(Test-Path -LiteralPath $settingsFile) -or !(Test-Path -LiteralPath $adminFile)) {
    throw 'Файлы подключения к имеющемуся локальному экземпляру MySQL отсутствуют.'
}

function Test-AirportMySql {
    # при ошибке подключения скрипт запускает сервер
    $ErrorActionPreference = 'Continue'
    & $mysql "--defaults-extra-file=$adminFile" --protocol=TCP --host=127.0.0.1 "--port=$port" --connect-timeout=1 --batch --skip-column-names --execute='SELECT 1' 2>$null | Out-Null
    return $LASTEXITCODE -eq 0
}

if (!(Test-AirportMySql)) {
    $log = Join-Path $serverDir 'mysql.log'
    $arguments = @('--no-defaults', "--datadir=`"$databaseDir`"", "--log-error=`"$log`"", "--port=$port", '--bind-address=127.0.0.1', '--mysqlx=OFF')
    $server = Start-Process -FilePath $mysqld -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        if (Test-AirportMySql) { $ready = $true; break }
        if ($server.HasExited) { break }
        Start-Sleep -Milliseconds 500
    }
    if (!$ready) { throw "Не удалось запустить MySQL. Журнал: $log" }
}
Write-Output "MySQL: 127.0.0.1:$port, схема airport"


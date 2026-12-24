$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Line($text) { Write-Output $text }
function Head($text) { Write-Output ''; Write-Output "================ $text ================" }

Head 'AIniceCtrl 异常检测'

Head '1. 系统服务'
$svc = Get-CimInstance Win32_Service -Filter "Name='AIniceCtrlService'"
if ($svc) {
    $svc | Select-Object Name, State, StartMode, StartName, ProcessId, PathName | Format-List | Out-String | Write-Output
    $fail = sc.exe qfailure AIniceCtrlService 2>&1 | Out-String
    Line $fail.Trim()
} else {
    Line '未安装服务 AIniceCtrlService'
}

Head '2. 服务程序副本（%WINDIR%\AIniceCtrlService）'
$svcDir = Join-Path $env:WINDIR 'AIniceCtrlService'
if (Test-Path $svcDir) {
    Get-ChildItem $svcDir -Recurse | Select-Object FullName, Length, LastWriteTime |
        Format-Table -AutoSize | Out-String | Write-Output
} else {
    Line "目录不存在：$svcDir"
}

Head '3. 端口 7 / 9 / 61234'
$ports = Get-NetUDPEndpoint -LocalPort 7, 9, 61234
if ($ports) {
    foreach ($ep in $ports) {
        $proc = Get-Process -Id $ep.OwningProcess
        Line ("{0,-16}:{1,-6}  PID {2,-6}  {3}" -f $ep.LocalAddress, $ep.LocalPort, $ep.OwningProcess, $proc.ProcessName)
    }
} else {
    Line '没有进程占用这些端口'
}

Head '4. 相关进程'
$procs = Get-CimInstance Win32_Process -Filter "Name LIKE 'AIniceCtrl%'"
if ($procs) {
    $procs | Select-Object ProcessId, SessionId, Name, ExecutablePath |
        Format-Table -AutoSize | Out-String | Write-Output
} else {
    Line '没有 AIniceCtrl 进程在运行'
}

Head '5. 防火墙规则'
$fw = Get-NetFirewallRule -DisplayName 'AInice Ctrl UDP'
if ($fw) {
    $fw | Select-Object DisplayName, Enabled, Direction, Action, Profile |
        Format-List | Out-String | Write-Output
} else {
    Line '没有名为 AInice Ctrl UDP 的规则'
}

Head '6. 数据目录（%LOCALAPPDATA%\AIniceCtrl）'
$dataDir = Join-Path $env:LOCALAPPDATA 'AIniceCtrl'
if (Test-Path $dataDir) {
    Get-ChildItem $dataDir | Select-Object Name, Length, LastWriteTime |
        Format-Table -AutoSize | Out-String | Write-Output
} else {
    Line "目录不存在：$dataDir"
}
$config = Join-Path $dataDir 'Config.txt'
if (Test-Path $config) {
    Line '--- Config.txt ---'
    # 程序的配置与日志都是 UTF-8；Windows PowerShell 5.1 默认按 ANSI(GBK) 读无 BOM 文件，会出乱码
    Get-Content $config -Encoding UTF8 | Write-Output
} else {
    Line "Config.txt 不存在：$config"
}

Head '7. 服务日志（%ProgramData%\AIniceCtrl\logs\service.log 最后 15 行）'
$svcLog = Join-Path $env:ProgramData 'AIniceCtrl\logs\service.log'
if (Test-Path $svcLog) {
    Get-Content $svcLog -Tail 15 -Encoding UTF8 | Write-Output
} else {
    Line "日志不存在：$svcLog"
}

Head '8. 用户日志（%LOCALAPPDATA%\AIniceCtrl\logs\user.log 最后 15 行）'
$usrLog = Join-Path $dataDir 'logs\user.log'
if (Test-Path $usrLog) {
    Get-Content $usrLog -Tail 15 -Encoding UTF8 | Write-Output
} else {
    Line "日志不存在：$usrLog"
}

Head '检测完成'

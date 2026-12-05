<#
注册/更新开机启动的看门狗计划任务。需要以管理员身份运行。

用法：
  powershell -ExecutionPolicy Bypass -File register_watchdog.ps1 -ExePath "D:\...\Mef_VisionFrameSlave.exe"

可选：
  -MemoryLimitMB 4096   私有内存超过 4GB 时重启（默认 0 = 不检查）
  -TaskName 自定义任务名
#>

param(
    [Parameter(Mandatory = $true)]
    [string]$ExePath,

    [string]$TaskName = "Mef_VisionFrame_Watchdog",
    [int]$CheckIntervalSec = 30,
    [int]$MemoryLimitMB = 0
)

$ErrorActionPreference = "Stop"

$ExePath = [System.IO.Path]::GetFullPath($ExePath)
if (-not (Test-Path $ExePath)) {
    throw "主程序不存在：$ExePath"
}

$watchdog = Join-Path $PSScriptRoot "watchdog.ps1"
if (-not (Test-Path $watchdog)) {
    throw "看门狗脚本不存在：$watchdog"
}

$logPath = Join-Path $PSScriptRoot "watchdog.log"
$processName = [System.IO.Path]::GetFileNameWithoutExtension($ExePath)
$arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$watchdog`" -ExePath `"$ExePath`" -ProcessName `"$processName`" -CheckIntervalSec $CheckIntervalSec -MemoryLimitMB $MemoryLimitMB -LogPath `"$logPath`""

$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument $arguments
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -RestartCount 999 `
    -RestartInterval (New-TimeSpan -Minutes 1) `
    -ExecutionTimeLimit ([TimeSpan]::Zero)

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger `
    -Principal $principal -Settings $settings -Force | Out-Null

Write-Host "已注册计划任务：$TaskName"
Write-Host "看门狗日志：$logPath"

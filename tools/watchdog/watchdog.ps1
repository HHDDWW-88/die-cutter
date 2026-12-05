<#
仿真长跑看门狗。

职责：
1. 主程序不存在时按原路径启动；
2. 进程无响应（Responding=false）连续 N 次时结束并重启；
3. 可选私有内存阈值，超限记录并重启（默认关闭）；
4. 自身日志按大小滚动，不覆盖现场日志。

注意：
- 不要与主程序同名，避免主程序单实例检查弹框；
- 主程序退出是 Environment.Exit(0) 硬退出，不要等待它优雅清理；
- 计划任务建议以 SYSTEM/最高权限运行（见 register_watchdog.ps1）。
#>

param(
    [Parameter(Mandatory = $true)]
    [string]$ExePath,

    [string]$ProcessName = "Mef_VisionFrameSlave",
    [int]$CheckIntervalSec = 30,
    [int]$MaxUnresponsiveChecks = 3,
    [int]$MemoryLimitMB = 0,
    [string]$LogPath = ""
)

$ErrorActionPreference = "Continue"

if ([string]::IsNullOrWhiteSpace($LogPath)) {
    $LogPath = Join-Path $PSScriptRoot "watchdog.log"
}
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    throw "必须指定主程序路径 -ExePath"
}
$ExePath = [System.IO.Path]::GetFullPath($ExePath)
$WorkDir = Split-Path -Parent $ExePath

function Write-WatchdogLog([string]$message) {
    try {
        $dir = Split-Path -Parent $LogPath
        if ($dir -and -not (Test-Path $dir)) {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
        }

        # 简单滚动：超过 10MB 切一份，保留上一份
        if (Test-Path $LogPath) {
            $size = (Get-Item $LogPath).Length
            if ($size -gt 10MB) {
                $backup = $LogPath + ".1"
                if (Test-Path $backup) { Remove-Item $backup -Force -ErrorAction SilentlyContinue }
                Move-Item $LogPath $backup -Force -ErrorAction SilentlyContinue
            }
        }

        $line = "{0:yyyy-MM-dd HH:mm:ss.fff}  {1}" -f (Get-Date), $message
        Add-Content -Path $LogPath -Value $line -Encoding UTF8
    } catch {
        # 看门狗日志失败不能影响主流程
    }
}

function Start-MainProcess {
    try {
        Write-WatchdogLog "启动主程序：$ExePath"
        Start-Process -FilePath $ExePath -WorkingDirectory $WorkDir | Out-Null
    } catch {
        Write-WatchdogLog "启动主程序失败：$($_.Exception.Message)"
    }
}

# 单实例：计划任务重复触发时不能出现两个看门狗同时拉起主程序
$mutexName = "Global\Mef_VisionFrame_Watchdog"
$mutex = New-Object System.Threading.Mutex($false, $mutexName)
$hasMutex = $false
try {
    $hasMutex = $mutex.WaitOne(0)
} catch {
    $hasMutex = $false
}
if (-not $hasMutex) {
    $mutex.Dispose()
    exit 0
}

Write-WatchdogLog "看门狗启动：process=$ProcessName exe=$ExePath interval=${CheckIntervalSec}s memoryLimit=${MemoryLimitMB}MB"
$unresponsive = 0

try {
    while ($true) {
        try {
            $proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1

            if ($null -eq $proc) {
                $unresponsive = 0
                Start-MainProcess
            } else {
                $responding = $true
                try { $responding = $proc.Responding } catch { $responding = $true }

                if (-not $responding) {
                    $unresponsive++
                    Write-WatchdogLog "主程序无响应 ${unresponsive}/${MaxUnresponsiveChecks}"
                    if ($unresponsive -ge $MaxUnresponsiveChecks) {
                        Write-WatchdogLog "连续无响应达到阈值，结束进程 PID=$($proc.Id)"
                        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
                        Start-Sleep -Seconds 2
                        Start-MainProcess
                        $unresponsive = 0
                    }
                } else {
                    $unresponsive = 0

                    if ($MemoryLimitMB -gt 0) {
                        $mb = [math]::Round($proc.PrivateMemorySize64 / 1MB, 0)
                        if ($mb -gt $MemoryLimitMB) {
                            Write-WatchdogLog "主程序私有内存 ${mb}MB 超过阈值 ${MemoryLimitMB}MB，结束并重启"
                            try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
                            Start-Sleep -Seconds 2
                            Start-MainProcess
                        }
                    }
                }
            }
        } catch {
            Write-WatchdogLog "检查异常：$($_.Exception.Message)"
        }

        Start-Sleep -Seconds $CheckIntervalSec
    }
} finally {
    try { $mutex.ReleaseMutex() } catch { }
    $mutex.Dispose()
}

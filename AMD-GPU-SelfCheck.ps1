#requires -Version 5.1
<#
  AMD 显卡自检（精简版）
  只查三项：驱动在不在 / 刷新率>=59 / 设备管理器有无黄色感叹号
  控制台只给结论；报告文件记录详细数据。
  结果写进文件名：AMD自检-正常-xxx.txt 或 AMD自检-掉驱动-xxx.txt
#>
$ErrorActionPreference = 'SilentlyContinue'

$now = Get-Date

# ===== 1. 驱动是否存在 =====
$gpus = @(Get-CimInstance Win32_VideoController | Where-Object { $_.Name -match 'AMD|Radeon' })
$driverOK = ($gpus.Count -gt 0) -and ($gpus[0].DriverVersion)
$driverVer  = if ($gpus.Count) { $gpus[0].DriverVersion } else { '(无显卡)' }
$driverDate = if ($gpus[0].DriverDate) { $gpus[0].DriverDate.ToString('yyyy-MM-dd') } else { '未知' }
$gpuName    = if ($gpus.Count) { $gpus[0].Name } else { '(无)' }

# ===== 2. 刷新率是否 >= 59 =====
$rates = @($gpus | ForEach-Object { [int]$_.CurrentRefreshRate })
$refreshOK = ($rates.Count -gt 0) -and (@($rates | Where-Object { $_ -ge 59 }).Count -ge 1)
$refreshText = if ($rates.Count) { ($rates -join ', ') + ' Hz' } else { '无数据' }
$resText = if ($gpus.Count) { $gpus[0].CurrentHorizontalResolution.ToString() + 'x' + $gpus[0].CurrentVerticalResolution } else { '-' }

# ===== 3. 设备管理器有无黄色感叹号 =====
$bad = @(Get-PnpDevice -Class Display | Where-Object { $_.Status -ne 'OK' })
$deviceOK = ($bad.Count -eq 0)
$badText = if ($deviceOK) { '无' } else { ($bad | ForEach-Object { $_.FriendlyName + ' [' + $_.Status + ']' }) -join '; ' }
$allDev = @(Get-PnpDevice -Class Display | ForEach-Object { $_.FriendlyName + ' [' + $_.Status + ']' }) -join ', '

# ===== 汇总 =====
$allOK  = $driverOK -and $refreshOK -and $deviceOK
$result = if ($allOK) { '正常' } else { '掉驱动' }
$color  = if ($allOK) { 'Green' } else { 'Red' }

# ===== 控制台：只给结论 =====
Write-Host ''
Write-Host ('  显卡   : ' + $gpuName)
Write-Host ('  驱动   : ' + $driverVer + '  (' + $driverDate + ')')
Write-Host ('  刷新率 : ' + $refreshText + '  ' + $resText)
Write-Host ('  感叹号 : ' + $badText)
Write-Host ''
Write-Host ('  ==> ' + $result) -ForegroundColor $color
Write-Host ''

# ===== 报告：详细日志，结果写进文件名 =====
$L = @()
$L += '=============================='
$L += ' AMD 显卡自检报告'
$L += '=============================='
$L += '检查时间 : ' + $now.ToString('yyyy-MM-dd HH:mm:ss')
$L += '主机     : ' + (Get-CimInstance Win32_ComputerSystem).Model
$L += '结论     : ' + $result
$L += ''
$L += '[1] 驱动是否存在'
$L += '  显卡型号 : ' + $gpuName
$L += '  驱动版本 : ' + $driverVer
$L += '  驱动日期 : ' + $driverDate
$L += '  显卡状态 : ' + $(if ($gpus.Count) { $gpus[0].Status } else { '-' })
$L += '  判定     : ' + $(if ($driverOK) { '通过 - 检测到驱动' } else { '失败 - 未检测到 AMD 驱动' })
$L += '  来源     : Get-CimInstance Win32_VideoController -> DriverVersion'
$L += ''
$L += '[2] 刷新率是否 >= 59 Hz'
$L += '  实测刷新率 : ' + $refreshText
$L += '  当前分辨率 : ' + $resText
$L += '  判定       : ' + $(if ($refreshOK) { '通过 - 刷新率 >= 59' } else { '失败 - 刷新率 < 59 或无数据' })
$L += '  来源       : Win32_VideoController -> CurrentRefreshRate'
$L += ''
$L += '[3] 设备管理器黄色感叹号'
$L += '  全部显示设备 : ' + $allDev
$L += '  异常设备     : ' + $badText
$L += '  判定         : ' + $(if ($deviceOK) { '通过 - 无黄色感叹号' } else { '失败 - 存在异常设备' })
$L += '  来源         : Get-PnpDevice -Class Display -> Status (非 OK 即感叹号)'
$L += ''
$L += '=============================='
$L += '最终结果 : ' + $result
$L += '=============================='

$report = Join-Path $PSScriptRoot ('AMD自检-' + $result + '-' + $now.ToString('yyyyMMdd-HHmmss') + '.txt')
$L | Out-File -FilePath $report -Encoding UTF8
Write-Host ('  详细日志: ' + $report) -ForegroundColor DarkGray

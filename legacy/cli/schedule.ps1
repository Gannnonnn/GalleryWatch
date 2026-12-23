param([ValidateSet('install','remove')][string]$Action = 'install')
$ErrorActionPreference = 'Stop'
$name = 'GalleryVersionMonitor'
if ($Action -eq 'remove') {
    Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host 'Scheduled task removed.'
    exit
}
$launcher = Join-Path $PSScriptRoot 'monitor.ps1'
$args = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $launcher + '" scan --open-on-new'
$actionObj = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $args -WorkingDirectory $PSScriptRoot
# Repeat every 6 hours; user must be logged in to see the dashboard notification.
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(2) -RepetitionInterval (New-TimeSpan -Hours 6)
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 40)
$principal = New-ScheduledTaskPrincipal -UserId ([System.Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $actionObj -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null
Write-Host 'Scheduled task installed (every six hours, interactive account).'

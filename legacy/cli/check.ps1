param([string]$File)
$ErrorActionPreference = 'Stop'
if (-not $File) {
    Add-Type -AssemblyName System.Windows.Forms
    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Filter = 'Comic archive (*.cbz;*.zip)|*.cbz;*.zip|All files (*.*)|*.*'
    $dialog.Title = 'Select a manually downloaded archive'
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { exit }
    $File = $dialog.FileName
}
$gidText = Read-Host 'New gallery GID (Enter to check exact duplicates only)'
$argsList = @('check', $File)
if ($gidText) {
    $gid = 0L
    if (-not [long]::TryParse($gidText, [ref]$gid) -or $gid -le 0) { Write-Error 'Invalid GID' }
    $argsList += @('--gid', "$gid")
}
& (Join-Path $PSScriptRoot 'monitor.ps1') @argsList

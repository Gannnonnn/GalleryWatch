param([Parameter(ValueFromRemainingArguments=$true)][string[]]$Arguments)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$python = Join-Path $PSScriptRoot '..\..\runtime\python.exe'
if (-not (Test-Path -LiteralPath $python)) {
    $python = (Get-Command python -ErrorAction Stop).Source
}
$env:PYTHONIOENCODING = 'utf-8'
& $python (Join-Path $PSScriptRoot 'monitor.py') @Arguments
exit $LASTEXITCODE

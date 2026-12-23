$ErrorActionPreference = "Stop"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    foreach ($test in @("legacy/cli/test_monitor.py","test_pending.py","test_retry.py","test_library_update.py","Modern/test_upgrade.py")) {
        & ./runtime/python.exe -X utf8 -B $test
        if ($LASTEXITCODE -ne 0) { throw "Failed: $test" }
    }
} finally { Pop-Location }

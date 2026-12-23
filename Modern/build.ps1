param([string]$Action="build")
$ErrorActionPreference="Stop"
$original=@{}
foreach($key in @("DOTNET_ROOT","PATH","DOTNET_CLI_HOME","APPDATA","LOCALAPPDATA","NUGET_HTTP_CACHE_PATH","NUGET_PACKAGES","DOTNET_CLI_TELEMETRY_OPTOUT","DOTNET_NOLOGO")){
 $original[$key]=[Environment]::GetEnvironmentVariable($key)
}
Push-Location $PSScriptRoot
try {
$tools=(Resolve-Path ..).Path+"\.tools"
if(Test-Path "$tools\dotnet\dotnet.exe"){
 $env:DOTNET_ROOT="$tools\dotnet"
 $env:PATH="$env:DOTNET_ROOT;$env:PATH"
}
$env:DOTNET_CLI_HOME=$tools
$env:APPDATA=$tools
$env:LOCALAPPDATA=$tools
$env:NUGET_HTTP_CACHE_PATH="$tools/http"
$env:NUGET_PACKAGES="$tools\packages"
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:DOTNET_NOLOGO=1
if($Action -eq "restore"){dotnet restore --locked-mode --configfile NuGet.Config --disable-build-servers}
elseif($Action -eq "format"){dotnet format whitespace . --folder --include (Get-ChildItem -File *.cs).Name}
elseif($Action -eq "cleancheck"){
 $out=Join-Path $PSScriptRoot ("obj/local-test-"+[guid]::NewGuid())
 dotnet publish --no-build --no-restore -c Release -o $out
 if($LASTEXITCODE -ne 0){throw "Deployment failed"}
 & ../runtime/python.exe -B stage.py $out
 if($LASTEXITCODE -ne 0){throw "Backend staging failed"}
 $qa=Join-Path $PSScriptRoot "bin/QA/win-x64"
 & ../runtime/python.exe -B portable_test.py $out $qa
}
elseif($Action -eq "publish"){
 $out=Join-Path $PSScriptRoot "obj/upgrade-stage"
 if(Test-Path $out){$out=Join-Path $PSScriptRoot ("obj/upgrade-"+[guid]::NewGuid())}
 dotnet publish --no-restore -c Release -o $out
}
elseif($Action -eq "qa"){dotnet build --no-restore -c Release -p:GuiQA=true -o "bin/QA/win-x64"}
else{dotnet $Action --no-restore -c Release}
if($LASTEXITCODE -ne 0){throw "dotnet $Action failed"}
if($Action -eq "publish"){
 & ../runtime/python.exe -B stage.py $out
 if($LASTEXITCODE -ne 0){throw "Backend staging failed"}
 & ../runtime/python.exe -B upgrade.py $out
 if($LASTEXITCODE -ne 0){throw "Close Gallery Watch and retry the local upgrade."}
}
}finally{
 Pop-Location
 foreach($key in $original.Keys){[Environment]::SetEnvironmentVariable($key,$original[$key])}
}
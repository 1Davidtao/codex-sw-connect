[CmdletBinding()]
param([string]$InteropPath)
$ErrorActionPreference='Stop'
$codex=(Get-Command codex.exe -ErrorAction Stop).Source
$base=Join-Path $env:LOCALAPPDATA 'CodexSW\sw-local'
$target=Join-Path $base 'plugins\sw-connect'
$runtime=Join-Path $base 'runtime\1.0.0'
$exe=Join-Path $runtime 'Bridge.exe'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dll='SolidWorks.Interop.sldworks.dll'
if(!$InteropPath){
    $running=Get-Process -Name SLDWORKS -ErrorAction SilentlyContinue | Select-Object -First 1
    $candidates=@()
    if($running -and $running.Path){$candidates+=(Join-Path (Split-Path $running.Path) "api\redist\$dll")}
    $candidates+="$env:ProgramFiles\SOLIDWORKS Corp\SOLIDWORKS\api\redist\$dll"
    $InteropPath=$candidates | Where-Object {Test-Path -LiteralPath $_ -PathType Leaf} | Select-Object -First 1
}
if(!$InteropPath -or !(Test-Path -LiteralPath $InteropPath -PathType Leaf)){throw "Start SOLIDWORKS first or provide -InteropPath for $dll"}
if(!(Test-Path -LiteralPath $csc)){throw 'Requires .NET Framework 4.8 on Windows x64.'}
if(Test-Path -LiteralPath $base){throw "An existing installation directory was found at $base. No files changed."}
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot\.agents","$PSScriptRoot\plugins" -Destination $base -Recurse -Force
Copy-Item -LiteralPath $InteropPath -Destination "$runtime\$dll"
& $csc /nologo /platform:x64 /optimize+ /codepage:65001 /target:exe "/out:$exe" /r:System.Web.Extensions.dll "/r:$runtime\$dll" "$PSScriptRoot\src\Bridge.cs"
if($LASTEXITCODE){throw 'C# compilation failed.'}
$cfg=@{mcpServers=@{solidworks_local=@{command=$exe;args=@();startup_timeout_sec=20;tool_timeout_sec=90}}}
[IO.File]::WriteAllText("$target\.mcp.json",($cfg | ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
& $codex plugin marketplace add $base --json
if($LASTEXITCODE){throw "Could not register marketplace at $base"}
& $codex plugin add sw-connect@sw-local --json
if($LASTEXITCODE){throw 'Could not add sw-connect@sw-local'}
Write-Output 'SW Connect installed. Start a new Codex chat and use $sw-connect.'

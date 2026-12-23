[CmdletBinding()]
param([string]$InteropPath,[switch]$SkipDwg)
$ErrorActionPreference='Stop'
$codex=(Get-Command codex.exe -ErrorAction Stop).Source
$base=Join-Path $env:LOCALAPPDATA 'CodexSW\sw-local'
$target=Join-Path $base 'plugins\sw-connect'
$version='2.1.0'
$stamp=[Guid]::NewGuid().ToString('N').Substring(0,10)
$runtime=Join-Path $base "runtime\$version-$stamp"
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
$manifest=Join-Path $target '.codex-plugin\plugin.json'
$upgrade=Test-Path -LiteralPath $manifest
if($upgrade -and (Get-Content -Raw -Encoding UTF8 -LiteralPath $manifest | ConvertFrom-Json).name -ne 'sw-connect'){throw 'Unexpected plugin in target folder.'}
if(!$upgrade -and (Test-Path -LiteralPath $target)){throw 'Unexpected plugin directory. No files changed.'}
$markets=(& $codex plugin marketplace list --json | ConvertFrom-Json).marketplaces
if($LASTEXITCODE){throw 'Could not list marketplaces.'}
$market=$markets | Where-Object {$_.name -eq 'sw-local'}
if($market -and $market.root -ne $base){throw 'sw-local already points to another folder.'}
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
$sources=@('Bridge.cs','Design.cs','Modeling.cs','Build.cs','Drawing.cs','Delivery.cs','Package.cs') | ForEach-Object {Join-Path $PSScriptRoot "src\$_"}
Copy-Item -LiteralPath $InteropPath -Destination "$runtime\$dll"
& $csc /nologo /platform:x64 /optimize+ /codepage:65001 /target:exe "/out:$exe" /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/r:$runtime\$dll" $sources
if($LASTEXITCODE){throw 'C# compilation failed.'}
Copy-Item -LiteralPath "$PSScriptRoot\src\Preview.html" -Destination $runtime
if(!$SkipDwg){
    $node=(Get-Command node.exe -ErrorAction Stop).Source
    $npm=(Get-Command npm.cmd -ErrorAction Stop).Source
    if([int]((& $node -p 'process.versions.node').Split('.')[0]) -lt 20){throw 'DWG requires Node.js 20+. Use -SkipDwg for native-only installation.'}
    $reader=Join-Path $runtime 'dwg'
    New-Item -ItemType Directory -Path $reader -Force | Out-Null
    foreach($name in 'package.json','package-lock.json','read.mjs','geometry.mjs'){
        Copy-Item -LiteralPath "$PSScriptRoot\dwg\$name" -Destination $reader
    }
    & $npm ci --prefix $reader --prefer-offline --no-audit --no-fund --ignore-scripts
    if($LASTEXITCODE){throw 'DWG dependency installation failed. Check npm or use -SkipDwg.'}
    [IO.File]::WriteAllText("$runtime\node-path.txt",$node,[Text.UTF8Encoding]::new($false))
}
if($upgrade){
    $backup=Join-Path $env:LOCALAPPDATA "CodexSW\backup-$stamp"
    New-Item -ItemType Directory -Path $backup | Out-Null
    Copy-Item -LiteralPath "$base\.agents","$base\plugins" -Destination $backup -Recurse
    Write-Output "Previous plugin backed up in $backup"
}
Copy-Item -LiteralPath "$PSScriptRoot\.agents","$PSScriptRoot\plugins" -Destination $base -Recurse -Force
$cfg=@{mcpServers=@{solidworks_local=@{command=$exe;args=@();startup_timeout_sec=20;tool_timeout_sec=600}}}
[IO.File]::WriteAllText("$target\.mcp.json",($cfg | ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
if(!$market){
    & $codex plugin marketplace add $base --json
    if($LASTEXITCODE){throw "Could not register marketplace at $base"}
}
& $codex plugin add sw-connect@sw-local --json
if($LASTEXITCODE){throw 'Could not add sw-connect@sw-local'}
$installed=(& $codex plugin list -m sw-local --json | ConvertFrom-Json).installed
if(!($installed | Where-Object {$_.name -eq 'sw-connect' -and $_.enabled -and $_.version -eq $version})){
    throw 'SW Connect version check failed. Check codex plugin list -m sw-local.'
}
Write-Output 'SW Connect 2.1.0 installed. Start a new Codex chat and use $sw-connect.'

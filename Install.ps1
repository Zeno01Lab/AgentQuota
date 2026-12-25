# Optional per-user copy. No elevation, registry writes, startup entries or downloads.
# A portable install needs only AgentQuota.exe. Autostart is opt-in in the widget menu.
[CmdletBinding()]
param([switch]$NoLaunch,[string]$ExpectedHash)
$ErrorActionPreference = 'Stop'
$source=Join-Path $PSScriptRoot 'AgentQuota.exe'
if(!(Test-Path -LiteralPath $source -PathType Leaf)){$source=Join-Path $PSScriptRoot 'out-v7\AgentQuota.exe'}
$local=[Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
if([string]::IsNullOrWhiteSpace($local)){throw 'Current user profile unavailable.'}
$dir=Join-Path $local 'Programs\AgentQuota'
$target=Join-Path $dir 'AgentQuota.exe'
$hash=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
if($ExpectedHash -and $hash -ne $ExpectedHash){throw 'Source hash mismatch.'}
$ver=(Get-Item -LiteralPath $source).VersionInfo
if($ver.ProductName -ne 'Agent Quota' -or $ver.FileVersion -ne '7.1.0.0'){throw 'Unexpected version.'}
[void][IO.Directory]::CreateDirectory($dir)
if(((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Install folder is a link.'}
if(Test-Path -LiteralPath $target){
    if(((Get-Item -LiteralPath $target -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Application path is a link.'}
    if((Get-FileHash -LiteralPath $target).Hash -ne $hash){throw 'Another build is installed. Back it up and exit the previous version before replacing it manually.'}
}else{
    [IO.File]::Copy($source,$target,$false)
}
if((Get-FileHash -LiteralPath $target).Hash -ne $hash){throw 'Copy verification failed.'}
Write-Output "Verified executable: $target"
if(!$NoLaunch){Start-Process -FilePath $target -WorkingDirectory $dir -WindowStyle Normal}

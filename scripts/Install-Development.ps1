# Per-user side-by-side installation of a verified development ZIP. No elevation.
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Mandatory=$true)][string]$Zip,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$ExpectedSha256
)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath $Zip).Path
$actual=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
if($actual -ne $ExpectedSha256){throw 'ZIP SHA-256 mismatch.'}
$root=Join-Path $env:LOCALAPPDATA 'Programs\YaacidNext'
$target=Join-Path $root $actual.Substring(0,16)
if(Test-Path -LiteralPath $target){throw 'This build is already installed. No existing files changed.'}
if($PSCmdlet.ShouldProcess($target,'Extract verified development build')){
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $temp=Join-Path $root ([guid]::NewGuid().ToString('N'))
    try{
        Expand-Archive -LiteralPath $source -DestinationPath $temp
        if(-not (Test-Path -LiteralPath (Join-Path $temp 'YaacidNext.Windows.exe') -PathType Leaf)){throw 'Missing executable.'}
        Move-Item -LiteralPath $temp -Destination $target
    }finally{
        if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp -Recurse -Force}
    }
    Write-Output (Join-Path $target 'YaacidNext.Windows.exe')
}

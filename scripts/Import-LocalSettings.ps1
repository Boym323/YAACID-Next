# Explicitly mapped, local HKCU import. Never prints the values being imported.
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Mandatory=$true)][string]$RegistryPath,
    [Parameter(Mandatory=$true)][hashtable]$Mapping,
    [hashtable]$Values=@{},
    [string]$OutputPath=(Join-Path $env:LOCALAPPDATA 'YaacidNext\settings.dat')
)
$ErrorActionPreference='Stop'
if($RegistryPath -notmatch '^HKCU:\\Software\\'){throw 'Only current-user Software registry keys are supported.'}
$allowed=@('Host','Port','User','Secret','Exe')
$additional=@('Did','Extension','Tls','PlaintextApproved')
foreach($key in $Mapping.Keys){if($key -cnotin $allowed){throw 'Unsupported registry mapping key.'}}
foreach($key in $Values.Keys){if($key -cnotin $additional){throw 'Unsupported value override.'}}
$full=[IO.Path]::GetFullPath($OutputPath)
if(Test-Path -LiteralPath $full){throw 'Settings already exist; import will not overwrite.'}
if(-not $PSCmdlet.ShouldProcess($full,'Import selected local settings and encrypt with DPAPI')){return}
$config=@{AutoStart=$false;AutoConnect=$false;AutoOpen=$false;Tls=$true;PlaintextApproved=$false}
foreach($key in $Mapping.Keys){
    $value=Get-ItemPropertyValue -LiteralPath $RegistryPath -Name ([string]$Mapping[$key])
    if($key -eq 'Port'){$config[$key]=[int]$value}else{$config[$key]=[string]$value}
}
foreach($key in $Values.Keys){
    if($key -in @('Tls','PlaintextApproved')){
        if($Values[$key] -isnot [bool]){throw 'Boolean value expected.'}
        $config[$key]=$Values[$key]
    }else{$config[$key]=[string]$Values[$key]}
}
if($config.ContainsKey('Port') -and ($config.Port -lt 1 -or $config.Port -gt 65535)){throw 'Invalid port.'}
if($config.Tls){$config.PlaintextApproved=$false}
try{Add-Type -AssemblyName System.Security.Cryptography.ProtectedData -ErrorAction Stop}catch{Add-Type -AssemblyName System.Security}
$plain=[Text.Encoding]::UTF8.GetBytes(($config | ConvertTo-Json -Compress))
$parent=[IO.Path]::GetDirectoryName($full)
$temp=Join-Path $parent ([guid]::NewGuid().ToString('N')+'.tmp')
try{
    $encrypted=[Security.Cryptography.ProtectedData]::Protect($plain,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    [IO.File]::WriteAllBytes($temp,$encrypted)
    [IO.File]::Move($temp,$full)
}finally{
    [Array]::Clear($plain,0,$plain.Length)
    if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp -Force}
}
Write-Output 'Local encrypted settings imported. Review settings before connecting.'

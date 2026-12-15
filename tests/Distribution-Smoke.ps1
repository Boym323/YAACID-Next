$ErrorActionPreference='Stop'
$root=Join-Path $PSScriptRoot '..'
$reg='HKCU:\Software\YaacidNext-CI-'+[guid]::NewGuid().ToString('N')
$temp=Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
$settings=Join-Path $temp 'settings.dat'
$installed=$null
try{
    New-Item -Path $reg -Force | Out-Null
    New-ItemProperty -Path $reg -Name 'Server' -Value 'example.invalid' | Out-Null
    New-ItemProperty -Path $reg -Name 'Password' -Value 'synthetic-only' | Out-Null
    & (Join-Path $root 'scripts/Import-LocalSettings.ps1') -RegistryPath $reg -Mapping @{Host='Server';Secret='Password'} -Values @{Did='5550100'} -OutputPath $settings -Confirm:$false
    $data=[IO.File]::ReadAllBytes($settings)
    if([Text.Encoding]::UTF8.GetString($data).Contains('synthetic-only')){throw 'Plaintext secret found.'}
    $clear=[Security.Cryptography.ProtectedData]::Unprotect($data,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    try{
        $parsed=[Text.Encoding]::UTF8.GetString($clear) | ConvertFrom-Json
        if($parsed.Host -ne 'example.invalid' -or $parsed.Secret -ne 'synthetic-only' -or $parsed.Did -ne '5550100' -or $parsed.AutoStart -or $parsed.AutoConnect){throw 'Import validation failed.'}
    }finally{[Array]::Clear($clear,0,$clear.Length)}
    $zip=Join-Path $root 'artifacts/YaacidNext-win-x64.zip'
    $hash=(Get-Content (Join-Path $root 'artifacts/SHA256.txt') -Raw).Trim()
    $rejected=$false
    try{& (Join-Path $root 'scripts/Install-Development.ps1') -Zip $zip -ExpectedSha256 ('0'*64) -Confirm:$false}catch{$rejected=$true}
    if(-not $rejected){throw 'Bad checksum accepted.'}
    $installed=& (Join-Path $root 'scripts/Install-Development.ps1') -Zip $zip -ExpectedSha256 $hash -Confirm:$false
    if(-not (Test-Path -LiteralPath $installed -PathType Leaf)){throw 'Installed executable missing.'}
    Write-Output 'PASS DPAPI registry import, checksum rejection and per-user extraction'
}finally{
    if(Test-Path -LiteralPath $reg){Remove-Item -LiteralPath $reg -Recurse -Force}
    if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp -Recurse -Force}
    if($installed -and (Test-Path -LiteralPath $installed)){Remove-Item -LiteralPath (Split-Path -Parent $installed) -Recurse -Force}
}

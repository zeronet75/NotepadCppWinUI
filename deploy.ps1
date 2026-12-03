$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'NotepadCppWinUI.csproj'

dotnet build $proj -c Release -p:Platform=x64 -v:q
if ($LASTEXITCODE -ne 0) { throw 'La compilacion fallo.' }

$msix = Get-ChildItem (Join-Path $root 'AppPackages') -Recurse -Filter '*.msix' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $msix) { throw 'No se encontro el MSIX.' }

$signed = Join-Path $root 'NotepadCppWinUI_signed.msix'
Copy-Item $msix.FullName $signed -Force
$signtool = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter 'signtool.exe' -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
    Sort-Object FullName -Descending | Select-Object -First 1).FullName
if (-not $signtool) { throw 'No se encontro signtool.exe.' }

$pfxPath = Join-Path $root 'OpenCode.pfx'
$pfxSecret = Join-Path $root '.pfx-password'
$pfxPass = $env:NOTEPADCPP_PFX_PASSWORD
if (-not $pfxPass -and (Test-Path $pfxSecret)) {
    $pfxPass = (Get-Content $pfxSecret -Raw).Trim()
}

if (-not (Test-Path $pfxPath)) {
    if (-not $pfxPass) {
        $pfxPass = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 24 | ForEach-Object { [char]$_ })
        Set-Content -Path $pfxSecret -Value $pfxPass -NoNewline
    }
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=OpenCode' `
        -KeyUsage DigitalSignature -FriendlyName 'NotepadCppWinUI Self-Signed' `
        -CertStoreLocation 'Cert:\CurrentUser\My'
    Export-PfxCertificate -Cert $cert -FilePath $pfxPath `
        -Password (ConvertTo-SecureString -String $pfxPass -Force -AsPlainText) | Out-Null
    Export-Certificate -Cert $cert -FilePath (Join-Path $root 'OpenCode.cer') | Out-Null
}
if (-not $pfxPass) { throw 'No se pudo obtener la contrasena del PFX.' }

& $signtool sign /fd SHA256 /a /f $pfxPath /p $pfxPass $signed | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'La firma del MSIX fallo.' }

Get-Process NotepadCppWinUI -ErrorAction SilentlyContinue | Stop-Process -Force
$pkg = Get-AppxPackage -Name 'NotepadCppWinUI' -ErrorAction SilentlyContinue
if ($pkg) { Remove-AppxPackage -Package $pkg.PackageFullName -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 400
$cerPath = Join-Path $root 'OpenCode.cer'
if (Test-Path $cerPath) {
    try { Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\CurrentUser\TrustedPeople' | Out-Null } catch { Write-Warning "Import-Certificate fallo: $($_.Exception.Message)" }
}
Add-AppxPackage -Path $signed
$pkg = Get-AppxPackage -Name 'NotepadCppWinUI'
if (-not $pkg) { throw 'El paquete no quedo instalado.' }
Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
Write-Host "OK: $($pkg.PackageFullName)"

# Builds dist\AutoEqualizer.msix for the Microsoft Store (unsigned: the Store signs it), and
# dist\AutoEqualizer-test.msix + AutoEqualizer-test.cer, self-signed, to try the package on a PC first.
# The package identity comes from store/identity.json (values from Partner Center > Product identity).
param([string]$Version = "0.1.0")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$identity = Get-Content (Join-Path $PSScriptRoot "identity.json") -Raw | ConvertFrom-Json
$IdentityName = $identity.IdentityName
$Publisher = $identity.Publisher
$PublisherDisplayName = $identity.PublisherDisplayName
$layout = Join-Path $root "msix-layout"
$dist = Join-Path $root "dist"
Remove-Item -Recurse -Force $layout -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $dist | Out-Null

# A normal (not single-file) self-contained publish: MSIX installs it as a folder.
dotnet publish (Join-Path $root "src/AutoEqualizer") -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -o $layout
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Copy-Item -Recurse (Join-Path $PSScriptRoot "Assets") (Join-Path $layout "Assets")
$v = [Version]$Version
$manifest = (Get-Content (Join-Path $PSScriptRoot "AppxManifest.xml") -Raw).
    Replace('$IDENTITY_NAME$', $IdentityName).
    Replace('$PUBLISHER$', [Security.SecurityElement]::Escape($Publisher)).
    Replace('$PUBLISHER_DISPLAY_NAME$', [Security.SecurityElement]::Escape($PublisherDisplayName)).
    Replace('$VERSION$', "$($v.Major).$($v.Minor).$([Math]::Max($v.Build, 0)).0")
Set-Content (Join-Path $layout "AppxManifest.xml") $manifest -Encoding UTF8

# makeappx and signtool ship with the Windows SDK on GitHub's Windows runners.
$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64" -Directory | Sort-Object Name | Select-Object -Last 1
$makeappx = Join-Path $sdk.FullName "makeappx.exe"
$signtool = Join-Path $sdk.FullName "signtool.exe"

# resources.pri lets Windows pick the right logo size for each scale.
$makepri = Join-Path $sdk.FullName "makepri.exe"
$priconfig = Join-Path $env:TEMP "priconfig.xml"
& $makepri createconfig /cf $priconfig /dq en-US /o
& $makepri new /pr $layout /cf $priconfig /mn (Join-Path $layout "AppxManifest.xml") /of (Join-Path $layout "resources.pri") /o
if ($LASTEXITCODE -ne 0) { throw "makepri failed" }

$msix = Join-Path $dist "AutoEqualizer.msix"
& $makeappx pack /o /d $layout /p $msix
if ($LASTEXITCODE -ne 0) { throw "makeappx failed" }

# Test copy: signed with a throwaway certificate whose subject matches the Publisher.
$test = Join-Path $dist "AutoEqualizer-test.msix"
Copy-Item $msix $test -Force
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $Publisher -CertStoreLocation Cert:\CurrentUser\My `
    -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /s My $test
if ($LASTEXITCODE -ne 0) { throw "signtool failed" }
Export-Certificate -Cert $cert -FilePath (Join-Path $dist "AutoEqualizer-test.cer") | Out-Null
Copy-Item (Join-Path $PSScriptRoot "install-test.ps1") $dist -Force

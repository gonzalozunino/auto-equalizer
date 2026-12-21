# Installs the self-signed test package, to try the Store build before submitting it.
# Run from the folder with AutoEqualizer-test.msix and AutoEqualizer-test.cer, in an admin PowerShell:
#   powershell -ExecutionPolicy Bypass -File .\install-test.ps1
# Remove it afterwards from Settings > Apps, and the certificate with certlm.msc > Trusted People.
$ErrorActionPreference = "Stop"
Import-Certificate -FilePath (Join-Path $PSScriptRoot "AutoEqualizer-test.cer") -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
Add-AppxPackage -Path (Join-Path $PSScriptRoot "AutoEqualizer-test.msix")
Write-Host "Installed. Open AutoEqualizer from the Start menu."

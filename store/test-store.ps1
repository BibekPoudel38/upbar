# Installs the unpacked Store build (store\out\stage) for testing and starts it with its package identity.
#   & store\test-store.ps1          install and start
#   & store\test-store.ps1 -Remove  uninstall it and start the normal D:\claude_bar\Upbar.exe again
param([switch]$Remove)
$id = Get-Content (Join-Path $PSScriptRoot 'identity.json') -Raw | ConvertFrom-Json
Get-Process Upbar -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Get-AppxPackage -Name $id.Name | Remove-AppxPackage
if ($Remove) { Start-Process (Join-Path (Split-Path $PSScriptRoot -Parent) 'Upbar.exe'); Write-Host 'Test package removed'; return }
Add-AppxPackage -Register (Join-Path $PSScriptRoot 'out\stage\AppxManifest.xml')
$p = Get-AppxPackage -Name $id.Name
Write-Host "Installed $($p.PackageFullName)"
Start-Process "shell:AppsFolder\$($p.PackageFamilyName)!UpBar"

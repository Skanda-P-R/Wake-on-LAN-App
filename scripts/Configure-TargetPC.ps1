<#
.SYNOPSIS
    Audits and configures this Windows 10 PC (target PC) for reliable Wake-on-LAN,
    Network File Sharing (\\hostname), and Remote Desktop (RDP), and exports a
    JSON configuration file for the Windows 11 WakeDashboard app.

.PARAMETER AdapterName
    Optional network adapter name (defaults to the active physical Ethernet adapter).

.PARAMETER CheckOnly
    Run in read-only audit mode without modifying any system settings.

.PARAMETER OutputPath
    Path to write the exported device JSON config (defaults to ./windows-pc-config.json).
#>
[CmdletBinding()]
param(
    [string]$AdapterName,
    [switch]$CheckOnly,
    [string]$OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $PSScriptRoot "..\windows-pc-config.json"
}

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]$identity
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Convert-PrefixLengthToSubnetMask {
    param([int]$PrefixLength)
    $maskBytes = [byte[]]::new(4)
    for ($i = 0; $i -lt 4; $i++) {
        $bits = [Math]::Min(8, [Math]::Max(0, $PrefixLength - ($i * 8)))
        $maskBytes[$i] = if ($bits -eq 0) { 0 } else { [byte](256 - [Math]::Pow(2, 8 - $bits)) }
    }
    return ($maskBytes -join ".")
}

function Get-BroadcastAddress {
    param([string]$IpAddress, [string]$SubnetMask)
    $ipBytes = ([System.Net.IPAddress]::Parse($IpAddress)).GetAddressBytes()
    $maskBytes = ([System.Net.IPAddress]::Parse($SubnetMask)).GetAddressBytes()
    $bcastBytes = [byte[]]::new(4)
    for ($i = 0; $i -lt 4; $i++) {
        $bcastBytes[$i] = $ipBytes[$i] -bor ([byte](255 - $maskBytes[$i]))
    }
    return ([System.Net.IPAddress]::new($bcastBytes)).ToString()
}

$isAdmin = Test-IsAdmin
Write-Host "=== Windows 10 Target PC Wake-on-LAN & Services Setup ===" -ForegroundColor Cyan
Write-Host ("Mode: {0} | Admin: {1}" -f ($(if ($CheckOnly) { "Audit Only" } else { "Configure & Export" }), $isAdmin))

if (-not $CheckOnly -and -not $isAdmin) {
    Write-Warning "Not running as Administrator. Re-run in an elevated PowerShell to apply system/NIC changes, or pass -CheckOnly to audit."
}

# 1. Select active physical LAN adapter
$adapter = if ($AdapterName) {
    Get-NetAdapter -Name $AdapterName -ErrorAction Stop
} else {
    Get-NetAdapter | Where-Object {
        $_.Status -eq "Up" -and
        $_.HardwareInterface -eq $true -and
        $_.InterfaceDescription -notmatch "Tailscale|WireGuard|Virtual|Hyper-V|Loopback|Bluetooth|VPN"
    } | Sort-Object -Property LinkSpeed -Descending | Select-Object -First 1
}

if (-not $adapter) {
    throw "Could not find an active physical network adapter. Pass -AdapterName explicitly."
}

$ipInfo = Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" } |
    Select-Object -First 1

if (-not $ipInfo) {
    throw "Adapter '$($adapter.Name)' has no active IPv4 address."
}

$subnetMask = Convert-PrefixLengthToSubnetMask -PrefixLength $ipInfo.PrefixLength
$broadcastIp = Get-BroadcastAddress -IpAddress $ipInfo.IPAddress -SubnetMask $subnetMask
$hostname = $env:COMPUTERNAME

Write-Host "`n[Target Network Identity]" -ForegroundColor Yellow
Write-Host "  Hostname        : $hostname"
Write-Host "  Adapter         : $($adapter.Name) ($($adapter.InterfaceDescription))"
Write-Host "  MAC Address     : $($adapter.MacAddress)"
Write-Host "  IPv4 Address    : $($ipInfo.IPAddress)/$($ipInfo.PrefixLength) (Mask: $subnetMask)"
Write-Host "  Subnet Broadcast: $broadcastIp"

# 2. Check / Disable Fast Startup (HiberbootEnabled = 0)
Write-Host "`n[1/4] Windows Fast Startup (Hybrid Shutdown)" -ForegroundColor Yellow
$powerRegPath = "HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power"
$hiberboot = (Get-ItemProperty -Path $powerRegPath -Name "HiberbootEnabled" -ErrorAction SilentlyContinue).HiberbootEnabled
if ($hiberboot -eq 0) {
    Write-Host "  OK: Fast Startup is already disabled (HiberbootEnabled = 0)." -ForegroundColor Green
} else {
    Write-Host "  WARN: Fast Startup is enabled (HiberbootEnabled = $hiberboot). This frequently breaks Wake-on-LAN." -ForegroundColor Red
    if (-not $CheckOnly -and $isAdmin) {
        Set-ItemProperty -Path $powerRegPath -Name "HiberbootEnabled" -Value 0
        Write-Host "  FIXED: Disabled Fast Startup (HiberbootEnabled = 0)." -ForegroundColor Green
    }
}

# 3. Check / Configure NIC Advanced WoL & Power-Saving Properties
Write-Host "`n[2/4] Network Adapter WoL & Power-Saving Properties" -ForegroundColor Yellow
$desiredProps = @(
    @{ Keyword = "*WakeOnMagicPacket"; Desired = 1; Label = "Wake on Magic Packet (Enable)" },
    @{ Keyword = "S5WakeOnLan";        Desired = 1; Label = "Shutdown Wake-On-LAN (Enable)" },
    @{ Keyword = "*EEE";               Desired = 0; Label = "Energy-Efficient Ethernet (Disable)" },
    @{ Keyword = "EnableGreenEthernet";Desired = 0; Label = "Green Ethernet (Disable)" },
    @{ Keyword = "PowerSavingMode";    Desired = 0; Label = "Power Saving Mode (Disable)" }
)

$advProps = Get-NetAdapterAdvancedProperty -Name $adapter.Name -ErrorAction SilentlyContinue
foreach ($rule in $desiredProps) {
    $prop = $advProps | Where-Object { $_.RegistryKeyword -eq $rule.Keyword } | Select-Object -First 1
    if (-not $prop) { continue }

    $currentVal = [int]($prop.RegistryValue | Select-Object -First 1)
    if ($currentVal -eq $rule.Desired) {
        Write-Host "  OK: $($prop.DisplayName) = $($prop.DisplayValue)" -ForegroundColor Green
    } else {
        Write-Host "  WARN: $($prop.DisplayName) is '$($prop.DisplayValue)' (recommended: $($rule.Label))" -ForegroundColor Red
        if (-not $CheckOnly -and $isAdmin) {
            try {
                Set-NetAdapterAdvancedProperty -Name $adapter.Name -RegistryKeyword $rule.Keyword -RegistryValue $rule.Desired -NoRestart
                Write-Host "  FIXED: Updated $($prop.DisplayName) -> $($rule.Desired)." -ForegroundColor Green
            } catch {
                Write-Warning "  Failed to update $($prop.DisplayName): $_"
            }
        }
    }
}

# Ensure Windows Power Management allows NIC to wake PC
if (-not $CheckOnly -and $isAdmin) {
    try {
        & powercfg /deviceenablewake "$($adapter.InterfaceDescription)" 2>$null | Out-Null
        Write-Host "  OK: Ensured device wake permission via powercfg." -ForegroundColor Green
    } catch {
        Write-Warning "  Could not run powercfg /deviceenablewake: $_"
    }

    # Restart adapter once if changes were made so driver applies them cleanly
    try {
        Restart-NetAdapter -Name $adapter.Name -Confirm:$false
        Start-Sleep -Seconds 2
    } catch {
        Write-Warning "  Could not restart adapter automatically: $_"
    }
} else {
    $wakeArmed = (& powercfg /devicequery wake_armed) -join "; "
    Write-Host "  Wake-armed devices: $wakeArmed"
}

# 4. Check Network Profile, SMB File Sharing (\\hostname), and RDP
Write-Host "`n[3/4] Network Profile, File Sharing (SMB), and Remote Desktop (RDP)" -ForegroundColor Yellow
$netProfile = Get-NetConnectionProfile -InterfaceIndex $adapter.ifIndex -ErrorAction SilentlyContinue
if ($netProfile) {
    if ($netProfile.NetworkCategory -eq "Private") {
        Write-Host "  OK: Network profile is Private." -ForegroundColor Green
    } else {
        Write-Host "  WARN: Network profile is '$($netProfile.NetworkCategory)' (SMB/RDP firewall rules require Private)." -ForegroundColor Red
        if (-not $CheckOnly -and $isAdmin) {
            Set-NetConnectionProfile -InterfaceIndex $adapter.ifIndex -NetworkCategory Private
            Write-Host "  FIXED: Switched network profile to Private." -ForegroundColor Green
        }
    }
}

$rdpRegPath = "HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server"
$denyRdp = (Get-ItemProperty -Path $rdpRegPath -Name "fDenyTSConnections" -ErrorAction SilentlyContinue).fDenyTSConnections
if ($denyRdp -eq 0) {
    Write-Host "  OK: Remote Desktop (RDP) is enabled." -ForegroundColor Green
} else {
    Write-Host "  WARN: Remote Desktop is disabled (fDenyTSConnections = $denyRdp)." -ForegroundColor Red
    if (-not $CheckOnly -and $isAdmin) {
        Set-ItemProperty -Path $rdpRegPath -Name "fDenyTSConnections" -Value 0
        Write-Host "  FIXED: Enabled Remote Desktop." -ForegroundColor Green
    }
}

if (-not $CheckOnly -and $isAdmin) {
    Enable-NetFirewallRule -DisplayGroup "File and Printer Sharing" -ErrorAction SilentlyContinue
    Enable-NetFirewallRule -DisplayGroup "Remote Desktop" -ErrorAction SilentlyContinue
    Write-Host "  OK: Ensured File & Printer Sharing and Remote Desktop firewall rules are enabled." -ForegroundColor Green
}

# 5. Export JSON Config for Windows 11 Dashboard
Write-Host "`n[4/4] Export Config for Windows 11 Dashboard" -ForegroundColor Yellow
$exportObj = [ordered]@{
    name             = $hostname
    hostname         = $hostname.ToLowerInvariant()
    macAddress       = $adapter.MacAddress
    lastKnownIp      = $ipInfo.IPAddress
    subnetMask       = $subnetMask
    broadcastAddress = $broadcastIp
    smbPort          = 445
    rdpPort          = 3389
}

$resolvedOut = [System.IO.Path]::GetFullPath($OutputPath)
$exportObj | ConvertTo-Json -Depth 3 | Set-Content -Path $resolvedOut -Encoding UTF8
Write-Host "  Exported: $resolvedOut" -ForegroundColor Green
Write-Host "`nDone! Remember to also verify BIOS/UEFI has 'Wake on PCI-E / Wake on LAN' enabled and 'ErP Ready' disabled." -ForegroundColor Cyan

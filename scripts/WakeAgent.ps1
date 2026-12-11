<#
.SYNOPSIS
    Lightweight, HMAC-SHA256 authenticated TCP listener for remote shutdown requests
    from the WakeDashboard app on the local Private subnet.
    Runs as a Scheduled Task under NT AUTHORITY\SYSTEM (installed by Configure-TargetPC.ps1).
#>
[CmdletBinding()]
param(
    [string]$ConfigPath = (Join-Path $env:ProgramData "WakeDashboardAgent\agent-config.json")
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not (Test-Path $ConfigPath)) {
    throw "Agent config not found at $ConfigPath"
}

$config = Get-Content -Path $ConfigPath -Raw | ConvertFrom-Json
$port = if ($config.port) { [int]$config.port } else { 9876 }
$secretToken = [string]$config.token
if ([string]::IsNullOrWhiteSpace($secretToken)) {
    throw "Agent shutdown token is empty in $ConfigPath"
}

$hmacKeyBytes = [System.Text.Encoding]::UTF8.GetBytes($secretToken.Trim())
$recentNonces = [System.Collections.Generic.Dictionary[string, int64]]::new()

function Test-HmacSignature {
    param(
        [string]$Action,
        [bool]$Force,
        [int64]$Timestamp,
        [string]$Nonce,
        [string]$Signature
    )

    if ($Action -ne "shutdown" -or [string]::IsNullOrWhiteSpace($Nonce) -or [string]::IsNullOrWhiteSpace($Signature)) {
        return $false
    }

    $nowUnix = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    if ([Math]::Abs($nowUnix - $Timestamp) -gt 60) {
        return $false
    }

    # Prune expired nonces and reject replays within the 60s window
    $expiredKeys = @($recentNonces.Keys | Where-Object { ($nowUnix - $recentNonces[$_]) -gt 120 })
    foreach ($k in $expiredKeys) {
        $null = $recentNonces.Remove($k)
    }
    if ($recentNonces.ContainsKey($Nonce)) {
        return $false
    }

    $forceFlag = if ($Force) { "1" } else { "0" }
    $canonical = "$Action`:$forceFlag`:$Timestamp`:$Nonce"
    $msgBytes = [System.Text.Encoding]::UTF8.GetBytes($canonical)

    $hmac = [System.Security.Cryptography.HMACSHA256]::new($hmacKeyBytes)
    try {
        $computedBytes = $hmac.ComputeHash($msgBytes)
        $computedHex = ([BitConverter]::ToString($computedBytes) -replace "-", "").ToLowerInvariant()
    } finally {
        $hmac.Dispose()
    }

    if ($computedHex.Length -ne $Signature.Length) {
        return $false
    }

    # Constant-time comparison
    $sigLower = $Signature.ToLowerInvariant()
    $diff = 0
    for ($i = 0; $i -lt $computedHex.Length; $i++) {
        $diff = $diff -bor ([int][char]$computedHex[$i] -bxor [int][char]$sigLower[$i])
    }

    if ($diff -eq 0) {
        $recentNonces[$Nonce] = $nowUnix
        return $true
    }
    return $false
}

function Send-JsonResponse {
    param(
        [System.IO.StreamWriter]$Writer,
        [bool]$Ok,
        [string]$Message
    )
    $resp = ([ordered]@{ ok = $Ok; message = $Message } | ConvertTo-Json -Compress)
    $Writer.WriteLine($resp)
    $Writer.Flush()
}

$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Any, $port)
$listener.Start()

try {
    while ($true) {
        $client = $listener.AcceptTcpClient()
        try {
            $client.ReceiveTimeout = 4000
            $client.SendTimeout = 4000
            $stream = $client.GetStream()
            $reader = [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::UTF8, $false, 1024, $true)
            $writer = [System.IO.StreamWriter]::new($stream, [System.Text.UTF8Encoding]::new($false), 1024, $true)

            $line = $reader.ReadLine()
            if ([string]::IsNullOrWhiteSpace($line)) {
                Send-JsonResponse -Writer $writer -Ok $false -Message "Empty request."
                continue
            }

            $payload = $line | ConvertFrom-Json
            $forceFlag = [bool]$payload.force
            $isValid = Test-HmacSignature `
                -Action ([string]$payload.action) `
                -Force $forceFlag `
                -Timestamp ([int64]$payload.timestamp) `
                -Nonce ([string]$payload.nonce) `
                -Signature ([string]$payload.signature)

            if (-not $isValid) {
                Send-JsonResponse -Writer $writer -Ok $false -Message "Unauthorized or expired shutdown request."
                continue
            }

            Send-JsonResponse -Writer $writer -Ok $true -Message "Shutdown initiated (3s)."
            $args = if ($forceFlag) { "/s /t 3 /f /c `"Shutdown requested by WakeDashboard`"" } else { "/s /t 3 /c `"Shutdown requested by WakeDashboard`"" }
            Start-Process -FilePath "$env:SystemRoot\System32\shutdown.exe" -ArgumentList $args -WindowStyle Hidden
        } catch {
            # Ignore malformed client connections and keep listening
        } finally {
            $client.Dispose()
        }
    }
} finally {
    $listener.Stop()
}

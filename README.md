# Wake-on-LAN Dashboard

A native Windows 11 desktop dashboard to wake your Windows 10 PC (`windows-pc`) over the local network, automatically retry until online, confirm service readiness, provide one-click **Open Network Files (`\\windows-pc`)** and **Remote Connection** actions, and remotely **Shutdown PC** cleanly without logging in via RDP.

## Why `.bat` Wake-on-LAN Scripts Fail Intermittently (and How This App Fixes It)

1. **Multi-Interface Routing (`255.255.255.255` goes out the wrong adapter):** VPNs (e.g., Tailscale), WSL, Hyper-V, or secondary adapters can intercept limited broadcasts. `WakeDashboard` binds a UDP socket explicitly to **every active physical IPv4 interface** on the Windows 11 PC and transmits Magic Packets to **both** the directed subnet broadcast (e.g., `192.168.1.255`) and `255.255.255.255`, on **both UDP port 9 and port 7**.
2. **ARP Cache Expiration:** When the target PC is off for more than a few minutes, routers and Windows drop its ARP entry. Sending Layer-2 Magic Packets via directed subnet broadcast avoids relying on stale unicast ARP entries.
3. **Windows 10 NIC Power-Saving & Fast Startup:** Realtek/Intel NIC settings like *Energy-Efficient Ethernet*, *Green Ethernet*, *Power Saving Mode*, and Windows *Fast Startup* frequently cut standby link power. Use [`scripts/Configure-TargetPC.ps1`](scripts/Configure-TargetPC.ps1) once on the Windows 10 PC to fix them automatically.
4. **Boot Readiness Verification:** File Sharing (`\\windows-pc`, TCP 445) and Remote Desktop (`mstsc`, TCP 3389) start several seconds after ICMP ping responds. The dashboard waits for both network ping and OS service reachability before showing **Turned On**.

---

## Setup Guide

### Step 1: One-Time Setup on the Windows 10 Target PC (`windows-pc`)

1. **BIOS / UEFI check (one time):**
   - Enable **Wake on LAN** / **Power On By PCI-E** (or **Resume by PCI-E Device**).
   - Disable **ErP Ready** / **Deep Sleep** if present (ErP cuts standby power to the Ethernet port when shut down).
2. **Run the target configuration script as Administrator:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\Configure-TargetPC.ps1
   ```
   This disables Fast Startup, configures NIC Wake-on-LAN & disables power-saving flags that drop Magic Packets, verifies Private network profile + SMB/RDP firewall rules, installs the HMAC-authenticated `WakeDashboardShutdownAgent` Scheduled Task (`scripts/WakeAgent.ps1`, TCP port `9876`, Private LocalSubnet only), and exports `windows-pc-config.json`.

### Step 2: Install & Run on the Windows 11 PC

1. Copy `WakeDashboard.exe` (built via `installer/build-installer.ps1`) and optionally `windows-pc-config.json` to your Windows 11 PC.
2. Launch `WakeDashboard.exe`.
3. Open **Settings** -> **Import Config** (or enter `windows-pc` and your target PC's MAC address, e.g., `AA-BB-CC-DD-EE-FF`, and subnet mask `255.255.255.0`).
4. Click **Turn On PC** whenever you want to wake `windows-pc`. Once booted, click:
   - **Open Network Files (`\\windows-pc`)** -> opens Windows File Explorer directly to `\\windows-pc`.
   - **Remote Connection** -> launches Windows Remote Desktop (`mstsc.exe`) to `windows-pc`.
   - **Shutdown PC** -> prompts for confirmation and sends a signed shutdown command to `windows-pc`.

---

## Building from Source

Requires **.NET 8 SDK** (`win-x64`):

```powershell
# Run unit tests
dotnet test

# Publish standalone single-file executable for Windows 11
powershell -ExecutionPolicy Bypass -File .\installer\build-installer.ps1
```

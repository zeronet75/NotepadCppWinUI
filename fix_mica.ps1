# fix_mica.ps1 — Restaura el renderizado Mica de Notepad C++ (WinUI 3)
#
# En esta máquina el backdrop Mica a veces queda en estado sólido (#202020)
# tras arrancar o tras instalar/desinstalar paquetes. No es un fallo de la
# app (SystemBackdrop = MicaBackdrop está correctamente asignado y DWM lo
# reporta), sino de la caché de composición del shell. El truco verificado:
# alternar el tema del sistema a claro y de vuelta a oscuro y reactivar la
# ventana. Esto fuerza a DWM a re-evaluar el backdrop.
#
# Uso:  pwsh -File fix_mica.ps1          (arregla NotepadCppWinUI en marcha)
#       pwsh -File fix_mica.ps1 -Launch (lanza la app y luego la arregla)

param([switch]$Launch)

$ErrorActionPreference = 'Continue'
$pers = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'

if ($Launch -or -not (Get-Process NotepadCppWinUI -ErrorAction SilentlyContinue)) {
    $pkg = Get-AppxPackage -Name NotepadCppWinUI -ErrorAction SilentlyContinue
    if ($pkg) { Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App" }
    Start-Sleep -Seconds 4
}

$p = Get-Process NotepadCppWinUI -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO_PROCESS'; exit 1 }
$h = $p.MainWindowHandle
for ($i = 0; $i -lt 40 -and $h -eq 0; $i++) { Start-Sleep -Milliseconds 250; $p.Refresh(); $h = $p.MainWindowHandle }
if ($h -eq 0) { Write-Output 'NO_HANDLE'; exit 1 }

# Toggle de tema (ida y vuelta) — fuerza la re-evaluación de Mica en DWM.
Set-ItemProperty $pers -Name AppsUseLightTheme -Value 1
Set-ItemProperty $pers -Name SystemUsesLightTheme -Value 1
Start-Sleep -Milliseconds 1500
Set-ItemProperty $pers -Name AppsUseLightTheme -Value 0
Set-ItemProperty $pers -Name SystemUsesLightTheme -Value 0
Start-Sleep -Milliseconds 2000

# Reactivación robusta de la ventana (AttachThreadInput para ganar foco real).
Add-Type -Namespace FixMica -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
[DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int ht, uint f);
'@

$fg = [FixMica.U]::GetForegroundWindow()
[uint32]$fgp = 0; $fgt = [FixMica.U]::GetWindowThreadProcessId($fg, [ref]$fgp)
[uint32]$tp = 0;  $tt = [FixMica.U]::GetWindowThreadProcessId($h, [ref]$tp)
$cur = [FixMica.U]::GetCurrentThreadId()
[FixMica.U]::AttachThreadInput($cur, $fgt, $true) | Out-Null
[FixMica.U]::AttachThreadInput($cur, $tt, $true) | Out-Null
[FixMica.U]::SetForegroundWindow($h) | Out-Null
[FixMica.U]::SetActiveWindow($h) | Out-Null
[FixMica.U]::SetFocus($h) | Out-Null
[FixMica.U]::AttachThreadInput($cur, $tt, $false) | Out-Null
[FixMica.U]::AttachThreadInput($cur, $fgt, $false) | Out-Null
Start-Sleep -Seconds 2

# Verificación por píxeles: Mica teñido = valores no grises (R!=G!=B ~ 29/34/26);
# sólido roto = exactamente 32,32,32.
Add-Type -AssemblyName System.Drawing
$rc = [FixMica.U]::SetWindowPos($h, [IntPtr]::Zero, 100, 100, 1120, 740, 0x0040)
Start-Sleep -Milliseconds 1500
$bmp = New-Object System.Drawing.Bitmap 1120, 740
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen(100, 100, 0, 0, $bmp.Size); $g.Dispose()
$c = $bmp.GetPixel(500, 120)
$bmp.Dispose()
if ($c.R -ne $c.G -or $c.G -ne $c.B) {
    Write-Output ('MICA_OK  pixel=' + "$($c.R),$($c.G),$($c.B)")
} else {
    Write-Output ('MICA_SOLID pixel=' + "$($c.R),$($c.G),$($c.B)" + ' — reintentar o reiniciar sesión/Explorer')
}

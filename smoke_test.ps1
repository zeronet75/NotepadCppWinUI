# smoke_test.ps1 — Pruebas de humo de Notepad C++ (WinUI 3) por UIAutomation.
# Uso:  pwsh -File smoke_test.ps1            (lanza la app si no está abierta)
#       pwsh -File smoke_test.ps1 -NoLaunch  (usa la instancia en marcha)
# Sale con código 1 si alguna comprobación falla.

param([switch]$NoLaunch)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public class SmokeWin {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("user32.dll")] public static extern void keybd_event(byte b, byte s, uint f, UIntPtr e);
  public static List<IntPtr> Find(uint pid, string prefix) {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p != pid) return true;
      if (!IsWindowVisible(h)) return true;
      var sb = new StringBuilder(512); GetWindowText(h, sb, 512);
      if (sb.ToString().StartsWith(prefix)) list.Add(h);
      return true;
    }, IntPtr.Zero);
    return list;
  }
}
'@

$script:pass = 0
$script:fail = 0
function Check([string]$name, [bool]$ok) {
    if ($ok) { $script:pass++; Write-Output "PASS $name" }
    else { $script:fail++; Write-Output "FAIL $name" }
}

function Get-AppProcess {
    return Get-Process NotepadCppWinUI -ErrorAction SilentlyContinue | Select-Object -First 1
}

$p = Get-AppProcess
if (-not $p -and -not $NoLaunch) {
    $pkg = Get-AppxPackage -Name NotepadCppWinUI -ErrorAction SilentlyContinue
    if (-not $pkg) { 'FAIL app no instalada'; exit 1 }
    Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
    Start-Sleep -Seconds 6
    $p = Get-AppProcess
}
if (-not $p) { 'FAIL app no está en ejecución'; exit 1 }
for ($i = 0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) {
    Start-Sleep -Milliseconds 250
    $p.Refresh()
}
$h = $p.MainWindowHandle
if ($h -eq 0) { 'FAIL ventana principal no disponible'; exit 1 }

function Force-Foreground {
    $fg = [SmokeWin]::GetForegroundWindow()
    [uint32]$fgp = 0
    $fgt = [SmokeWin]::GetWindowThreadProcessId($fg, [ref]$fgp)
    [uint32]$tp = 0
    $tt = [SmokeWin]::GetWindowThreadProcessId($h, [ref]$tp)
    $cur = [SmokeWin]::GetCurrentThreadId()
    [SmokeWin]::AttachThreadInput($cur, $fgt, $true) | Out-Null
    [SmokeWin]::AttachThreadInput($cur, $tt, $true) | Out-Null
    [SmokeWin]::SetForegroundWindow($h) | Out-Null
    [SmokeWin]::SetActiveWindow($h) | Out-Null
    [SmokeWin]::SetFocus($h) | Out-Null
    [SmokeWin]::AttachThreadInput($cur, $tt, $false) | Out-Null
    [SmokeWin]::AttachThreadInput($cur, $fgt, $false) | Out-Null
}
Force-Foreground
Start-Sleep -Milliseconds 500

$root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
function Cond-Id($id) {
    return New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
}
function Cond-Type($type) {
    return New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
}
function Find-Id($id) {
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (Cond-Id $id))
}
function Find-NameType($name, $type) {
    $c1 = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.AndCondition($c1, (Cond-Type $type))))
}
function Invoke-Id($id) {
    $e = Find-Id $id
    if (-not $e) { return $false }
    $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 600
    return $true
}
function Open-Menu($name) {
    $m = Find-NameType $name ([System.Windows.Automation.ControlType]::MenuItem)
    if (-not $m) { return $false }
    $m.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 500
    return $true
}
function Close-Menu($name) {
    $m = Find-NameType $name ([System.Windows.Automation.ControlType]::MenuItem)
    if ($m) { try { $m.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { } }
}
function Paste-Text($text) {
    $ed = Find-Id 'Editor'
    if (-not $ed) { return $false }
    $ed.SetFocus()
    Start-Sleep -Milliseconds 250
    Set-Clipboard -Value $text
    Start-Sleep -Milliseconds 150
    [SmokeWin]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [SmokeWin]::keybd_event(0x56, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 100
    [SmokeWin]::keybd_event(0x56, 0, 2, [UIntPtr]::Zero)
    [SmokeWin]::keybd_event(0x11, 0, 2, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    return $true
}
function Close-Dialogs {
    for ($i = 0; $i -lt 4; $i++) {
        $btn = Find-NameType 'Descartar' ([System.Windows.Automation.ControlType]::Button)
        if (-not $btn) { return }
        $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 700
    }
}

# 1. Editor presente
$ed = Find-Id 'Editor'
Check 'editor presente' ($null -ne $ed)

# 2. Nueva pestaña temporal
$tabsBefore = ($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (Cond-Type ([System.Windows.Automation.ControlType]::TabItem)))).Count
$add = Find-NameType 'Add New Tab' ([System.Windows.Automation.ControlType]::Button)
if ($add) { $add.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Milliseconds 900
$tabsAfter = ($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (Cond-Type ([System.Windows.Automation.ControlType]::TabItem)))).Count
Check 'nueva pestaña' ($tabsAfter -gt $tabsBefore)

# 3. Pegar texto multilínea y comprobar Ln/Col
$ed = Find-Id 'Editor'
$tp = $ed.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern)
$tp.DocumentRange.Select()
Paste-Text "smoke uno`r`ndos`r`ntres" | Out-Null
$status = Find-Id 'StatusLine'
$text = $tp.DocumentRange.GetText(-1)
Check 'pegar texto' ($text -like '*smoke uno*')
Check 'estado Ln 3' ($status.Current.Name -like 'Ln 3,*')

# 4. Buscar "dos"
$open = Open-Menu 'Editar'
$findOk = Invoke-Id 'FindMenuItem'
$findBox = Find-NameType 'Buscar' ([System.Windows.Automation.ControlType]::Edit)
if ($findBox) {
    $vp = $findBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $vp.SetValue('dos')
}
$next = Find-NameType 'Buscar siguiente' ([System.Windows.Automation.ControlType]::Button)
if ($next) { $next.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Milliseconds 600
Check 'buscar siguiente' ($status.Current.Name -like 'Ln 2,*')
$close = Find-NameType 'Cerrar' ([System.Windows.Automation.ControlType]::Button)
if ($close) { $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Milliseconds 400

# 5. Menú Archivo: Configurar página e Imprimir presentes
Open-Menu 'Archivo' | Out-Null
Check 'menú imprimir' ($null -ne (Find-Id 'PrintMenuItem'))
Check 'menú configurar página' ($null -ne (Find-Id 'PageSetupMenuItem'))
Close-Menu 'Archivo'
Start-Sleep -Milliseconds 300

# 6. Diálogo Configurar página
Open-Menu 'Archivo' | Out-Null
Invoke-Id 'PageSetupMenuItem' | Out-Null
Start-Sleep -Milliseconds 600
$paperCombo = Find-NameType 'Tamaño de papel' ([System.Windows.Automation.ControlType]::ComboBox)
Check 'diálogo configurar página' ($null -ne $paperCombo)
$cancel = Find-Id 'CloseButton'
if ($cancel) { $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Milliseconds 500

# 7. Ventana de Configuración
$settingsButton = Find-Id 'SettingsButton'
if ($settingsButton) { $settingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Seconds 2
$settingsWindows = [SmokeWin]::Find([uint32]$p.Id, 'Configuraci')
Check 'ventana configuración' ($settingsWindows.Count -eq 1)
if ($settingsWindows.Count -gt 0) {
    $swin = [System.Windows.Automation.AutomationElement]::FromHandle($settingsWindows[0])
    $btns = $swin.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (Cond-Type ([System.Windows.Automation.ControlType]::Button)))
    foreach ($b in $btns) {
        if ($b.Current.Name -eq 'Cancelar') {
            $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            break
        }
    }
}
Start-Sleep -Milliseconds 600

# 8. Manual de uso en Ayuda
Open-Menu 'Ayuda' | Out-Null
Check 'menú manual' ($null -ne (Find-Id 'ManualMenuItem'))
Close-Menu 'Ayuda'
Start-Sleep -Milliseconds 300

# 9. Acerca de
Open-Menu 'Ayuda' | Out-Null
Invoke-Id 'AboutMenuItem' | Out-Null
Start-Sleep -Milliseconds 700
# 9. Acerca de (continuación)
$aboutText = $null
$texts = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (Cond-Type ([System.Windows.Automation.ControlType]::Text)))
foreach ($t in $texts) {
    if ($t.Current.Name -like 'Notepad C++ (WinUI 3)*') { $aboutText = $t.Current.Name }
}
Check 'diálogo acerca de' ($null -ne $aboutText)
$close = Find-NameType 'Cerrar' ([System.Windows.Automation.ControlType]::Button)
if ($close) { $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Milliseconds 400

# 9. Cerrar la pestaña temporal
Force-Foreground
$closeTab = Find-NameType 'Close Tab' ([System.Windows.Automation.ControlType]::Button)
if ($closeTab) { $closeTab.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Start-Sleep -Milliseconds 900
Close-Dialogs
Start-Sleep -Milliseconds 500

$total = $script:pass + $script:fail
Write-Output "SMOKE_TOTAL PASS=$($script:pass) FAIL=$($script:fail) TOTAL=$total"
if ($script:fail -gt 0) { exit 1 }
exit 0

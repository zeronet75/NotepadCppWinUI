# Notepad C++ · WinUI 3

<p align="center">
  <img src="docs/screenshot.png" alt="Notepad C++ en Windows 11" width="900">
</p>

**Notepad C++** es un editor de texto moderno para **Windows 11**, con pestañas, formato enriquecido, búsqueda, impresión, vista previa de Markdown y herramientas de escritura asistidas por un modelo local de **LM Studio**. Interfaz **WinUI 3** con Mica, tema claro/oscuro y soporte completo de teclado.

[![Última versión](https://img.shields.io/github/v/release/zeronet75/NotepadCppWinUI?label=descargar&style=flat-square)](https://github.com/zeronet75/NotepadCppWinUI/releases/latest)
![Windows 11](https://img.shields.io/badge/Windows-11-0078D4?style=flat-square)
![WinUI 3](https://img.shields.io/badge/WinUI-3-512BD4?style=flat-square)

---

## Descargas

En la página de [**Releases**](https://github.com/zeronet75/NotepadCppWinUI/releases/latest) hay dos formatos:

| Formato | Archivo | Cuándo usarlo |
|---|---|---|
| **Instalador** | `NotepadCppWinUI-Setup-1.0.0.5.zip` | Instalación normal con menú Inicio y actualizaciones MSIX. |
| **Portable** | `NotepadCppWinUI-Portable-1.0.0.5.zip` | Sin instalar nada: descomprimir y ejecutar. |

### Instalador (MSIX)

1. Descarga y extrae `NotepadCppWinUI-Setup-1.0.0.5.zip`.
2. Ejecuta **`Instalar.cmd`** y acepta la elevación de administrador.
3. El instalador confía en el certificado incluido (`OpenCode.cer`), instala la aplicación y crea un **acceso directo en el escritorio**.
4. Al terminar, Notepad C++ se abre automáticamente.

> El certificado es **autofirmado** (proyecto sin certificado comercial). Windows puede mostrar SmartScreen o "aplicación desconocida"; es esperado. Si el ZIP viene bloqueado, abre sus propiedades y marca **Desbloquear**.

### Portable

1. Descarga y extrae `NotepadCppWinUI-Portable-1.0.0.5.zip`.
2. Ejecuta **`NotepadCppWinUI.exe`**.

Los ajustes, la sesión y los recientes se guardan en la carpeta **`Data`** junto al EXE. No requiere instalación ni administrador.

> La versión portable usa un fondo sólido en lugar de Mica (Windows reserva Mica para aplicaciones empaquetadas). El ejecutable no está firmado, así que SmartScreen puede pedir confirmación la primera vez.

---

## Características

- **Pestañas** con restauración de sesión, nombre, estado modificado y cierre seguro.
- **Editor RichEdit** con negrita, cursiva, tachado, títulos, listas, sangrías, tablas RTF e imágenes PNG/JPEG.
- **Fuente y tamaño por pestaña** (8–48 pt) con zoom (botones A−/A+, Ctrl+rueda, Ctrl+0) y porcentaje en la barra de estado.
- **Buscar y reemplazar** con mayúsculas, palabra completa, buscar siguiente/anterior (F3 / Mayús+F3) e ir a línea.
- **Menú Archivo completo**: nueva ventana, pestaña Markdown, recientes, guardar todo, configurar página, imprimir y cerrar.
- **Impresión** con vista previa, papel A4/Carta/Legal/Oficio, orientación y márgenes en cm.
- **Markdown**: vista con formato y vista de sintaxis.
- **Herramientas de escritura (LM Studio)**: reescribir, resumir, corregir, hacer más formal y traducir al inglés, usando un servidor local.
- **Tema claro, oscuro o del sistema** con **Mica** en la versión instalada.
- **Icono propio** de editor de texto en el ejecutable, la ventana, la barra de tareas y los mosaicos del paquete.
- **Manual de uso** HTML incluido (`Ayuda → Manual de uso` o **F1**), con ejemplos y todos los menús.
- **Privacidad**: sin telemetría ni nube; la única conexión es a tu LM Studio local.

## Atajos principales

| Atajo | Acción |
|---|---|
| `Ctrl+N` / `Ctrl+Mayús+N` | Nueva pestaña / nueva ventana |
| `Ctrl+O` / `Ctrl+S` / `Ctrl+Mayús+S` | Abrir / Guardar / Guardar como |
| `Ctrl+Alt+S` | Guardar todo |
| `Ctrl+W` / `Ctrl+Mayús+W` | Cerrar pestaña / ventana |
| `Ctrl+B` / `Ctrl+I` / `Ctrl+Mayús+X` | Negrita / Cursiva / Tachado |
| `Ctrl+A` | Seleccionar todo |
| `Ctrl+F` / `F3` / `Mayús+F3` | Buscar / siguiente / anterior |
| `Ctrl+G` | Ir a línea |
| `F5` | Insertar fecha y hora |
| `Ctrl+P` | Imprimir |
| `Ctrl+0` | Zoom al 100% |
| `Ctrl` + rueda o teclado numérico `+`/`−` | Acercar / alejar |
| `F1` | Manual de uso |

## LM Studio (opcional)

Las herramientas de escritura funcionan con un modelo **local**, sin enviar texto a Internet:

1. Abre LM Studio y carga un modelo.
2. En LM Studio: pestaña **Developer → Start Server** (puerto `1234`).
3. En Notepad C++: `Herramientas → Configuración → Herramientas de escritura`, revisa el endpoint `http://localhost:1234` y el modelo.
4. Selecciona texto y usa `Herramientas → Herramientas de escritura…`.

Si el servidor no está activo, la app muestra un error de conexión y el resto del editor sigue funcionando.

## Compilar desde el código

Requisitos:

- Windows 11 x64.
- [.NET 10 SDK](https://dotnet.microsoft.com/download).
- Windows App SDK 2.7 (se restaura vía NuGet).
- Windows SDK / Build Tools (para `signtool` y el empaquetado MSIX).

```powershell
git clone https://github.com/zeronet75/NotepadCppWinUI.git
cd NotepadCppWinUI
pwsh -File deploy.ps1
```

`deploy.ps1` compila, genera un certificado autofirmado si no existe, firma el MSIX, lo instala y abre la app. La contraseña del PFX se guarda en `.pfx-password` (ignorado por git) o se puede pasar con `NOTEPADCPP_PFX_PASSWORD`.

Pruebas de humo (requiere la app instalada):

```powershell
pwsh -File smoke_test.ps1
```

### Versión portable desde el código

```powershell
dotnet publish NotepadCppWinUI.csproj -c Release -p:Platform=x64 `
  -p:RuntimeIdentifier=win-x64 -p:WindowsPackageType=None `
  -p:WindowsAppSDKSelfContained=true -p:SelfContained=true `
  -p:GenerateAppxPackageOnBuild=false -o dist\portable
```

## Estructura del proyecto

```
NotepadCppWinUI/
├─ App.xaml / App.xaml.cs          # Aplicación
├─ MainWindow.xaml / .cs           # Ventana principal, editor y lógica
├─ SettingsWindow.xaml / .cs       # Ventana de Configuración
├─ AppEnvironment.cs               # Almacenamiento empaquetado/portable
├─ Manual.html                     # Manual de uso completo
├─ Assets/                         # Iconos
├─ Package.appxmanifest            # Manifiesto MSIX
├─ deploy.ps1                      # Compilar + firmar + instalar
├─ smoke_test.ps1                  # Pruebas UIAutomation
└─ docs/screenshot.png             # Captura para el README
```

## Notas y limitaciones

- **Impresión**: se imprime el texto del documento; tablas e imágenes RTF no se incluyen en la hoja.
- **Mica**: disponible en la versión instalada (MSIX). La portable usa fondo sólido.
- **Certificado**: autofirmado; para distribución pública conviene un certificado de firma de código comercial.
- **Datos**: ajustes/sesión en `%LOCALAPPDATA%\Packages\NotepadCppWinUI_…` (instalada) o `Data\` (portable).
- **Sin telemetría**. La app no recopila ni envía información.

## Créditos

Creado con **WinUI 3 / Windows App SDK** y **.NET 10**. Inspirado en el clásico Notepad de Windows, con pestañas y herramientas modernas.

Versión **1.0.0.5** · 30/11/2026

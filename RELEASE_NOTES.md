# Notepad C++ 1.0.0.5 — Notas de la versión

Editor de texto WinUI 3 para Windows 11, con pestañas, formato RTF, impresión, Markdown y herramientas de escritura con LM Studio.

## Novedades de esta versión

- **Icono propio** de editor de texto (libreta y lápiz) aplicado al ejecutable, a la ventana, a la barra de tareas y a los logos del paquete MSIX (incluido el mosaico ancho).
- **Acceso directo en el escritorio**: el instalador crea automáticamente "Notepad C++" en el escritorio de Windows.

## Descargas

- **Instalador** — `NotepadCppWinUI-Setup-1.0.0.5.zip`
  - Extrae y ejecuta `Instalar.cmd` (administrador).
  - Instala el certificado autofirmado, el paquete MSIX y crea el acceso directo.
- **Portable** — `NotepadCppWinUI-Portable-1.0.0.5.zip`
  - Extrae y ejecuta `NotepadCppWinUI.exe`. Guarda los datos en `Data\`.

## Contenido

- Interfaz WinUI 3 con Mica y temas claro/oscuro/sistema.
- Pestañas con restauración de sesión, fuentes y tamaños por pestaña.
- Formato RTF: negrita, cursiva, tachado, títulos, listas, sangrías, tablas e imágenes.
- Búsqueda/reemplazo con mayúsculas y palabra completa; buscar siguiente/anterior; ir a línea.
- Impresión con configuración de papel, orientación y márgenes, y vista previa.
- Vista previa de Markdown (con formato y sintaxis).
- Herramientas de escritura con LM Studio (local): reescribir, resumir, corregir, formal, traducir.
- Menú Archivo completo: nueva ventana, pestaña Markdown, recientes, guardar todo, imprimir.
- Manual de uso HTML incluido y accesible desde Ayuda → Manual de uso o F1.
- Atajos de teclado completos (Ctrl+N/O/S, F3, Ctrl+G, F5, Ctrl+P, Ctrl+0, F1…).
- Versión portable autosuficiente con almacenamiento en `Data\`.

## Requisitos

- Windows 11 de 64 bits.
- Instalador: certificado autofirmado (lo instala el script) y permisos de administrador.
- Portable: sin instalación; SmartScreen puede avisar por no estar firmado.

## Limitaciones conocidas

- La impresión solo incluye texto (no tablas ni imágenes RTF).
- La versión portable no usa Mica (fondo sólido).
- El certificado es de desarrollo/autofirmado.

## Verificación

Build sin errores, icono comprobado en EXE y paquete, acceso directo probado, suite de humo WinUI (`smoke_test.ps1`) con 11 comprobaciones en verde y pruebas manuales del instalador y la versión portable.

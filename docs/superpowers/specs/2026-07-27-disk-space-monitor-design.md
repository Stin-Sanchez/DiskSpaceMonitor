# Disk Space Monitor — Design

## Propósito

Mini app de escritorio (Windows) para aprendizaje/portfolio que permite:
1. Ver qué carpetas consumen más espacio en un disco.
2. Limpiar archivos temporales conocidos con un click, de forma segura.

No reemplaza herramientas maduras (WizTree, TreeSize) — es un ejercicio de construcción propia.

> **Nota:** el diseño original proponía Python + Tkinter, pero esta máquina no tiene
> Python instalado y no cuenta con `winget` para instalarlo automáticamente (Windows IoT
> Enterprise LTSC no trae App Installer/Store). Sí tiene el SDK de .NET 9 instalado y
> funcionando, así que el proyecto se construye en **WPF/C#** en su lugar. El alcance
> funcional no cambia.

## Stack

- .NET 9 SDK, C#
- WPF (`net9.0-windows`) para la GUI
- `Microsoft.VisualBasic.FileIO.FileSystem` (vía `UseWindowsForms=true`, parte del runtime de Windows Desktop, sin paquete NuGet nuevo) para borrado recuperable a la papelera
- P/Invoke a `shell32.dll` (`SHQueryRecycleBinW`, `SHEmptyRecycleBinW`) para consultar/vaciar la papelera
- xUnit (plantilla estándar `dotnet new xunit`) para testing

## Estructura de proyectos

```
disk-space-monitor/
├── DiskSpaceMonitor.sln
├── src/
│   ├── DiskSpaceMonitor.Core/              # lógica pura, sin UI, testeable
│   │   ├── ByteFormatter.cs                # BytesToHuman
│   │   ├── Scanner.cs                      # ScanResult, ListDrives, BuildSizeMapAsync
│   │   ├── Cleaner.cs                      # TempCategory, GetTempCategories, CategorySize, DeleteCategory
│   │   └── RecycleBin.cs                   # GetSize, Empty (P/Invoke a shell32.dll)
│   └── DiskSpaceMonitor.App/               # WPF, code-behind (sin MVVM framework, es innecesario para este alcance)
│       ├── App.xaml / App.xaml.cs
│       └── MainWindow.xaml / MainWindow.xaml.cs
└── tests/
    └── DiskSpaceMonitor.Core.Tests/        # xUnit, referencia Core
        ├── ByteFormatterTests.cs
        ├── ScannerTests.cs
        └── CleanerTests.cs
```

`DiskSpaceMonitor.App` referencia `DiskSpaceMonitor.Core`. Los tests solo referencian `Core` — la GUI no se testea automáticamente (WPF no es práctico de testear sin UI real) y se verifica a mano, igual que se documenta en cada tarea del plan.

## Flujo — Análisis de disco

1. El usuario elige una unidad (`ComboBox` poblado con `Scanner.ListDrives()`, que envuelve `DriveInfo.GetDrives()`) y presiona "Escanear".
2. `Scanner.BuildSizeMapAsync` corre en background (`Task.Run`) y hace **un solo recorrido** del árbol, acumulando el tamaño total de cada carpeta en un diccionario `{ruta: tamaño}`. Carpetas sin permiso de acceso (`UnauthorizedAccessException`) se saltan y se cuentan, sin abortar el escaneo. Soporta cancelación vía `CancellationToken` (patrón idiomático de .NET, en vez de una bandera manual).
3. Al terminar, la GUI puebla un `TreeView`: nivel raíz ordenado de mayor a menor tamaño. Cada carpeta se expande **on-demand** (item placeholder + evento `Expanded`), mostrando sus hijos leídos del diccionario ya calculado — no se re-escanea el disco.
4. Botón "Cancelar" dispara el `CancellationToken` de forma limpia.

## Flujo — Limpieza rápida

Panel separado con 3 filas fijas, cada una con su tamaño actual (recalculado al abrir el panel) y un checkbox:

- **Temp de Windows/usuario** (`%TEMP%`, `C:\Windows\Temp`)
- **Caché de Windows Update** (`C:\Windows\SoftwareDistribution\Download`)
- **Papelera de reciclaje**

Botón "Limpiar seleccionados" → confirmación (`MessageBox`) con cantidad de elementos y espacio a liberar → ejecución.

## Seguridad del borrado

- Borrado manual (desde el árbol) y limpieza de **Temp** / **Caché de Windows Update**: vía `Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile/DeleteDirectory` con `RecycleOption.SendToRecycleBin` (recuperable desde la papelera).
- **Vaciar papelera de reciclaje**: borrado definitivo directo (`RecycleBin.Empty()`, P/Invoke a `SHEmptyRecycleBinW`) — es la naturaleza de la acción, no hay otro nivel de recuperación posible.
- Ninguna operación de borrado ocurre sin diálogo de confirmación previo mostrando cantidad de elementos y espacio a liberar.

## Manejo de errores

- `UnauthorizedAccessException` / `IOException` durante escaneo o borrado: se ignoran por elemento individual (no abortan la operación completa), se acumulan en un contador y se informan al final ("N elementos sin acceso" / "N elementos no se pudieron borrar").
- Nunca una excepción no capturada cierra la app.

## Testing

xUnit en `DiskSpaceMonitor.Core.Tests`, contra `DiskSpaceMonitor.Core` (sin UI, sin dependencias externas más allá del SDK):
- `ByteFormatterTests`: casos de formateo de tamaños.
- `ScannerTests`: agregación de tamaños con estructura de carpetas temporal (`Directory.CreateTempSubdirectory`), conteo de inaccesibles, cancelación.
- `CleanerTests`: resolución de categorías desde variables de entorno inyectadas, suma de tamaños, borrado real sobre archivos temporales descartables (mueve a la papelera real, es seguro porque son archivos de prueba desechables).

`RecycleBin.GetSize()` tiene un test automatizado no destructivo (solo consulta, verifica que no lance excepción y devuelva un valor válido). `RecycleBin.Empty()` no se testea automáticamente — es destructivo sobre estado real del sistema. Se verifica a mano.

El camino de error por permisos denegados (`UnauthorizedAccessException`) durante el escaneo se verifica a mano durante la verificación end-to-end (Tarea 10), escaneando una carpeta que contenga algún elemento protegido por el sistema — simularlo de forma determinística en un test unitario portable requeriría manipular ACLs de NTFS o introducir una capa de abstracción solo para el test, desproporcionado para este alcance.

## Fuera de alcance (v1)

- Empaquetado como instalador (`dotnet publish` self-contained alcanza para correr la app, sin MSI/installer)
- Vista de archivos individuales dentro de una carpeta (solo carpetas)
- Caché de navegadores
- Treemap gráfico (se usa lista/árbol ordenado por tamaño)
- Framework MVVM (Prism, MVVM Toolkit) — code-behind alcanza para este alcance

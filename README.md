# Disk Space Monitor

App de escritorio (Windows, WPF / .NET 9) para analizar qué ocupa el espacio de cada unidad,
monitorear el consumo de RAM y el entorno WSL/Docker en tiempo real, y limpiar archivos,
artefactos y discos virtuales de forma segura.

## Uso

La app se ejecuta **como administrador**, así que `dotnet run` **no sirve** desde una terminal
común: falla con *"The requested operation requires elevation"* porque no puede elevar el proceso.

Usá el lanzador incluido (compila y pide UAC):

```cmd
.\run-as-admin.cmd
```

O, desde una consola **abierta como administrador**:

```cmd
dotnet run --project src/DiskSpaceMonitor.App
```

O abrí directamente el ejecutable compilado (doble clic):
`src\DiskSpaceMonitor.App\bin\Debug\net9.0-windows\DiskSpaceMonitor.App.exe`

Para generar un deploy en `Release`:

```cmd
dotnet publish src/DiskSpaceMonitor.App/DiskSpaceMonitor.App.csproj -c Release -o <carpeta-destino> -p:DebugType=None -p:DebugSymbols=false
```

## Modos de visualización

Además de la ventana principal, el encabezado superior ofrece dos modos rápidos para trabajar sin
perder de vista los recursos:

- **Miniatura**: abre una mini-tarjeta flotante (fijable encima de otras ventanas) con el uso de
  `C:` y `D:`, consumo de RAM + `vmmem` y una gráfica en vivo.
- **Segundo plano**: oculta la ventana en el área de notificación (bandeja del sistema) manteniendo
  activo el monitoreo, sin apagar WSL ni detener contenedores Docker.

## Pestañas

Elegí una unidad en el encabezado y presioná **Escanear** (`F5`). La app organiza el análisis en
**ocho pestañas**:

- **Carpetas**: árbol ordenado por tamaño con barra de proporción respecto de la carpeta padre.
  Incluye menú contextual para abrir la carpeta en el Explorador o copiar la ruta completa.
- **Archivos grandes**: los 2000 archivos más grandes, ordenables por columna, con búsqueda rápida
  (`Ctrl+F`), filtro de tamaño mínimo, límite de filas e íconos/colores por categoría. Responde
  *"qué archivo puntual se está comiendo el disco"*.
- **Por tipo**: espacio agregado por extensión y categoría (bases de datos, discos virtuales de
  WSL/Docker, vídeo, logs, etc.), para ver *"por qué"* se llenó la unidad.
- **WSL / Docker**:
  - Monitoreo en vivo de **RAM** (Apps vs `WSL vmmem`) con gráfica en tiempo real y botón
    **Apagar WSL** (`wsl --shutdown`) para liberar memoria al instante.
  - Inventario de discos virtuales (`.vhdx` de WSL, Docker Desktop y Hyper-V, y `.vmdk` de
    emuladores) con estado y tamaño. Permite **Compactar seleccionado** (`diskpart`) y **Marcar
    disperso** (`--sparse`) para recuperar espacio real en el host.
  - Panel unificado de **Docker** con tres sub-vistas (`Contenedores | Volúmenes | Uso df`):
    iniciar/detener contenedores individuales (con **Encoger logs SQL** para SQL Server),
    inspeccionar volúmenes y limpiar huérfanos con **Eliminar sin uso** (botón rojo, solo `LINKS=0`),
    y consultar `system df` con **Liberar no usado** (sin tocar volúmenes).
- **Bases de datos**: artefactos de BD (`.bak`, `.dump`, `.sql`, `.mdf`, `.ldf`, `.db`...) con
  semáforo de riesgo, detección de `.bak` duplicados que ya tienen `.rar`/`.zip`, filtro por
  antigüedad, selección con casillas y borrado (Papelera o **permanente**, con botón rojo de
  advertencia al activar borrado definitivo). Con **Analizar comprimidos** también inspecciona
  `.rar`/`.zip` con bases de datos (para `.rar` usa `UnRAR.exe` de WinRAR o 7-Zip).
- **Proyectos**: detecta carpetas regenerables de dependencias y compilación (`node_modules`,
  `.next`, `.nuxt`, `.turbo`, `bin`, `obj`, `target`, `.gradle`, `.venv`) validando que exista el
  archivo de proyecto real en la carpeta padre (`package.json`, `*.csproj`/`*.fsproj`, `pom.xml`,
  `Cargo.toml`, `build.gradle` o `pyvenv.cfg`), con filtro por antigüedad y borrado en lote.
- **Reglas**: limpieza declarativa con `cleanup-rules.json` (botón **Abrir reglas (JSON)**). Cada
  regla define carpeta, patrón glob, antigüedad mínima, tamaño mínimo, acción (`RecycleBin` o
  `Permanent`) y si requiere administrador. Flujo: **Analizar** (vista previa, no borra) →
  **Ejecutar limpieza** → muestra el **espacio realmente liberado**.
- **Limpieza rápida**: Temp de Windows/usuario, caché de Windows Update y Papelera de reciclaje, con
  recálculo automático al entrar a la pestaña y omisión silenciosa de archivos en uso.

## Atajos y ayuda

- **`F5`**: escanear o actualizar la pestaña activa.
- **`Ctrl+F`**: ir directo al buscador en **Archivos grandes**.
- **`Esc`**: cancelar el escaneo u operación en curso (o cerrar la ventana de ayuda).
- **Encabezados de tabla**: clic para ordenar ascendente/descendente (`▲`/`▼`) en todas las listas.
- **Doble clic / clic derecho**: abrir la ubicación en el Explorador o copiar ruta.
- **Ayuda contextual (`?`)**: cada pestaña cuenta con su botón `?` y hay un `?` general arriba a
  la derecha.

## Notas

- La app se ejecuta **como administrador**: Windows pide el permiso (UAC) al abrirla y, la primera
  vez, la app lo explica con un aviso que se puede descartar. Así el escaneo incluye las carpetas
  del sistema, se pueden compactar discos virtuales y limpiar rutas protegidas.
- El borrado hacia la Papelera es recuperable, pero **mover a la papelera no libera el disco**
  hasta vaciarla. Los botones de borrado definitivo cambian a estilo de peligro (rojo) para
  evitar eliminaciones accidentales.
- Los `.vhdx` de WSL/Docker aparecen como un único archivo grande: WSL2 no encoge ese archivo
  automáticamente aunque borres datos dentro del contenedor hasta compactarlo o marcarlo disperso.

## Rendimiento

El escaneo es **paralelo** (usa todos los núcleos) y aprovecha la enumeración del sistema
operativo, que ya trae tamaño y atributos por archivo: no hace un `stat` extra por elemento.
En esta máquina, escanear `C:\` (~610.000 archivos) pasó de **~106 s a ~9-12 s**.

## Tests

```cmd
dotnet test
```

Incluye 104 pruebas unitarias en `tests/DiskSpaceMonitor.Core.Tests`.

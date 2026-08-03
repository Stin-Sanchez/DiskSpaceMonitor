# Disk Space Monitor

Mini app de escritorio (Windows, WPF/.NET 9) para ver qué carpetas consumen más
espacio en un disco, y limpiar temporales conocidos con un click.

## Uso

    dotnet run --project src/DiskSpaceMonitor.App

Elegí una unidad, presioná "Escanear", expandí carpetas para ver el detalle,
y usá el panel "Limpieza rápida" para liberar espacio de forma segura.

## Tests

    dotnet test

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiskSpaceMonitor.App;

/// <summary>Ayuda contextual: cada botón "?" abre solo su sección; el botón general las muestra todas.</summary>
public partial class HelpWindow : Window
{
    public const string General = "general";
    public const string Scan = "scan";
    public const string Folders = "folders";
    public const string LargeFiles = "large";
    public const string Types = "types";
    public const string WslDocker = "wsl";
    public const string Databases = "db";
    public const string Projects = "projects";
    public const string Rules = "rules";
    public const string Cleanup = "cleanup";

    private static readonly (string Key, string Title, string Body)[] Sections =
    {
        (General, "Cómo funciona la app y atajos",
            "La app se ejecuta como administrador (Windows pide el permiso al abrirla) para poder escanear " +
            "carpetas del sistema y compactar discos virtuales.\n\n" +
            "1) Elegí una unidad y presioná Escanear (F5): se recorre una sola vez y se calculan carpetas, " +
            "archivos grandes, tipos y bases de datos.\n\n" +
            "2) Atajos útiles: F5 actualiza/escanea la pestaña activa · Ctrl+F salta a Buscar en Archivos grandes · " +
            "Esc cancela una operación en curso · Doble clic o clic derecho abre la ubicación en el Explorador.\n\n" +
            "3) Miniatura y Segundo plano: podés pasar a una mini-tarjeta flotante o dejar la app oculta junto al reloj " +
            "sin apagar WSL ni Docker."),

        (Scan, "Escanear / unidad",
            "Elegí la unidad en el desplegable y presioná Escanear. El escaneo corre en segundo plano y se puede cancelar.\n\n" +
            "Sin permisos de administrador, algunas carpetas del sistema quedan sin acceso: se cuentan aparte y el total " +
            "queda incompleto. Para un análisis real de C:\\ conviene ejecutar como administrador."),

        (Folders, "Carpetas",
            "Árbol de carpetas ordenado de mayor a menor tamaño. La barra compara cada carpeta con su carpeta padre, " +
            "así ves de un vistazo cuál hija pesa más.\n\n" +
            "Se expande al hacer click (no vuelve a escanear el disco: lee el mapa ya calculado)."),

        (LargeFiles, "Archivos grandes",
            "Los 2000 archivos más grandes del escaneo.\n\n" +
            "• Buscar: filtra por nombre o ruta.\n" +
            "• Tamaño mínimo: muestra solo los que superan ese tamaño.\n" +
            "• Mostrar: limita cuántas filas se listan.\n" +
            "• Click en un encabezado (Tamaño, Modificado, Nombre, Categoría) para ordenar; otro click invierte.\n" +
            "• Colores e íconos: indican la categoría (base de datos, disco virtual, vídeo, log, etc.)."),

        (Types, "Por tipo",
            "Suma el espacio por extensión y categoría, de mayor a menor. Sirve para responder \"¿por qué se llenó?\".\n\n" +
            "El ícono y el color identifican la categoría; la barra muestra la proporción sobre el total."),

        (WslDocker, "WSL / Docker",
            "Monitorea la RAM en vivo (Apps vs WSL vmmem), los discos virtuales (.vhdx de WSL/Docker/Hyper-V y .vmdk de emuladores) " +
            "y el panel unificado de Docker (Contenedores | Volúmenes | Uso df).\n\n" +
            "• Compactar seleccionado: detiene WSL, desactiva modo disperso si estaba activo, compacta el .vhdx con diskpart y lo restaura.\n" +
            "• Apagar WSL: detiene todas las distros y libera al instante la RAM ocupada por vmmem.\n" +
            "• Contenedores: iniciá/detené contenedores individuales sin levantar todo el stack; si elegís SQL Server podés usar Encoger logs SQL.\n" +
            "• Volúmenes: muestra el tamaño de cada volumen; \"Eliminar sin uso\" (botón rojo) borra solo volúmenes con LINKS=0."),

        (Databases, "Bases de datos",
            "Archivos de base de datos detectados en el escaneo (.bak, .dump, .sql, .db, .mdf, .ldf, etc.).\n\n" +
            "• Semáforo de riesgo: verde Seguro (caché regenerable), ámbar Precaución (backups, dumps, scripts), " +
            "rojo No borrar (datos en vivo como .mdf/.ldf).\n" +
            "• Detección de duplicados: avisa cuando un .bak ya tiene su .rar/.zip al lado o en la carpeta padre.\n" +
            "• Borrado permanente: cuando lo tildás, el botón cambia a rojo porque NO pasa por la Papelera.\n" +
            "• Analizar comprimidos: busca .rar/.zip que contengan bases de datos (requiere UnRAR.exe o 7-Zip para .rar)."),

        (Projects, "Proyectos",
            "Encuentra carpetas regenerables de dependencias y compilación (node_modules, .next, .nuxt, .turbo, bin, obj, target, .gradle, .venv).\n\n" +
            "• Seguridad: solo marca una carpeta si su carpeta padre tiene el archivo de proyecto real " +
            "(package.json, *.csproj/*.fsproj, pom.xml, Cargo.toml, build.gradle o pyvenv.cfg), evitando tocar carpetas bin genéricas.\n" +
            "• Podés filtrar por antigüedad, abrir en el Explorador o borrar en lote."),

        (Rules, "Reglas de limpieza",
            "Las reglas viven en cleanup-rules.json (botón \"Abrir reglas (JSON)\"). Cada regla define:\n" +
            "• path y pattern: dónde buscar y qué archivos (glob, ej. *.bak).\n" +
            "• recursive / includeDirectories: bajar a subcarpetas o borrar entradas de primer nivel.\n" +
            "• minAgeDays / minSizeBytes: solo lo más viejo o más grande que el umbral.\n" +
            "• action: RecycleBin (recuperable) o Permanent (definitivo, libera al instante).\n" +
            "• requiresAdmin y enabled.\n\n" +
            "Flujo: dejá activas las reglas que quieras → Analizar (vista previa, no borra nada) → " +
            "Ejecutar limpieza. Al terminar se muestra el espacio realmente liberado."),

        (Cleanup, "Limpieza rápida",
            "Borra ubicaciones temporales conocidas: Temp de Windows/usuario, caché de Windows Update y Papelera.\n\n" +
            "• Los tamaños se recalculan al entrar a la pestaña y con el botón Actualizar (así no ves datos viejos).\n" +
            "• Los archivos en uso se omiten en silencio (no aparece ningún cartel).\n" +
            "• Temp y caché van a la Papelera (recuperable); el espacio se libera al vaciarla.\n" +
            "• La fila Papelera de reciclaje vacía la papelera: eso sí es definitivo."),
    };
    public HelpWindow(string? sectionKey = null)
    {
        InitializeComponent();

        var sections = string.IsNullOrEmpty(sectionKey)
            ? Sections
            : Sections.Where(s => s.Key == sectionKey).ToArray();

        if (sections.Length == 0)
            sections = Sections;

        if (string.IsNullOrEmpty(sectionKey))
        {
            HelpTitle.Text = "Ayuda — Disk Space Monitor";
            HelpSubtitle.Text = "Qué hace cada función.";
        }
        else
        {
            HelpTitle.Text = sections[0].Title;
            HelpSubtitle.Text = "Ayuda de esta función.";
        }

        foreach (var (_, title, body) in sections)
            HelpPanel.Children.Add(BuildSection(title, body));
    }

    private static Border BuildSection(string title, string body)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
        });
        panel.Children.Add(new TextBlock
        {
            Text = body,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            LineHeight = 20,
        });

        return new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["BorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = panel,
        };
    }

    public static void Show(Window owner, string? sectionKey)
    {
        var window = new HelpWindow(sectionKey) { Owner = owner };
        window.ShowDialog();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}

// src/DiskSpaceMonitor.App/MainWindow.xaml.cs
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DiskSpaceMonitor.Core;

namespace DiskSpaceMonitor.App;

public partial class MainWindow : Window
{
    private static readonly (string Label, long Bytes)[] MinSizeOptions =
    {
        ("Todos", 0),
        ("\u2265 100 MB", 100L * 1024 * 1024),
        ("\u2265 500 MB", 500L * 1024 * 1024),
        ("\u2265 1 GB", 1024L * 1024 * 1024),
        ("\u2265 5 GB", 5L * 1024 * 1024 * 1024),
    };

    private static readonly (string Label, int Count)[] LimitOptions =
    {
        ("100", 100),
        ("500", 500),
        ("1000", 1000),
        ("Todas", int.MaxValue),
    };

    private static readonly (string Label, int Days)[] AgeOptions =
    {
        ("Cualquier fecha", 0),
        ("Más de 7 días", 7),
        ("Más de 30 días", 30),
        ("Más de 90 días", 90),
        ("Más de 1 año", 365),
    };

    private static readonly string[] FileHeaders = { "Nombre", "Tamaño", "Modificado", "Categoría", "Proporción" };
    private static readonly string[] TypeHeaders = { "", "Extensión", "Categoría", "Tamaño", "Archivos", "Proporción" };
    private static readonly string[] DiskHeaders = { "Nombre", "Tipo", "Tamaño", "Modificado", "Estado", "Proporción" };
    private static readonly string[] ContainerHeaders = { "Contenedor", "Imagen", "Estado", "Detalle" };
    private static readonly string[] DbHeaders = { "", "Nombre", "Tipo", "Riesgo", "Tamaño", "Modificado", "Proporción" };
    private static readonly string[] VolumeHeaders = { "Nombre", "Estado", "Tamaño", "Proporción" };
    private static readonly string[] ProjectHeaders = { "", "Proyecto", "Tipo", "Ruta", "Tamaño", "Modificado", "Proporción" };
    private static readonly string[] RuleHeaders = { "Activa", "Nombre", "Ruta", "Patrón", "Antigüedad", "Acción", "Admin" };
    private static readonly string[] CandidateHeaders = { "Regla", "Ruta", "Tamaño", "Modificado", "Acción", "Proporción" };

    private Dictionary<string, long> _sizeMap = new();
    private List<FileEntry> _allFiles = new();
    private List<ExtensionStat> _allTypes = new();
    private List<FileEntry> _dbFiles = new();
    private IReadOnlyList<VirtualDiskInfo> _disks = Array.Empty<VirtualDiskInfo>();
    private List<DockerVolume> _volumes = new();
    private List<DockerContainer> _containers = new();
    private List<ProjectArtifact> _projectArtifacts = new();
    private List<CleanupRule> _cleanupRules = new();
    private List<CleanupCandidate> _cleanupCandidates = new();
    private List<FileEntry> _archiveFiles = new();
    private List<ArchiveDbHit> _archiveHits = new();
    private readonly string _rulesPath = CleanupRuleStore.DefaultFilePath;
    private readonly string _settingsPath = AppSettings.DefaultFilePath;
    private AppSettings _settings = new();
    private bool _cleanupRefreshing;
    private CancellationTokenSource? _cancellationTokenSource;
    private readonly List<(TempCategory Category, CheckBox CheckBox, TextBlock SizeLabel, long LastSizeBytes)> _categoryRows = new();
    private CheckBox _recycleCheckBox = null!;
    private TextBlock _recycleSizeLabel = null!;
    private long _recycleLastBytes;
    private bool _wslStoppedForDocker;
    private TrayIconHost? _trayHost;
    private CompactWidgetWindow? _compactWidget;
    private DispatcherTimer? _monitorTimer;
    private readonly Queue<double> _ramHistory = new();
    private readonly Queue<double> _vmmemHistory = new();
    private bool _samplingMemory;
    private bool _forceExit;
    private bool _trayBalloonShown;
    private bool _wslKnownActive;
    private int _tickCounter;
    private long _rootTotal;
    private int _sortFileColumn = 1;
    private bool _sortFileAsc;
    private int _sortTypeColumn = 3;
    private bool _sortTypeAsc;
    private int _sortDiskColumn = 2;
    private bool _sortDiskAsc;
    private int _sortContainerColumn = 2;
    private bool _sortContainerAsc;
    private int _sortDbColumn = 4;
    private bool _sortDbAsc;
    private int _sortVolumeColumn = 2;
    private bool _sortVolumeAsc;
    private int _sortProjectColumn = 4;
    private bool _sortProjectAsc;
    private int _sortRuleColumn = 1;
    private bool _sortRuleAsc = true;
    private int _sortCandidateColumn = 2;
    private bool _sortCandidateAsc;
    private bool _ready;

    public MainWindow()
    {
        InitializeComponent();
        InitializeFilters();

        var defaultProjectsRoot = Directory.Exists(@"D:\PROYECTS_TI")
            ? @"D:\PROYECTS_TI"
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        ProjectRootBox.Text = defaultProjectsRoot;

        foreach (var drive in Scanner.ListDrives())
            DriveCombo.Items.Add(drive);
        if (DriveCombo.Items.Count > 0)
            DriveCombo.SelectedIndex = 0;

        BuildCleanupPanel();

        LargeFilesList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(LargeFilesHeader_Click));
        ExtensionList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(TypeHeader_Click));
        VirtualDiskList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(DiskHeader_Click));
        ContainerList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(ContainerHeader_Click));
        DatabaseList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(DbHeader_Click));
        VolumeList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(VolumeHeader_Click));
        ProjectArtifactList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(ProjectHeader_Click));
        RuleList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(RuleHeader_Click));
        CandidateList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(CandidateHeader_Click));

        UpdateHeaderArrows(LargeFilesList, FileHeaders, _sortFileColumn, _sortFileAsc);
        UpdateHeaderArrows(ExtensionList, TypeHeaders, _sortTypeColumn, _sortTypeAsc);
        UpdateHeaderArrows(VirtualDiskList, DiskHeaders, _sortDiskColumn, _sortDiskAsc);
        UpdateHeaderArrows(ContainerList, ContainerHeaders, _sortContainerColumn, _sortContainerAsc);
        UpdateHeaderArrows(ProjectArtifactList, ProjectHeaders, _sortProjectColumn, _sortProjectAsc);
        UpdateHeaderArrows(RuleList, RuleHeaders, _sortRuleColumn, _sortRuleAsc);
        UpdateHeaderArrows(CandidateList, CandidateHeaders, _sortCandidateColumn, _sortCandidateAsc);

        AttachResponsiveColumn(LargeFilesList, flexColumnIndex: 0, minWidth: 200);
        AttachResponsiveColumn(ExtensionList, flexColumnIndex: 2, minWidth: 160);
        AttachResponsiveColumn(VirtualDiskList, flexColumnIndex: 0, minWidth: 180);
        AttachResponsiveColumn(ContainerList, flexColumnIndex: 3, minWidth: 150);
        AttachResponsiveColumn(VolumeList, flexColumnIndex: 0, minWidth: 220);
        AttachResponsiveColumn(DatabaseList, flexColumnIndex: 1, minWidth: 200);
        AttachResponsiveColumn(ProjectArtifactList, flexColumnIndex: 3, minWidth: 180);
        AttachResponsiveColumn(RuleList, flexColumnIndex: 2, minWidth: 180);
        AttachResponsiveColumn(CandidateList, flexColumnIndex: 1, minWidth: 200);

        CleanupRuleStore.EnsureFile(_rulesPath);
        LoadRules();
        _settings = AppSettings.Load(_settingsPath);
        BackgroundTrayCheck.IsChecked = _settings.MinimizeToTrayOnClose;

        var elevated = VirtualDiskCompactor.IsElevated();
        AdminBadge.Visibility = elevated ? Visibility.Visible : Visibility.Collapsed;
        AdminButton.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => ShowAdminNoticeIfNeeded();
        Closing += MainWindow_Closing;

        InitializeTrayAndMonitor();

        _ready = true;
        RefreshSelectedDriveFooter();

        _ = RefreshDisksAsync();
        _ = RefreshDockerAsync();
        _ = RefreshVolumesAsync();
    }

    private void InitializeTrayAndMonitor()
    {
        Stream? iconStream = null;
        try
        {
            iconStream = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico"))?.Stream;
        }
        catch
        {
        }

        _trayHost = new TrayIconHost(iconStream);
        _trayHost.OpenRequested += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        _trayHost.MiniModeRequested += (_, _) => Dispatcher.Invoke(OpenMiniMode);
        _trayHost.ShutdownWslRequested += (_, _) => Dispatcher.Invoke(() => ShutdownWsl_Click(this, new RoutedEventArgs()));
        _trayHost.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);

        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _monitorTimer.Tick += async (_, _) => await SampleMemoryTickAsync();
        _monitorTimer.Start();
        _ = SampleMemoryTickAsync();
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        if (e.Key == System.Windows.Input.Key.Escape && CancelButton.IsEnabled)
        {
            CancelButton_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == System.Windows.Input.Key.F &&
            (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0)
        {
            MainTabs.SelectedIndex = 1; // Archivos grandes
            Dispatcher.BeginInvoke(() =>
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            });
            e.Handled = true;
            return;
        }

        if (e.Key == System.Windows.Input.Key.F5)
        {
            TriggerActiveTabRefresh();
            e.Handled = true;
        }
    }

    private void TriggerActiveTabRefresh()
    {
        if (MainTabs.SelectedItem is not TabItem tab)
            return;

        if (ReferenceEquals(tab, WslDockerTab))
        {
            _ = RefreshDisksAsync();
            _ = RefreshDockerAsync();
            _ = RefreshVolumesAsync();
        }
        else if (ReferenceEquals(tab, CleanupTab))
        {
            _ = RefreshCleanupSizesAsync();
        }
        else if (tab.Header is string header)
        {
            if (header == "Proyectos" && ScanProjectsButton.IsEnabled)
                ScanProjects_Click(this, new RoutedEventArgs());
            else if (header == "Reglas" && AnalyzeRulesButton.IsEnabled)
                AnalyzeRules_Click(this, new RoutedEventArgs());
            else if (ScanButton.IsEnabled)
                ScanButton_Click(this, new RoutedEventArgs());
        }
    }

    private static void AttachResponsiveColumn(ListView listView, int flexColumnIndex, double minWidth)
    {
        void Resize()
        {
            if (listView.View is not GridView gridView || flexColumnIndex < 0 || flexColumnIndex >= gridView.Columns.Count)
                return;
            if (listView.ActualWidth <= 0)
                return;

            double fixedWidth = 0;
            for (var i = 0; i < gridView.Columns.Count; i++)
            {
                if (i != flexColumnIndex)
                    fixedWidth += gridView.Columns[i].Width;
            }

            // Margen de 28px para borde interno y barra de scroll vertical.
            var target = Math.Max(minWidth, listView.ActualWidth - fixedWidth - 28);
            gridView.Columns[flexColumnIndex].Width = target;
        }

        listView.SizeChanged += (_, _) => Resize();
        listView.Loaded += (_, _) => Resize();
    }

    private void BackgroundTrayCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;

        _settings.MinimizeToTrayOnClose = BackgroundTrayCheck.IsChecked == true;
        try { AppSettings.Save(_settingsPath, _settings); }
        catch (Exception ex) { ErrorLog.Write("Settings", ex); }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_forceExit || BackgroundTrayCheck.IsChecked != true)
        {
            _monitorTimer?.Stop();
            _compactWidget?.Close();
            _trayHost?.Dispose();
            return;
        }

        e.Cancel = true;
        HideToTray();
    }

    private void HideToTray()
    {
        if (_compactWidget is not null)
            _compactWidget.Hide();
        Hide();
        if (_monitorTimer is not null)
            _monitorTimer.Interval = TimeSpan.FromSeconds(10);

        if (!_trayBalloonShown)
        {
            _trayBalloonShown = true;
            _trayHost?.ShowBalloon(
                "Disk Space Monitor",
                "Sigue en segundo plano junto al reloj (WSL/Docker no se apagan). Clic derecho en el icono → Salir definitivamente para cerrar.");
        }

        _ = Task.Run(async () =>
        {
            await TrimMemoryAsync();
            SystemMemory.TrimCurrentProcessWorkingSet();
        });
    }

    private void RestoreFromTray()
    {
        _compactWidget?.Hide();
        if (_monitorTimer is not null)
            _monitorTimer.Interval = TimeSpan.FromSeconds(3);
        Show();
        WindowState = WindowState.Normal;
        Activate();
        _ = SampleMemoryTickAsync();
    }

    private void MiniMode_Click(object sender, RoutedEventArgs e) => OpenMiniMode();

    private void OpenMiniMode()
    {
        if (_compactWidget is null)
        {
            _compactWidget = new CompactWidgetWindow();
            _compactWidget.ExpandRequested += (_, _) => RestoreFromTray();
            _compactWidget.HideToTrayRequested += (_, _) => HideToTray();
            _compactWidget.ShutdownWslRequested += (_, _) => ShutdownWsl_Click(this, new RoutedEventArgs());
            _compactWidget.Closing += (_, args) =>
            {
                if (!_forceExit)
                {
                    args.Cancel = true;
                    _compactWidget.Hide();
                }
            };
        }

        Hide();
        if (_monitorTimer is not null)
            _monitorTimer.Interval = TimeSpan.FromSeconds(3);
        _compactWidget.Show();
        _compactWidget.Activate();
        _ = SampleMemoryTickAsync();
    }

    private void ExitApplication()
    {
        _forceExit = true;
        _monitorTimer?.Stop();
        _compactWidget?.Close();
        _trayHost?.Dispose();
        Application.Current.Shutdown();
    }

    private async Task SampleMemoryTickAsync()
    {
        if (_samplingMemory)
            return;

        _samplingMemory = true;
        try
        {
            _tickCounter++;
            var needTopProcesses = IsVisible && WslDockerTab.IsSelected && (_tickCounter % 2 == 1);
            var needDrives = (_compactWidget is { IsVisible: true }) || (_tickCounter % 4 == 1);

            var (snapshot, driveC, driveD) = await Task.Run(() =>
            {
                var mem = SystemMemory.Capture(includeTopProcesses: needTopProcesses, topCount: 5);
                DriveSpace? c = needDrives ? Scanner.GetDriveSpace(@"C:\") : null;
                DriveSpace? d = needDrives ? Scanner.GetDriveSpace(@"D:\") : null;
                return (mem, c, d);
            });

            if (snapshot.TotalPhysicalBytes > 0)
            {
                var usedRatio = Math.Clamp(snapshot.UsedPhysicalBytes / (double)snapshot.TotalPhysicalBytes, 0, 1);
                var vmmemRatio = Math.Clamp(snapshot.VmmemBytes / (double)snapshot.TotalPhysicalBytes, 0, 1);

                _ramHistory.Enqueue(usedRatio);
                while (_ramHistory.Count > 60)
                    _ramHistory.Dequeue();

                _vmmemHistory.Enqueue(vmmemRatio);
                while (_vmmemHistory.Count > 60)
                    _vmmemHistory.Dequeue();
            }

            if (snapshot.VmmemBytes > 0)
                _wslKnownActive = true;
            else if (_tickCounter % 4 == 0)
                _wslKnownActive = false;

            if (IsVisible && WslDockerTab.IsSelected)
                RenderRamPanel(snapshot);

            if (_compactWidget is { IsVisible: true })
            {
                _compactWidget.UpdateStats(
                    driveC ?? Scanner.GetDriveSpace(@"C:\"),
                    driveD ?? Scanner.GetDriveSpace(@"D:\"),
                    snapshot,
                    _ramHistory.ToArray(),
                    _vmmemHistory.ToArray(),
                    _wslKnownActive);
            }

            if (_trayHost is not null && (driveC is not null || driveD is not null || !IsVisible))
            {
                var cText = driveC is not null ? $"C:{ByteFormatter.BytesToHuman(driveC.FreeBytes)} " : string.Empty;
                var dText = driveD is not null ? $"D:{ByteFormatter.BytesToHuman(driveD.FreeBytes)} " : string.Empty;
                var vmmemText = snapshot.VmmemBytes > 0 ? $" · WSL:{ByteFormatter.BytesToHuman(snapshot.VmmemBytes)}" : string.Empty;
                _trayHost.UpdateTooltip(
                    $"{cText}{dText}· RAM libre:{ByteFormatter.BytesToHuman(snapshot.AvailablePhysicalBytes)}{vmmemText}",
                    snapshot.VmmemBytes > 0 || _wslKnownActive);
            }
        }
        catch
        {
        }
        finally
        {
            _samplingMemory = false;
        }
    }

    private void RenderRamPanel(MemorySnapshot snapshot)
    {
        var total = Math.Max(1L, snapshot.TotalPhysicalBytes);
        var usedPct = snapshot.UsedPhysicalBytes * 100.0 / total;
        RamChartTitleLabel.Text =
            $"RAM usada {ByteFormatter.BytesToHuman(snapshot.UsedPhysicalBytes)} / {ByteFormatter.BytesToHuman(total)} ({usedPct:N0}%) · libre {ByteFormatter.BytesToHuman(snapshot.AvailablePhysicalBytes)}";

        var appsShare = Math.Max(0, snapshot.NonWslUsedBytes);
        var wslShare = Math.Max(0, snapshot.VmmemBytes);
        var freeShare = Math.Max(0, snapshot.AvailablePhysicalBytes);
        RamAppsCol.Width = new GridLength(appsShare, GridUnitType.Star);
        RamWslCol.Width = new GridLength(wslShare, GridUnitType.Star);
        RamFreeCol.Width = new GridLength(freeShare, GridUnitType.Star);

        if (snapshot.TopProcesses.Count > 0)
        {
            var maxProc = snapshot.TopProcesses.Max(p => p.WorkingSetBytes);
            TopProcessesList.ItemsSource = snapshot.TopProcesses
                .Select(p => new TopProcessRow(p, maxProc))
                .ToList();
        }

        DrawMainRamChart();
    }

    private void DrawMainRamChart()
    {
        RamChartCanvas.Children.Clear();
        var w = RamChartCanvas.ActualWidth;
        var h = RamChartCanvas.ActualHeight;
        var totalHist = _ramHistory.ToArray();
        var vmmemHist = _vmmemHistory.ToArray();
        if (w <= 12 || h <= 8 || totalHist.Length < 2)
            return;

        // Línea de umbral al 85% para advertir presión de memoria.
        var thresholdY = h - (0.85 * (h - 6)) - 3;
        RamChartCanvas.Children.Add(new System.Windows.Shapes.Line
        {
            X1 = 0,
            X2 = w,
            Y1 = thresholdY,
            Y2 = thresholdY,
            Stroke = (Brush)FindResource("BorderBrush"),
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 4, 4 },
        });

        AddChartSeries(RamChartCanvas, totalHist, w, h, (Brush)FindResource("AccentBrush"), Color.FromArgb(45, 91, 140, 255));
        AddChartSeries(RamChartCanvas, vmmemHist, w, h, (Brush)FindResource("WarningBrush"), Color.FromArgb(65, 255, 180, 84));
    }

    private static void AddChartSeries(Canvas canvas, IReadOnlyList<double> ratios, double width, double height, Brush stroke, Color fillColor)
    {
        var linePoints = new PointCollection(ratios.Count);
        var areaPoints = new PointCollection(ratios.Count + 2) { new Point(0, height) };
        var step = width / Math.Max(1, ratios.Count - 1);

        for (var i = 0; i < ratios.Count; i++)
        {
            var x = i * step;
            var y = height - (Math.Clamp(ratios[i], 0, 1) * (height - 6)) - 3;
            var pt = new Point(x, y);
            linePoints.Add(pt);
            areaPoints.Add(pt);
        }
        areaPoints.Add(new Point((ratios.Count - 1) * step, height));

        canvas.Children.Add(new System.Windows.Shapes.Polygon
        {
            Points = areaPoints,
            Fill = new SolidColorBrush(fillColor),
        });
        canvas.Children.Add(new System.Windows.Shapes.Polyline
        {
            Points = linePoints,
            Stroke = stroke,
            StrokeThickness = 1.8,
        });
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            int useDark = 1;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 20H1+), 19 = build anterior.
            if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
        }
        catch
        {
            // Si DWM no está disponible, la ventana queda con el borde del sistema.
        }
    }

    private void InitializeFilters()
    {
        foreach (var (label, _) in MinSizeOptions)
            MinSizeCombo.Items.Add(label);
        foreach (var (label, _) in LimitOptions)
            LimitCombo.Items.Add(label);
        foreach (var (label, _) in AgeOptions)
        {
            DbAgeCombo.Items.Add(label);
            ProjectAgeCombo.Items.Add(label);
        }

        MinSizeCombo.SelectedIndex = 0;
        LimitCombo.SelectedIndex = 0;
        DbAgeCombo.SelectedIndex = 0;
        ProjectAgeCombo.SelectedIndex = 0;
    }

    // ===================== Estado de operaciones (visibilidad) =====================

    private enum StatusKind { Normal, Busy, Success, Warning, Error }

    private void SetStatus(string text, StatusKind kind = StatusKind.Normal)
    {
        StatusLabel.Text = text;
        // Texto siempre claro y con contraste alto; el color va en el punto (y no es el único indicador).
        StatusLabel.Foreground = kind switch
        {
            StatusKind.Success => (Brush)FindResource("SuccessTextBrush"),
            StatusKind.Warning => (Brush)FindResource("WarningTextBrush"),
            StatusKind.Error => (Brush)FindResource("DangerTextBrush"),
            _ => (Brush)FindResource("TextBrush"),
        };
        StatusDot.Fill = kind switch
        {
            StatusKind.Busy => (Brush)FindResource("AccentBrush"),
            StatusKind.Success => (Brush)FindResource("SuccessBrush"),
            StatusKind.Warning => (Brush)FindResource("WarningBrush"),
            StatusKind.Error => (Brush)FindResource("DangerBrush"),
            _ => (Brush)FindResource("SubTextBrush"),
        };
    }

    private void BeginOperation(string text, int total)
    {
        ScanProgressBar.Opacity = 1.0;
        ScanProgressBar.Foreground = (Brush)FindResource("AccentBrush");
        ScanProgressBar.IsIndeterminate = total <= 0;
        if (total > 0)
        {
            ScanProgressBar.Maximum = total;
            ScanProgressBar.Value = 0;
        }
        SetStatus(text, StatusKind.Busy);
    }

    private void ReportCleanupProgress(CleanupProgress progress)
    {
        ScanProgressBar.Opacity = 1.0;
        ScanProgressBar.IsIndeterminate = false;
        ScanProgressBar.Maximum = Math.Max(1, progress.Total);
        ScanProgressBar.Value = Math.Min(progress.Done, progress.Total);

        var name = string.IsNullOrEmpty(progress.CurrentPath) ? string.Empty : System.IO.Path.GetFileName(progress.CurrentPath);
        var suffix = string.IsNullOrEmpty(name) ? string.Empty : $" · {name}";
        SetStatus(
            $"Borrando {Math.Min(progress.Done + 1, progress.Total):N0}/{progress.Total:N0} · " +
            $"{ByteFormatter.BytesToHuman(progress.FreedBytes)} liberados{suffix}",
            StatusKind.Busy);
    }

    private void EndOperation(string text, StatusKind kind)
    {
        ScanProgressBar.IsIndeterminate = false;
        ScanProgressBar.Value = ScanProgressBar.Maximum;
        ScanProgressBar.Opacity = 0.45;
        ScanProgressBar.Foreground = kind switch
        {
            StatusKind.Success => (Brush)FindResource("SuccessBrush"),
            StatusKind.Warning => (Brush)FindResource("WarningBrush"),
            StatusKind.Error => (Brush)FindResource("DangerBrush"),
            _ => (Brush)FindResource("AccentBrush"),
        };
        SetStatus(text, kind);
    }

    private void RefreshSelectedDriveFooter()
    {
        if (DriveCombo.SelectedItem is string root)
            UpdateDriveStatus(Scanner.GetDriveSpace(root));
    }

    private void DriveCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            RefreshSelectedDriveFooter();
    }

    /// <summary>Devuelve al SO la memoria transitoria del escaneo/borrado (baja el Working Set).</summary>
    private static Task TrimMemoryAsync() => Task.Run(() =>
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
    });

    // ===================== Escaneo =====================

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveCombo.SelectedItem is not string root)
            return;

        FolderTree.Items.Clear();
        LargeFilesList.ItemsSource = null;
        ExtensionList.ItemsSource = null;
        _sizeMap = new Dictionary<string, long>();
        _allFiles = new List<FileEntry>();
        _allTypes = new List<ExtensionStat>();
        _dbFiles = new List<FileEntry>();
        _archiveFiles = new List<FileEntry>();
        _archiveHits = new List<ArchiveDbHit>();
        _rootTotal = 0;

        _cancellationTokenSource = new CancellationTokenSource();
        ScanButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        BeginOperation("Escaneando...", 0);

        var progress = new Progress<ScanProgress>(p =>
            SetStatus($"Escaneando... {p.DirectoriesScanned:N0} carpetas · {p.FilesScanned:N0} archivos", StatusKind.Busy));

        try
        {
            var options = new ScanOptions { TopFileCount = 2000 };
            var stopwatch = Stopwatch.StartNew();
            var result = await Scanner.BuildSizeMapAsync(root, _cancellationTokenSource.Token, progress, options);
            stopwatch.Stop();

            _sizeMap = result.SizeMap;
            _allFiles = result.LargestFiles;
            _allTypes = result.Extensions;
            _dbFiles = result.DatabaseFiles;
            _archiveFiles = result.ArchiveFiles;
            _rootTotal = result.TotalBytes;

            var status = result.Cancelled ? "Cancelado" : "Completo";
            EndOperation(
                $"{status} — {result.DirectoriesScanned:N0} carpetas · {result.FilesScanned:N0} archivos · {result.InaccessibleCount:N0} sin acceso · {stopwatch.Elapsed.TotalSeconds:N1} s",
                result.Cancelled ? StatusKind.Warning : StatusKind.Success);
            SubtitleLabel.Text = $"Resultado de {root}";
            FooterStatsLabel.Text = $"{ByteFormatter.BytesToHuman(result.TotalBytes)} escaneados";
            UpdateDriveStatus(result.Drive);

            InsertChildren(null, root);
            FoldersEmptyLabel.Visibility = FolderTree.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFileFilter();
            PopulateTypes();
            ApplyDbFilter();
            UpdateGrowthSnapshot(root, result);
            await TrimMemoryAsync();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Scan", ex);
            SetStatus("Error durante el escaneo", StatusKind.Error);
            ScanProgressBar.IsIndeterminate = false;
            ScanProgressBar.Value = 0;
            MessageBox.Show(
                $"No se pudo completar el escaneo:\n{ex.Message}",
                "Disk Space Monitor",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            ScanButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            ScanProgressBar.IsIndeterminate = false;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cancellationTokenSource?.Cancel();
    }

    private void UpdateDriveStatus(DriveSpace? drive)
    {
        if (drive is null)
        {
            DriveNameLabel.Text = "—";
            DriveUsageLabel.Text = "Sin datos de unidad";
            DriveUsageBar.Value = 0;
            return;
        }

        DriveNameLabel.Text = drive.Name;
        DriveUsageLabel.Text =
            $"Usado {ByteFormatter.BytesToHuman(drive.UsedBytes)} de {ByteFormatter.BytesToHuman(drive.TotalBytes)} · libre {ByteFormatter.BytesToHuman(drive.FreeBytes)}";
        DriveUsageBar.Maximum = 1;
        DriveUsageBar.Value = drive.UsedRatio;
    }

    // ===================== Árbol de carpetas =====================

    private const int MaxChildrenPerLevel = 500;

    private void InsertChildren(TreeViewItem? parent, string path)
    {
        string[] children;
        try
        {
            children = Directory.GetDirectories(path);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return;
        }

        Array.Sort(children, (a, b) => _sizeMap.GetValueOrDefault(b, 0).CompareTo(_sizeMap.GetValueOrDefault(a, 0)));
        long parentSize = _sizeMap.GetValueOrDefault(path, _rootTotal);

        long hiddenCount = 0;
        long hiddenSize = 0;
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i];
            var size = _sizeMap.GetValueOrDefault(child, 0);

            // Tope por nivel: evita crear decenas de miles de controles al expandir carpetas
            // gigantes (WinSxS, node_modules...), que disparaban la memoria y congelaban la UI.
            if (i >= MaxChildrenPerLevel)
            {
                hiddenCount++;
                hiddenSize += size;
                continue;
            }

            var item = new TreeViewItem
            {
                Header = BuildFolderHeader(Path.GetFileName(child), size, parentSize),
                Tag = child,
            };

            if (HasSubdirectories(child))
            {
                item.Items.Add(new TreeViewItem { Header = "" });
                item.Expanded += TreeItem_Expanded;
            }

            if (parent is null)
                FolderTree.Items.Add(item);
            else
                parent.Items.Add(item);
        }

        if (hiddenCount > 0)
        {
            var more = new TreeViewItem
            {
                Header = BuildMoreHeader(hiddenCount, hiddenSize),
            };
            if (parent is null)
                FolderTree.Items.Add(more);
            else
                parent.Items.Add(more);
        }
    }

    private FrameworkElement BuildMoreHeader(long hiddenCount, long hiddenSize)
    {
        return new TextBlock
        {
            Text = $"… y {hiddenCount:N0} carpetas más ({ByteFormatter.BytesToHuman(hiddenSize)})",
            Foreground = (Brush)FindResource("MutedTextBrush"),
            FontStyle = FontStyles.Italic,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private FrameworkElement BuildFolderHeader(string name, long size, long parentSize)
    {
        const double barWidth = 150;

        var grid = new Grid { MinWidth = 260 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameText = new TextBlock
        {
            Text = name,
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = name,
        };

        var max = Math.Max(1, parentSize);
        var fillWidth = Math.Clamp(size / (double)max, 0, 1) * barWidth;

        // Barra liviana (dos Border) en vez de un ProgressBar por fila: muchos menos recursos.
        var bar = new Grid { Width = barWidth, Height = 7, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(new Border
        {
            Background = (Brush)FindResource("TrackBrush"),
            CornerRadius = new CornerRadius(4),
        });
        bar.Children.Add(new Border
        {
            Background = (Brush)FindResource("AccentBrush"),
            CornerRadius = new CornerRadius(4),
            Width = fillWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
        });

        var sizeText = new TextBlock
        {
            Text = ByteFormatter.BytesToHuman(size),
            Foreground = (Brush)FindResource("MutedTextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Width = 80,
            TextAlignment = TextAlignment.Right,
        };

        Grid.SetColumn(nameText, 0);
        Grid.SetColumn(bar, 1);
        Grid.SetColumn(sizeText, 2);
        grid.Children.Add(nameText);
        grid.Children.Add(bar);
        grid.Children.Add(sizeText);
        return grid;
    }

    private static bool HasSubdirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path).Any();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private void TreeItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TreeViewItem item)
            return;

        if (item.Items.Count == 1 && item.Items[0] is TreeViewItem placeholder && (string)placeholder.Header == "")
        {
            item.Items.Clear();
            InsertChildren(item, (string)item.Tag);
        }
    }

    // ===================== Archivos grandes =====================

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready)
            ApplyFileFilter();
    }

    private void FileFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            ApplyFileFilter();
    }

    private void ApplyFileFilter()
    {
        long minBytes = MinSizeOptions[Math.Max(0, MinSizeCombo.SelectedIndex)].Bytes;
        int limit = LimitOptions[Math.Max(0, LimitCombo.SelectedIndex)].Count;
        var query = SearchBox.Text?.Trim() ?? string.Empty;

        IEnumerable<FileEntry> filtered = _allFiles;
        if (minBytes > 0)
            filtered = filtered.Where(f => f.Size >= minBytes);
        if (query.Length > 0)
            filtered = filtered.Where(f =>
                f.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                f.Path.Contains(query, StringComparison.OrdinalIgnoreCase));

        var list = filtered.ToList();
        SortFiles(list);
        if (limit < list.Count)
            list = list.Take(limit).ToList();

        var rows = list.Select(f => new FileRow(f)).ToList();
        LargeFilesList.ItemsSource = rows;
        LargeFilesList.Tag = rows.Count == 0 ? 1d : (double)rows.Max(r => r.Size);
        FilesEmptyLabel.Text = _allFiles.Count == 0
            ? "Escaneá una unidad para listar los archivos más grandes."
            : "Ningún archivo coincide con el filtro actual.";
        FilesEmptyLabel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FileCountLabel.Text = rows.Count == 0
            ? (_allFiles.Count == 0 ? "Sin resultados — escaneá una unidad" : "Sin resultados")
            : $"{rows.Count:N0} archivos";
        UpdateHeaderArrows(LargeFilesList, FileHeaders, _sortFileColumn, _sortFileAsc);
    }

    private void SortFiles(List<FileEntry> list)
    {
        Comparison<FileEntry> comparison = _sortFileColumn switch
        {
            0 => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            2 => (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc),
            3 => (a, b) => string.Compare(
                FileTypeCategories.Categorize(a.Extension),
                FileTypeCategories.Categorize(b.Extension),
                StringComparison.OrdinalIgnoreCase),
            _ => (a, b) => a.Size.CompareTo(b.Size),
        };

        list.Sort(comparison);
        if (!_sortFileAsc)
            list.Reverse();
    }

    private void LargeFilesHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader header || header.Role == GridViewColumnHeaderRole.Padding)
            return;

        var column = GetColumnIndex(LargeFilesList, header);
        if (column < 0 || column == 4)
            return;

        if (_sortFileColumn == column)
            _sortFileAsc = !_sortFileAsc;
        else
        {
            _sortFileColumn = column;
            _sortFileAsc = false;
        }

        ApplyFileFilter();
    }

    // ===================== Por tipo =====================

    private void PopulateTypes()
    {
        var rows = _allTypes.Select(t => new TypeRow(t)).ToList();
        SortTypes(rows);
        ExtensionList.ItemsSource = rows;
        ExtensionList.Tag = rows.Count == 0 ? 1d : (double)rows.Max(r => r.TotalSize);
        TypesEmptyLabel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateHeaderArrows(ExtensionList, TypeHeaders, _sortTypeColumn, _sortTypeAsc);
        RenderCategoryDistribution();
    }

    private void RenderCategoryDistribution()
    {
        CategoryStackedBar.ColumnDefinitions.Clear();
        CategoryStackedBar.Children.Clear();
        CategoryLegendPanel.Children.Clear();

        if (_allTypes.Count == 0)
        {
            TypeDistributionCard.Visibility = Visibility.Collapsed;
            return;
        }

        var grouped = _allTypes
            .GroupBy(t => t.Category, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Category: g.Key, Size: g.Sum(x => x.TotalSize)))
            .Where(g => g.Size > 0)
            .OrderByDescending(g => g.Size)
            .ToList();

        if (grouped.Count == 0)
        {
            TypeDistributionCard.Visibility = Visibility.Collapsed;
            return;
        }

        TypeDistributionCard.Visibility = Visibility.Visible;
        var totalBytes = grouped.Sum(g => g.Size);

        for (var i = 0; i < grouped.Count; i++)
        {
            var (cat, size) = grouped[i];
            CategoryStackedBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(size, GridUnitType.Star) });
            var seg = new Border
            {
                Background = CategoryVisuals.Color(cat),
                ToolTip = $"{cat}: {ByteFormatter.BytesToHuman(size)} ({size * 100.0 / totalBytes:N1}%)",
            };
            Grid.SetColumn(seg, i);
            CategoryStackedBar.Children.Add(seg);
        }

        foreach (var (cat, size) in grouped.Take(6))
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 2) };
            chip.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = CategoryVisuals.Color(cat),
                VerticalAlignment = VerticalAlignment.Center,
            });
            chip.Children.Add(new TextBlock
            {
                Text = $"{cat}: {ByteFormatter.BytesToHuman(size)} ({size * 100.0 / totalBytes:N0}%)",
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedTextBrush"),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            CategoryLegendPanel.Children.Add(chip);
        }
    }

    private void SortTypes(List<TypeRow> list)
    {
        Comparison<TypeRow> comparison = _sortTypeColumn switch
        {
            1 => (a, b) => string.Compare(a.ExtensionLabel, b.ExtensionLabel, StringComparison.OrdinalIgnoreCase),
            2 => (a, b) => string.Compare(a.Category, b.Category, StringComparison.OrdinalIgnoreCase),
            4 => (a, b) => a.Count.CompareTo(b.Count),
            _ => (a, b) => a.TotalSize.CompareTo(b.TotalSize),
        };

        list.Sort(comparison);
        if (!_sortTypeAsc)
            list.Reverse();
    }

    private void TypeHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader header || header.Role == GridViewColumnHeaderRole.Padding)
            return;

        var column = GetColumnIndex(ExtensionList, header);
        if (column < 0 || column == 0 || column == 5)
            return;

        if (_sortTypeColumn == column)
            _sortTypeAsc = !_sortTypeAsc;
        else
        {
            _sortTypeColumn = column;
            _sortTypeAsc = false;
        }

        PopulateTypes();
    }

    private static int GetColumnIndex(ListView list, GridViewColumnHeader header)
    {
        if (list.View is not GridView gridView || header.Column is null)
            return -1;
        return gridView.Columns.IndexOf(header.Column);
    }

    private static void UpdateHeaderArrows(ListView list, string[] baseHeaders, int sortColumn, bool ascending)
    {
        if (list.View is not GridView gridView)
            return;

        for (var i = 0; i < gridView.Columns.Count && i < baseHeaders.Length; i++)
        {
            var arrow = i == sortColumn ? (ascending ? "  \u25B2" : "  \u25BC") : string.Empty;
            gridView.Columns[i].Header = baseHeaders[i] + arrow;
        }
    }

    // ===================== WSL / Docker =====================

    private async void RefreshDisks_Click(object sender, RoutedEventArgs e) => await RefreshDisksAsync();

    private async Task RefreshDisksAsync()
    {
        RefreshDisksButton.IsEnabled = false;
        DiskSummaryLabel.Text = "Buscando discos virtuales...";
        try
        {
            _disks = await Task.Run(() => VirtualDiskDetector.Detect());
            RenderVirtualDisks();
            ElevateButton.Visibility = VirtualDiskCompactor.IsElevated() ? Visibility.Collapsed : Visibility.Visible;
            await RefreshWslMemoryAsync(_disks);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("VirtualDisks", ex);
            DiskSummaryLabel.Text = "Error al detectar discos virtuales.";
        }
        finally
        {
            RefreshDisksButton.IsEnabled = true;
        }
    }

    private void RenderVirtualDisks()
    {
        var rows = _disks.Select(d => new DiskRow(d)).ToList();
        Comparison<DiskRow> comparison = _sortDiskColumn switch
        {
            0 => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            1 => (a, b) => string.Compare(a.KindLabel, b.KindLabel, StringComparison.OrdinalIgnoreCase),
            3 => (a, b) => a.Modified.CompareTo(b.Modified),
            4 => (a, b) => string.Compare(a.State, b.State, StringComparison.OrdinalIgnoreCase),
            _ => (a, b) => a.SizeBytes.CompareTo(b.SizeBytes),
        };
        ApplySort(rows, comparison, _sortDiskAsc);

        VirtualDiskList.ItemsSource = rows;
        VirtualDiskList.Tag = rows.Count == 0 ? 1d : (double)rows.Max(r => r.SizeBytes);
        UpdateHeaderArrows(VirtualDiskList, DiskHeaders, _sortDiskColumn, _sortDiskAsc);

        var total = rows.Sum(r => r.SizeBytes);
        DiskSummaryLabel.Text = rows.Count == 0
            ? "No se encontraron discos virtuales."
            : $"{rows.Count} discos · {ByteFormatter.BytesToHuman(total)}";
        UpdateVirtualDiskButtons();
    }

    private void DiskHeader_Click(object sender, RoutedEventArgs e) =>
        HandleHeaderClick(VirtualDiskList, e, ref _sortDiskColumn, ref _sortDiskAsc, 0, 4, RenderVirtualDisks);

    private async Task RefreshWslMemoryAsync(IReadOnlyList<VirtualDiskInfo>? disks = null)
    {
        var memory = await Task.Run(() => SystemMemory.Capture(includeTopProcesses: true, topCount: 5));
        var anyWslRunning = disks?.Any(d => d.Kind == VirtualDiskKind.WslDistro && d.InUse) ?? memory.WslActive;
        _wslKnownActive = anyWslRunning || memory.WslActive;
        ShutdownWslButton.IsEnabled = _wslKnownActive;

        var vmmemText = memory.VmmemBytes > 0
            ? ByteFormatter.BytesToHuman(memory.VmmemBytes)
            : (anyWslRunning ? "activo" : "apagado");
        WslRamLabel.Text =
            $"RAM libre: {ByteFormatter.BytesToHuman(memory.AvailablePhysicalBytes)} / {ByteFormatter.BytesToHuman(memory.TotalPhysicalBytes)} · vmmem: {vmmemText}";

        if (IsVisible && WslDockerTab.IsSelected)
            RenderRamPanel(memory);
    }

    private async void ShutdownWsl_Click(object sender, RoutedEventArgs e)
    {
        var runningContainers = _containers.Count(c => c.IsRunning);
        var containerNote = runningContainers > 0
            ? $"\nHay {runningContainers} contenedor(es) corriendo que se detendrán."
            : string.Empty;
        var confirm = MessageBox.Show(
            $"Se detendrá WSL por completo para liberar la RAM de vmmem.{containerNote}\n\n¿Continuar?",
            "Apagar WSL", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
            return;

        ShutdownWslButton.IsEnabled = false;
        UpdateVirtualDiskButtons(busy: true);
        BeginOperation("Apagando WSL y liberando RAM...", 0);
        try
        {
            var before = await Task.Run(() => SystemMemory.Capture());
            var result = await Task.Run(() => WslCli.Shutdown());
            var after = await Task.Run(() => SystemMemory.Capture());
            var freedRam = Math.Max(0, after.AvailablePhysicalBytes - before.AvailablePhysicalBytes);

            EndOperation(
                result.Success
                    ? $"WSL apagado · RAM libre: {ByteFormatter.BytesToHuman(after.AvailablePhysicalBytes)} (+{ByteFormatter.BytesToHuman(freedRam)})"
                    : "No se pudo apagar WSL.",
                result.Success ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("ShutdownWsl", ex);
            EndOperation("Error al apagar WSL.", StatusKind.Error);
        }
        finally
        {
            await RefreshDisksAsync();
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
        }
    }

    private void VirtualDiskList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdateVirtualDiskButtons();
    }

    private void UpdateVirtualDiskButtons(bool busy = false)
    {
        if (busy)
        {
            CompactButton.IsEnabled = false;
            SparseButton.IsEnabled = false;
            RefreshDisksButton.IsEnabled = false;
            return;
        }

        RefreshDisksButton.IsEnabled = true;
        var row = VirtualDiskList.SelectedItem as DiskRow;
        CompactButton.IsEnabled = row?.CanCompact == true;
        SparseButton.IsEnabled = row?.IsWsl == true;

        CompactButton.ToolTip = row is null
            ? "Elegí un disco .vhdx de WSL, Docker o Hyper-V para compactar."
            : row.CanCompact
                ? "Detiene WSL y compacta el .vhdx para liberar el espacio que ya no se usa. Requiere administrador."
                : "Los discos de emuladores (.vmdk) se compactan desde el propio emulador, no con diskpart.";

        SparseButton.ToolTip = row?.IsWsl == true
            ? "Marca la distro WSL como dispersa para que libere espacio automáticamente al borrar datos."
            : "Disponible solo para distribuciones WSL.";
    }

    private async void CompactButton_Click(object sender, RoutedEventArgs e)
    {
        if (VirtualDiskList.SelectedItem is not DiskRow row)
        {
            MessageBox.Show("Elegí un disco de la lista.", "Compactar disco virtual");
            return;
        }

        if (!row.CanCompact)
        {
            MessageBox.Show(
                "Solo se pueden compactar discos .vhdx/.vhd (WSL, Docker o Hyper-V).\nPara discos de emuladores (.vmdk), liberá espacio desde el propio emulador.",
                "Compactar disco virtual", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!VirtualDiskCompactor.IsElevated())
        {
            var elevate = MessageBox.Show(
                "Compactar requiere permisos de administrador.\n¿Reiniciar la app como administrador?",
                "Compactar disco virtual", MessageBoxButton.YesNo);
            if (elevate == MessageBoxResult.Yes)
                RelaunchElevated();
            return;
        }

        var confirm = MessageBox.Show(
            $"Se detendrá WSL y se compactará:\n\n{row.Name}\n{row.Path}\n\nTamaño actual: {row.SizeHuman}\n\n¿Continuar? Puede tardar varios minutos.",
            "Compactar disco virtual", MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
            return;

        UpdateVirtualDiskButtons(busy: true);
        ScanButton.IsEnabled = false;
        DriveCombo.IsEnabled = false;
        BeginOperation($"Compactando {row.Name}...", 0);
        var progress = new Progress<string>(message =>
        {
            DiskSummaryLabel.Text = message;
            SetStatus($"{row.Name}: {message}", StatusKind.Busy);
        });
        try
        {
            var outcome = await Task.Run(() => VirtualDiskCompactor.Compact(row.Disk, progress));
            RefreshSelectedDriveFooter();
            EndOperation(
                outcome.Success
                    ? $"Compactado {row.Name}: {ByteFormatter.BytesToHuman(outcome.FreedBytes)} liberados ({ByteFormatter.BytesToHuman(outcome.BeforeBytes)} → {ByteFormatter.BytesToHuman(outcome.AfterBytes)})"
                    : $"No se pudo compactar {row.Name}.",
                outcome.Success ? StatusKind.Success : StatusKind.Warning);

            MessageBox.Show(
                outcome.Success
                    ? $"Listo. {ByteFormatter.BytesToHuman(outcome.FreedBytes)} liberados.\n{ByteFormatter.BytesToHuman(outcome.BeforeBytes)} → {ByteFormatter.BytesToHuman(outcome.AfterBytes)}"
                    : $"No se pudo compactar.\n{outcome.Message}",
                "Compactar disco virtual", MessageBoxButton.OK,
                outcome.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Compact", ex);
            EndOperation($"Error al compactar {row.Name}.", StatusKind.Error);
            MessageBox.Show($"Error al compactar:\n{ex.Message}", "Disk Space Monitor",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ScanButton.IsEnabled = true;
            DriveCombo.IsEnabled = true;
            await RefreshDisksAsync();
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
        }
    }

    private async void SparseButton_Click(object sender, RoutedEventArgs e)
    {
        if (VirtualDiskList.SelectedItem is not DiskRow row || !row.IsWsl)
        {
            MessageBox.Show("Elegí una distro WSL de la lista.", "Disco disperso");
            return;
        }

        var confirm = MessageBox.Show(
            $"Marcar '{row.Name}' como disco disperso:\nWSL recuperará espacio automáticamente al liberar datos.\n\n¿Continuar?",
            "Disco disperso", MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
            return;

        UpdateVirtualDiskButtons(busy: true);
        BeginOperation($"Configurando modo disperso en {row.Name}...", 0);
        try
        {
            var result = await Task.Run(() =>
            {
                WslCli.Shutdown();
                return WslCli.SetSparse(row.Name, true);
            });

            EndOperation(
                result.Success ? $"{row.Name} marcado como disperso." : $"No se pudo cambiar modo disperso en {row.Name}.",
                result.Success ? StatusKind.Success : StatusKind.Warning);
            MessageBox.Show(
                result.Success ? "Listo. La distro ahora es dispersa." : $"No se pudo cambiar:\n{(result.StandardError + "\n" + result.StandardOutput).Trim()}",
                "Disco disperso", MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Sparse", ex);
            EndOperation("Error al cambiar modo disperso.", StatusKind.Error);
        }
        finally
        {
            await RefreshDisksAsync();
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
        }
    }

    private void ElevateButton_Click(object sender, RoutedEventArgs e) => RelaunchElevated();

    private void RelaunchElevated()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
                return;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Elevate", ex);
            MessageBox.Show("No se pudo reiniciar como administrador.", "Disk Space Monitor");
        }
    }

    private async void DockerRefresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDockerAsync();
        await RefreshVolumesAsync();
    }

    private void DockerSubView_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;

        var showContainers = DockerContainersTab.IsChecked == true;
        var showVolumes = DockerVolumesTab.IsChecked == true;
        var showDf = DockerDfTab.IsChecked == true;

        DockerContainersView.Visibility = showContainers ? Visibility.Visible : Visibility.Collapsed;
        DockerVolumesView.Visibility = showVolumes ? Visibility.Visible : Visibility.Collapsed;
        DockerDfText.Visibility = showDf ? Visibility.Visible : Visibility.Collapsed;

        StartContainerButton.Visibility = showContainers ? Visibility.Visible : Visibility.Collapsed;
        StopContainerButton.Visibility = showContainers ? Visibility.Visible : Visibility.Collapsed;
        ShrinkSqlLogsButton.Visibility = showContainers ? Visibility.Visible : Visibility.Collapsed;
        RemoveVolumesButton.Visibility = showVolumes ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshDockerAsync()
    {
        DockerRefreshButton.IsEnabled = false;
        DockerPruneButton.IsEnabled = false;
        DockerStatusLabel.Text = "Consultando Docker...";
        try
        {
            var (available, text, ok, wslStopped, containers) = await Task.Run(() =>
            {
                if (!DockerCli.IsAvailable())
                {
                    var hasStoppedWsl = WslCli.ListDistros().Any(d => !d.IsRunning);
                    return (false, string.Empty, true, hasStoppedWsl, new List<DockerContainer>());
                }
                var usage = DockerCli.DiskUsage();
                var ps = DockerCli.ListContainers();
                return (true, (usage.StandardOutput + usage.StandardError).Trim(), usage.Success, false, ps);
            });

            _wslStoppedForDocker = wslStopped;
            _containers = containers;
            RenderContainers();
            StartWslButton.Visibility = wslStopped ? Visibility.Visible : Visibility.Collapsed;

            if (!available)
            {
                DockerStatusLabel.Text = wslStopped
                    ? "WSL está detenido: iniciá la distro para consultar Docker."
                    : "Docker no está disponible.";
                DockerDfText.Text = wslStopped
                    ? "Tu motor Docker corre dentro de WSL. Pulsá 'Iniciar WSL' para consultar contenedores, caché de build y volúmenes."
                    : "No se detectó Docker en Windows ni dentro de una distro WSL activa.";
                return;
            }

            DockerDfText.Text = text;
            var runningCount = _containers.Count(c => c.IsRunning);
            DockerStatusLabel.Text = ok
                ? $"{_containers.Count} contenedores ({runningCount} corriendo)"
                : "No se pudo consultar (¿motor detenido?).";
            DockerPruneButton.IsEnabled = ok;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("DockerDf", ex);
            DockerStatusLabel.Text = "Error al consultar Docker.";
        }
        finally
        {
            DockerRefreshButton.IsEnabled = true;
            UpdateContainerButtons();
        }
    }

    private void RenderContainers()
    {
        var rows = _containers.Select(c => new ContainerRow(c)).ToList();
        Comparison<ContainerRow> comparison = _sortContainerColumn switch
        {
            0 => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            1 => (a, b) => string.Compare(a.Image, b.Image, StringComparison.OrdinalIgnoreCase),
            3 => (a, b) => string.Compare(a.Status, b.Status, StringComparison.OrdinalIgnoreCase),
            _ => (a, b) => a.IsRunning.CompareTo(b.IsRunning),
        };
        ApplySort(rows, comparison, _sortContainerAsc);

        ContainerList.ItemsSource = rows;
        UpdateHeaderArrows(ContainerList, ContainerHeaders, _sortContainerColumn, _sortContainerAsc);
        DockerContainersTab.Content = $"Contenedores ({rows.Count})";
        ContainersEmptyLabel.Text = _wslStoppedForDocker
            ? "WSL está detenido. Pulsá 'Iniciar WSL' para ver tus contenedores."
            : "No hay contenedores en Docker.";
        ContainersEmptyLabel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateContainerButtons();
    }

    private void ContainerHeader_Click(object sender, RoutedEventArgs e) =>
        HandleHeaderClick(ContainerList, e, ref _sortContainerColumn, ref _sortContainerAsc, 0, 3, RenderContainers);

    private void ContainerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdateContainerButtons();
    }

    private void UpdateContainerButtons(bool busy = false)
    {
        if (busy)
        {
            StartContainerButton.IsEnabled = false;
            StopContainerButton.IsEnabled = false;
            ShrinkSqlLogsButton.IsEnabled = false;
            return;
        }

        var row = ContainerList.SelectedItem as ContainerRow;
        StartContainerButton.IsEnabled = row is { IsRunning: false };
        StopContainerButton.IsEnabled = row is { IsRunning: true };
        ShrinkSqlLogsButton.IsEnabled = row is { IsRunning: true, IsSqlServer: true };
    }

    private async void StartContainer_Click(object sender, RoutedEventArgs e)
    {
        if (ContainerList.SelectedItem is not ContainerRow row)
            return;

        UpdateContainerButtons(busy: true);
        BeginOperation($"Iniciando contenedor {row.Name}...", 0);
        try
        {
            var result = await Task.Run(() => DockerCli.StartContainer(row.Name));
            EndOperation(
                result.Success ? $"Contenedor {row.Name} iniciado." : $"No se pudo iniciar {row.Name}.",
                result.Success ? StatusKind.Success : StatusKind.Warning);
            if (!result.Success)
                MessageBox.Show((result.StandardError + "\n" + result.StandardOutput).Trim(), "Docker");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("StartContainer", ex);
            EndOperation($"Error al iniciar {row.Name}.", StatusKind.Error);
        }
        finally
        {
            await RefreshDisksAsync();
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
        }
    }

    private async void StopContainer_Click(object sender, RoutedEventArgs e)
    {
        if (ContainerList.SelectedItem is not ContainerRow row)
            return;

        UpdateContainerButtons(busy: true);
        BeginOperation($"Deteniendo contenedor {row.Name}...", 0);
        try
        {
            var result = await Task.Run(() => DockerCli.StopContainer(row.Name));
            EndOperation(
                result.Success ? $"Contenedor {row.Name} detenido." : $"No se pudo detener {row.Name}.",
                result.Success ? StatusKind.Success : StatusKind.Warning);
            if (!result.Success)
                MessageBox.Show((result.StandardError + "\n" + result.StandardOutput).Trim(), "Docker");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("StopContainer", ex);
            EndOperation($"Error al detener {row.Name}.", StatusKind.Error);
        }
        finally
        {
            await RefreshDisksAsync();
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
        }
    }

    private async void ShrinkSqlLogs_Click(object sender, RoutedEventArgs e)
    {
        if (ContainerList.SelectedItem is not ContainerRow row || !row.IsSqlServer || !row.IsRunning)
            return;

        UpdateContainerButtons(busy: true);
        BeginOperation($"Inspeccionando bases de datos en {row.Name}...", 0);
        try
        {
            var (ok, dbs, error) = await Task.Run(() => SqlDockerMaintenance.InspectDatabases(row.Name));
            if (!ok)
            {
                EndOperation($"No se pudo inspeccionar {row.Name}.", StatusKind.Warning);
                MessageBox.Show($"No se pudo conectar a SQL Server en '{row.Name}':\n{error}",
                    "Mantenimiento SQL Server", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var toShrink = dbs.Where(d => d.LogMb > 64).ToList();
            var totalLogMb = dbs.Sum(d => d.LogMb);
            if (toShrink.Count == 0)
            {
                EndOperation($"{row.Name}: todos los logs .ldf están ≤ 64 MB ({totalLogMb:N0} MB total).", StatusKind.Success);
                MessageBox.Show($"Los logs .ldf en '{row.Name}' ya están compactos ({totalLogMb:N0} MB en {dbs.Count} bases).",
                    "Mantenimiento SQL Server", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var preview = string.Join("\n", toShrink.Take(8).Select(d => $"• {d.DatabaseName} ({d.RecoveryModel}): {d.LogMb:N0} MB log"));
            var more = toShrink.Count > 8 ? $"\n… y {toShrink.Count - 8} base(s) más." : string.Empty;
            var confirm = MessageBox.Show(
                $"Se pasarán a RECOVERY SIMPLE y se encogerán a 64 MB los logs .ldf de {toShrink.Count} base(s) (total actual: {totalLogMb:N0} MB):\n\n{preview}{more}\n\nNo borra datos de tablas. ¿Continuar?",
                "Encoger logs SQL Server", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                EndOperation("Mantenimiento SQL Server cancelado.", StatusKind.Normal);
                return;
            }

            BeginOperation($"Encogiendo logs .ldf en {row.Name}...", 0);
            var outcome = await Task.Run(() => SqlDockerMaintenance.ShrinkLogs(row.Name));
            var savedMb = Math.Max(0, outcome.LogMbBefore - outcome.LogMbAfter);

            EndOperation(
                outcome.Success
                    ? $"SQL logs: {outcome.LogMbBefore:N0} MB → {outcome.LogMbAfter:N0} MB (-{savedMb:N0} MB)"
                    : $"Error al encoger logs en {row.Name}.",
                outcome.Success ? StatusKind.Success : StatusKind.Warning);

            MessageBox.Show(
                outcome.Success
                    ? $"Listo. Logs .ldf reducidos de {outcome.LogMbBefore:N0} MB a {outcome.LogMbAfter:N0} MB (liberados {savedMb:N0} MB internos).\n\nPara recuperar ese espacio en Windows, selecciona la distro WSL y pulsa 'Compactar seleccionado'."
                    : $"No se pudo completar:\n{outcome.Message}",
                "Mantenimiento SQL Server", MessageBoxButton.OK,
                outcome.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("ShrinkSqlLogs", ex);
            EndOperation("Error al encoger logs SQL.", StatusKind.Error);
        }
        finally
        {
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
            UpdateContainerButtons();
        }
    }

    private async void StartWsl_Click(object sender, RoutedEventArgs e)
    {
        StartWslButton.IsEnabled = false;
        DockerRefreshButton.IsEnabled = false;
        BeginOperation("Iniciando WSL...", 0);
        try
        {
            var result = await Task.Run(() =>
            {
                var distros = WslCli.ListDistros();
                var target = distros.FirstOrDefault(d => d.IsDefault)?.Name
                    ?? distros.FirstOrDefault()?.Name;
                return WslCli.Wake(target);
            });

            EndOperation(
                result.Success ? "WSL iniciado." : "No se pudo iniciar WSL.",
                result.Success ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("StartWsl", ex);
            EndOperation("Error al iniciar WSL.", StatusKind.Error);
        }
        finally
        {
            StartWslButton.IsEnabled = true;
            await RefreshDisksAsync();
            await RefreshDockerAsync();
            await RefreshVolumesAsync();
        }
    }

    private async void DockerPrune_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Se liberarán contenedores detenidos, imágenes colgantes, redes sin usar y caché de build.\n" +
            "No se tocan los volúmenes (datos de bases de datos).\n\n¿Continuar?",
            "Liberar espacio de Docker", MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
            return;

        DockerPruneButton.IsEnabled = false;
        DockerRefreshButton.IsEnabled = false;
        DockerStatusLabel.Text = "Liberando...";
        BeginOperation("Liberando caché y recursos sin uso de Docker...", 0);
        try
        {
            var result = await Task.Run(() => DockerCli.PruneUnused());
            DockerDfText.Text = (result.StandardOutput + result.StandardError).Trim();
            DockerStatusLabel.Text = result.Success ? "Listo." : "No se pudo completar.";
            RefreshSelectedDriveFooter();
            EndOperation(
                result.Success ? "Docker limpiado (volúmenes intactos)." : "Docker prune finalizó con advertencias.",
                result.Success ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("DockerPrune", ex);
            DockerStatusLabel.Text = "Error al liberar.";
            EndOperation("Error al liberar Docker.", StatusKind.Error);
        }
        finally
        {
            await RefreshDockerAsync();
            await RefreshDisksAsync();
            await RefreshVolumesAsync();
        }
    }

    // ===================== Bases de datos =====================

    private void RefreshDb_Click(object sender, RoutedEventArgs e) => ApplyDbFilter();

    private void DbFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready)
            ApplyDbFilter();
    }

    private void ApplyDbFilter()
    {
        if (_dbFiles.Count == 0 && _archiveHits.Count == 0)
        {
            DatabaseList.ItemsSource = null;
            DatabasesEmptyLabel.Text = "Escaneá una unidad para detectar backups, volcados y scripts SQL.";
            DatabasesEmptyLabel.Visibility = Visibility.Visible;
            DbSummaryLabel.Text = "Escaneá una unidad para listar archivos de bases de datos.";
            UpdateDbSelectionState();
            return;
        }

        var onlyDeletable = DbOnlyDeletableCheck.IsChecked == true;
        var minAgeDays = AgeOptions[Math.Max(0, DbAgeCombo.SelectedIndex)].Days;
        var extractedDupes = DbArtifacts.FindExtractedDuplicates(_dbFiles, _archiveFiles);

        var rows = _dbFiles.Select(f => new DbRow(
            f,
            detail: extractedDupes.TryGetValue(f.Path, out var archivePath)
                ? $"Comprimido al lado: {System.IO.Path.GetFileName(archivePath)}"
                : null)).ToList();
        rows.AddRange(_archiveHits.Select(h => new DbRow(
            new FileEntry(h.ArchivePath, h.ArchiveSize, h.LastWriteUtc),
            DbArtifacts.Archive(h.DbFileCount),
            BuildArchiveDetail(h))));

        rows = rows
            .Where(r => !onlyDeletable || r.Deletable)
            .Where(r => minAgeDays <= 0 || (DateTime.Now - r.Modified).TotalDays >= minAgeDays)
            .ToList();

        foreach (var row in rows)
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(DbRow.IsSelected))
                    UpdateDbSelectionState();
            };

        SortDbRows(rows);
        DatabaseList.ItemsSource = rows;
        DatabaseList.Tag = rows.Count == 0 ? 1d : (double)rows.Max(r => r.Size);
        DatabasesEmptyLabel.Text = "Ningún archivo coincide con el filtro actual.";
        DatabasesEmptyLabel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateHeaderArrows(DatabaseList, DbHeaders, _sortDbColumn, _sortDbAsc);
        if (DbSelectAllCheck.IsChecked == true)
            foreach (var row in rows)
                row.IsSelected = true;

        var total = rows.Sum(r => r.Size);
        var deletable = rows.Where(r => r.Deletable).Sum(r => r.Size);
        var dupeCount = rows.Count(r => !string.IsNullOrEmpty(r.Detail) && r.Detail.StartsWith("Comprimido al lado:", StringComparison.OrdinalIgnoreCase));
        var dupeNote = dupeCount > 0 ? $" · {dupeCount:N0} con comprimido al lado" : string.Empty;
        DbSummaryLabel.Text =
            $"{rows.Count:N0} archivos · {ByteFormatter.BytesToHuman(total)} · borrables {ByteFormatter.BytesToHuman(deletable)}{dupeNote}";
        UpdateDbSelectionState();
    }

    private void DbPermanentCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        DeleteDbButton.Style = (Style)FindResource(DbPermanentCheck.IsChecked == true ? "DangerButton" : "PrimaryButton");
    }

    private void UpdateDbSelectionState()
    {
        var selected = (DatabaseList.ItemsSource as IEnumerable<DbRow>)?
            .Where(r => r.IsSelected && r.Deletable)
            .ToList();

        if (selected is null || selected.Count == 0)
        {
            DeleteDbButton.IsEnabled = false;
            DeleteDbButton.Content = "Borrar seleccionados";
            return;
        }

        DeleteDbButton.IsEnabled = true;
        var bytes = selected.Sum(r => r.Size);
        DeleteDbButton.Content = $"Borrar seleccionados ({selected.Count} · {ByteFormatter.BytesToHuman(bytes)})";
    }

    private void SortDbRows(List<DbRow> rows)
    {
        Comparison<DbRow> comparison = _sortDbColumn switch
        {
            1 => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            2 => (a, b) => string.Compare(a.KindLabel, b.KindLabel, StringComparison.OrdinalIgnoreCase),
            3 => (a, b) => a.Classification.Risk.CompareTo(b.Classification.Risk),
            5 => (a, b) => a.Modified.CompareTo(b.Modified),
            _ => (a, b) => a.Size.CompareTo(b.Size),
        };

        rows.Sort(comparison);
        if (!_sortDbAsc)
            rows.Reverse();
    }

    private void DbHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader header || header.Role == GridViewColumnHeaderRole.Padding)
            return;

        var column = GetColumnIndex(DatabaseList, header);
        if (column < 1 || column > 5)
            return;

        if (_sortDbColumn == column)
            _sortDbAsc = !_sortDbAsc;
        else
        {
            _sortDbColumn = column;
            _sortDbAsc = false;
        }

        ApplyDbFilter();
    }

    private void DbSelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || DatabaseList.ItemsSource is not IEnumerable<DbRow> rows)
            return;

        var value = DbSelectAllCheck.IsChecked == true;
        foreach (var row in rows)
            row.IsSelected = value;
    }

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        var section = (sender as Button)?.Tag as string;
        HelpWindow.Show(this, string.IsNullOrEmpty(section) ? null : section);
    }

    private void ShowAdminNoticeIfNeeded()
    {
        if (!VirtualDiskCompactor.IsElevated())
            return;

        _settings = AppSettings.Load(_settingsPath);
        if (_settings.AdminNoticeShown)
            return;

        var notice = new NoticeWindow { Owner = this };
        notice.ShowDialog();

        if (notice.DontShowAgain)
        {
            _settings.AdminNoticeShown = true;
            try
            {
                AppSettings.Save(_settingsPath, _settings);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Settings", ex);
            }
        }
    }

    private static string BuildArchiveDetail(ArchiveDbHit hit)
    {
        var names = string.Join(", ", hit.DbNames.Take(3));
        var more = hit.DbNames.Count > 3 ? $" y {hit.DbNames.Count - 3} más" : string.Empty;
        return $"Contiene {hit.DbFileCount} archivo(s) de BD ({ByteFormatter.BytesToHuman(hit.DbUncompressedBytes)}): {names}{more}";
    }

    private async void AnalyzeArchives_Click(object sender, RoutedEventArgs e) => await AnalyzeArchivesAsync();

    private async Task AnalyzeArchivesAsync()
    {
        if (_archiveFiles.Count == 0)
        {
            MessageBox.Show("Escaneá una unidad primero (o no se encontraron comprimidos).", "Comprimidos con BD");
            return;
        }

        AnalyzeArchivesButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;
        BeginOperation($"Analizando {_archiveFiles.Count:N0} comprimidos...", _archiveFiles.Count);

        var progress = new Progress<ArchiveScanProgress>(p =>
        {
            ScanProgressBar.IsIndeterminate = false;
            ScanProgressBar.Maximum = Math.Max(1, p.Total);
            ScanProgressBar.Value = Math.Min(p.Done, p.Total);
            SetStatus(
                $"Analizando comprimidos {Math.Min(p.Done + 1, p.Total):N0}/{p.Total:N0} · {System.IO.Path.GetFileName(p.CurrentPath)}",
                StatusKind.Busy);
        });

        try
        {
            var paths = _archiveFiles.Select(f => f.Path).ToList();
            _archiveHits = await Task.Run(() => ArchiveInspector.Scan(paths, progress, token));
            ApplyDbFilter();

            var total = _archiveHits.Sum(h => h.ArchiveSize);
            EndOperation(
                token.IsCancellationRequested
                    ? $"Cancelado. {_archiveHits.Count:N0} comprimidos con BD"
                    : $"{_archiveHits.Count:N0} comprimidos con BD · {ByteFormatter.BytesToHuman(total)}",
                _archiveHits.Count > 0 ? StatusKind.Success : StatusKind.Warning);

            if (_archiveHits.Count == 0 && ArchiveInspector.FindUnRar() is null)
                SetStatus("No hay coincidencias. Para leer .rar hace falta UnRAR.exe (WinRAR) o 7-Zip.", StatusKind.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("AnalyzeArchives", ex);
            SetStatus("Error al analizar comprimidos.", StatusKind.Error);
        }
        finally
        {
            AnalyzeArchivesButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
        }
    }

    private async void DeleteDb_Click(object sender, RoutedEventArgs e)
    {
        var selected = (DatabaseList.ItemsSource as IEnumerable<DbRow>)?
            .Where(r => r.IsSelected)
            .ToList() ?? new List<DbRow>();

        if (selected.Count == 0)
        {
            MessageBox.Show("Marcá los archivos que querés borrar.", "Bases de datos");
            return;
        }

        var blocked = selected.Where(r => !r.Deletable).ToList();
        var deletable = selected.Where(r => r.Deletable).ToList();
        if (deletable.Count == 0)
        {
            MessageBox.Show("Los archivos elegidos son datos en vivo (no borrables).", "Bases de datos",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var total = deletable.Sum(r => r.Size);
        var permanent = DbPermanentCheck.IsChecked == true;
        var warning = blocked.Count > 0 ? $"\n\nSe omitirán {blocked.Count} datos en vivo." : string.Empty;
        var confirm = MessageBox.Show(
            permanent
                ? $"Se borrarán DEFINITIVAMENTE (no van a la Papelera) {deletable.Count} archivos ({ByteFormatter.BytesToHuman(total)}).{warning}\n\n¿Continuar?"
                : $"Se enviarán a la Papelera {deletable.Count} archivos ({ByteFormatter.BytesToHuman(total)}).{warning}\n\n¿Continuar?",
            "Borrar archivos de base de datos", MessageBoxButton.YesNo,
            permanent ? MessageBoxImage.Warning : MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
            return;

        var action = permanent ? CleanupAction.Permanent : CleanupAction.RecycleBin;
        var candidates = deletable
            .Select(r => new CleanupCandidate("Base de datos", r.Path, r.Size, DateTime.UtcNow, false, action, false))
            .ToList();

        DeleteDbButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;
        BeginOperation($"Borrando {candidates.Count:N0} archivos...", candidates.Count);

        var progress = new Progress<CleanupProgress>(ReportCleanupProgress);
        try
        {
            var execution = await Task.Run(() => CleanupPlanner.Execute(candidates, progress, token));

            _dbFiles.RemoveAll(f => !File.Exists(f.Path));
            _archiveHits.RemoveAll(h => !File.Exists(h.ArchivePath));
            ApplyDbFilter();
            RefreshSelectedDriveFooter();
            await TrimMemoryAsync();
            await RefreshCleanupSizesAsync();

            var verb = permanent ? "borrados" : "enviados a la Papelera";
            var summary = $"{execution.Deleted:N0} {verb} · {execution.Failed:N0} omitidos · {ByteFormatter.BytesToHuman(execution.CandidateBytes)}";
            EndOperation(
                token.IsCancellationRequested ? $"Cancelado. {summary}" : summary,
                execution.Failed == 0 ? StatusKind.Success : StatusKind.Warning);

            if (execution.Failed > 0)
            {
                MessageBox.Show(
                    $"No se pudieron borrar {execution.Failed:N0} elementos (en uso o sin permiso).",
                    "Bases de datos", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("DeleteDb", ex);
            SetStatus("Error al borrar.", StatusKind.Error);
        }
        finally
        {
            DeleteDbButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
        }
    }

    private async Task RefreshVolumesAsync()
    {
        try
        {
            _volumes = await Task.Run(() => DockerCli.Volumes());
            RenderVolumes();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("DockerVolumes", ex);
        }
    }

    private void RenderVolumes()
    {
        var rows = _volumes.Select(v => new VolumeRow(v)).ToList();
        SortVolumeRows(rows);
        VolumeList.ItemsSource = rows;
        VolumeList.Tag = rows.Count == 0 ? 1d : (double)rows.Max(v => v.SizeBytes);
        VolumesEmptyLabel.Text = _wslStoppedForDocker
            ? "WSL está detenido. Iniciá WSL para ver los volúmenes de Docker."
            : "No se encontraron volúmenes de Docker.";
        VolumesEmptyLabel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateHeaderArrows(VolumeList, VolumeHeaders, _sortVolumeColumn, _sortVolumeAsc);

        var unused = rows.Where(v => !v.InUse).ToList();
        RemoveVolumesButton.IsEnabled = unused.Count > 0;
        DockerVolumesTab.Content = unused.Count > 0
            ? $"Volúmenes ({rows.Count} · {unused.Count} sin uso)"
            : $"Volúmenes ({rows.Count})";
    }

    private void SortVolumeRows(List<VolumeRow> rows)
    {
        Comparison<VolumeRow> comparison = _sortVolumeColumn switch
        {
            0 => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            1 => (a, b) => a.InUse.CompareTo(b.InUse),
            _ => (a, b) => a.SizeBytes.CompareTo(b.SizeBytes),
        };

        rows.Sort(comparison);
        if (!_sortVolumeAsc)
            rows.Reverse();
    }

    private void VolumeHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader header || header.Role == GridViewColumnHeaderRole.Padding)
            return;

        var column = GetColumnIndex(VolumeList, header);
        if (column < 0 || column > 2)
            return;

        if (_sortVolumeColumn == column)
            _sortVolumeAsc = !_sortVolumeAsc;
        else
        {
            _sortVolumeColumn = column;
            _sortVolumeAsc = false;
        }

        RenderVolumes();
    }

    private async void RemoveVolumes_Click(object sender, RoutedEventArgs e)
    {
        var unused = _volumes.Where(v => !v.InUse).ToList();

        if (unused.Count == 0)
        {
            MessageBox.Show("No hay volúmenes sin uso para eliminar.", "Docker");
            return;
        }

        var total = unused.Sum(v => v.SizeBytes);
        var names = string.Join("\n", unused.Select(v => "• " + v.Name));
        var confirm = MessageBox.Show(
            $"Se eliminarán DEFINITIVAMENTE {unused.Count} volúmenes sin uso ({ByteFormatter.BytesToHuman(total)}):\n\n{names}\n\n¿Continuar?",
            "Eliminar volúmenes sin uso", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
            return;

        RemoveVolumesButton.IsEnabled = false;
        BeginOperation($"Eliminando {unused.Count} volúmenes sin uso...", 0);
        try
        {
            int removed = 0;
            int failed = 0;
            foreach (var row in unused)
            {
                var result = await Task.Run(() => DockerCli.RemoveVolume(row.Name));
                if (result.Success)
                    removed++;
                else
                    failed++;
            }
            RefreshSelectedDriveFooter();
            EndOperation(
                $"Volúmenes: {removed} eliminados, {failed} fallidos.",
                failed == 0 ? StatusKind.Success : StatusKind.Warning);
            MessageBox.Show($"Listo. {removed} volúmenes eliminados, {failed} fallidos.", "Docker");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("RemoveVolumes", ex);
            EndOperation("Error al eliminar volúmenes.", StatusKind.Error);
        }
        finally
        {
            await RefreshVolumesAsync();
            await RefreshDockerAsync();
            await RefreshDisksAsync();
        }
    }

    // ===================== Reglas de limpieza =====================

    private void RefreshRules_Click(object sender, RoutedEventArgs e) => LoadRules();

    private void LoadRules()
    {
        CleanupRuleStore.EnsureFile(_rulesPath);
        _cleanupRules = CleanupRuleStore.Load(_rulesPath);
        RenderRules();
    }

    private void RenderRules()
    {
        var rows = _cleanupRules.Select(r => new RuleRow(r)).ToList();
        foreach (var row in rows)
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(RuleRow.Enabled))
                    SaveRules();
            };

        Comparison<RuleRow> comparison = _sortRuleColumn switch
        {
            0 => (a, b) => a.Enabled.CompareTo(b.Enabled),
            2 => (a, b) => string.Compare(a.TargetPath, b.TargetPath, StringComparison.OrdinalIgnoreCase),
            3 => (a, b) => string.Compare(a.Pattern, b.Pattern, StringComparison.OrdinalIgnoreCase),
            4 => (a, b) => a.Rule.MinAgeDays.CompareTo(b.Rule.MinAgeDays),
            5 => (a, b) => string.Compare(a.ActionLabel, b.ActionLabel, StringComparison.OrdinalIgnoreCase),
            6 => (a, b) => a.Rule.RequiresAdmin.CompareTo(b.Rule.RequiresAdmin),
            _ => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
        };
        ApplySort(rows, comparison, _sortRuleAsc);
        RuleList.ItemsSource = rows;
        UpdateHeaderArrows(RuleList, RuleHeaders, _sortRuleColumn, _sortRuleAsc);
    }

    private void RuleHeader_Click(object sender, RoutedEventArgs e) =>
        HandleHeaderClick(RuleList, e, ref _sortRuleColumn, ref _sortRuleAsc, 0, 6, RenderRules);

    private void SaveRules()
    {
        try
        {
            CleanupRuleStore.Save(_rulesPath, _cleanupRules);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("SaveRules", ex);
        }
    }

    private async void AnalyzeRules_Click(object sender, RoutedEventArgs e) => await AnalyzeRulesAsync();

    private async Task AnalyzeRulesAsync()
    {
        AnalyzeRulesButton.IsEnabled = false;
        ExecuteRulesButton.IsEnabled = false;
        RuleSummaryLabel.Text = "Analizando...";
        BeginOperation("Analizando reglas de limpieza...", 0);
        try
        {
            _cleanupRules = CleanupRuleStore.Load(_rulesPath);
            var progress = new Progress<string>(message =>
            {
                RuleSummaryLabel.Text = message;
                SetStatus(message, StatusKind.Busy);
            });
            _cleanupCandidates = await Task.Run(() => CleanupPlanner.Plan(_cleanupRules, progress));
            RenderCandidates();
            EndOperation(
                _cleanupCandidates.Count == 0
                    ? "Reglas analizadas: nada por limpiar."
                    : $"Reglas analizadas: {_cleanupCandidates.Count:N0} elementos ({ByteFormatter.BytesToHuman(_cleanupCandidates.Sum(c => c.SizeBytes))})",
                StatusKind.Success);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("AnalyzeRules", ex);
            RuleSummaryLabel.Text = "Error al analizar las reglas.";
            EndOperation("Error al analizar las reglas.", StatusKind.Error);
        }
        finally
        {
            AnalyzeRulesButton.IsEnabled = true;
        }
    }

    private void RenderCandidates()
    {
        var rows = _cleanupCandidates.Select(c => new CandidateRow(c)).ToList();
        Comparison<CandidateRow> comparison = _sortCandidateColumn switch
        {
            0 => (a, b) => string.Compare(a.RuleName, b.RuleName, StringComparison.OrdinalIgnoreCase),
            1 => (a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase),
            3 => (a, b) => a.Modified.CompareTo(b.Modified),
            4 => (a, b) => string.Compare(a.ActionLabel, b.ActionLabel, StringComparison.OrdinalIgnoreCase),
            _ => (a, b) => a.SizeBytes.CompareTo(b.SizeBytes),
        };
        ApplySort(rows, comparison, _sortCandidateAsc);

        CandidateList.ItemsSource = rows;
        CandidateList.Tag = rows.Count == 0 ? 1d : (double)rows.Max(r => r.SizeBytes);
        UpdateHeaderArrows(CandidateList, CandidateHeaders, _sortCandidateColumn, _sortCandidateAsc);
        CandidatesEmptyLabel.Text = "No hay elementos coincidentes con las reglas activas.";
        CandidatesEmptyLabel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExecuteRulesButton.IsEnabled = rows.Count > 0;

        var total = rows.Sum(r => r.SizeBytes);
        RuleSummaryLabel.Text = rows.Count == 0
            ? "No hay nada para borrar con las reglas activas."
            : $"{rows.Count:N0} elementos · {ByteFormatter.BytesToHuman(total)} a liberar";
    }

    private void CandidateHeader_Click(object sender, RoutedEventArgs e) =>
        HandleHeaderClick(CandidateList, e, ref _sortCandidateColumn, ref _sortCandidateAsc, 0, 4, RenderCandidates);

    private async void ExecuteRules_Click(object sender, RoutedEventArgs e)
    {
        if (_cleanupCandidates.Count == 0)
        {
            MessageBox.Show("Primero presioná Analizar para ver qué se borraría.", "Reglas");
            return;
        }

        var total = _cleanupCandidates.Sum(c => c.SizeBytes);
        var permanent = _cleanupCandidates.Count(c => c.Action == CleanupAction.Permanent);
        var requiresAdmin = _cleanupCandidates.Any(c => c.RequiresAdmin);
        var adminNote = requiresAdmin && !VirtualDiskCompactor.IsElevated()
            ? "\n\nAlgunas reglas requieren administrador: esos elementos se van a omitir."
            : string.Empty;

        var confirm = MessageBox.Show(
            $"Se procesarán {_cleanupCandidates.Count:N0} elementos ({ByteFormatter.BytesToHuman(total)}).\n" +
            $"{permanent:N0} con borrado permanente (definitivo).{adminNote}\n\n¿Continuar?",
            "Ejecutar limpieza", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
            return;

        ExecuteRulesButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;
        try
        {
            var roots = _cleanupCandidates
                .Select(c => System.IO.Path.GetPathRoot(c.Path))
                .Where(r => !string.IsNullOrEmpty(r))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            long FreeSum() => roots.Sum(root => Scanner.GetDriveSpace(root!)?.FreeBytes ?? 0);

            var before = await Task.Run(FreeSum);
            var toDelete = _cleanupCandidates.ToList();
            BeginOperation($"Borrando {toDelete.Count:N0} elementos...", toDelete.Count);

            var progress = new Progress<CleanupProgress>(p =>
            {
                RuleSummaryLabel.Text = $"Borrando {Math.Min(p.Done + 1, p.Total):N0}/{p.Total:N0}...";
                ReportCleanupProgress(p);
            });
            var execution = await Task.Run(() => CleanupPlanner.Execute(toDelete, progress, token));
            var after = await Task.Run(FreeSum);
            var realFreed = Math.Max(0, after - before);

            _cleanupCandidates = new List<CleanupCandidate>();
            RenderCandidates();
            RefreshSelectedDriveFooter();
            await RefreshCleanupSizesAsync();

            var summary = $"{execution.Deleted:N0} borrados · {execution.Failed:N0} omitidos · liberados {ByteFormatter.BytesToHuman(realFreed)}";
            EndOperation(
                token.IsCancellationRequested ? $"Cancelado. {summary}" : summary,
                execution.Failed == 0 ? StatusKind.Success : StatusKind.Warning);

            if (execution.Failed > 0)
            {
                MessageBox.Show(
                    $"No se pudieron borrar {execution.Failed:N0} elementos (en uso o sin permiso).",
                    "Reglas", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("ExecuteRules", ex);
            SetStatus("Error al ejecutar las reglas.", StatusKind.Error);
        }
        finally
        {
            ExecuteRulesButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
        }
    }

    private void OpenRules_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CleanupRuleStore.EnsureFile(_rulesPath);
            Process.Start(new ProcessStartInfo(_rulesPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorLog.Write("OpenRules", ex);
            MessageBox.Show("No se pudo abrir el archivo de reglas.", "Reglas");
        }
    }

    private void MergeRules_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var added = CleanupRuleStore.MergeMissingDefaults(_rulesPath);
            LoadRules();
            RuleSummaryLabel.Text = added > 0
                ? $"Se agregaron {added} reglas recomendadas. Presioná Analizar para revisar."
                : "Ya tenés todas las reglas recomendadas.";
        }
        catch (Exception ex)
        {
            ErrorLog.Write("MergeRules", ex);
            MessageBox.Show("No se pudieron agregar las reglas recomendadas.", "Reglas");
        }
    }

    private void UpdateGrowthSnapshot(string root, ScanResult result)
    {
        if (result.Cancelled)
        {
            GrowthSummaryLabel.Text = "Escaneo cancelado (no se guardó snapshot).";
            GrowthSummaryLabel.ToolTip = null;
            return;
        }

        try
        {
            var snapshotPath = ScanSnapshotStore.PathForDrive(root);
            var previous = ScanSnapshotStore.Load(snapshotPath);
            var growths = ScanSnapshotStore.Compare(previous, result.SizeMap, root);

            var current = ScanSnapshotStore.Capture(root, result.TotalBytes, result.SizeMap);
            ScanSnapshotStore.Save(snapshotPath, current);

            if (previous is null)
            {
                GrowthSummaryLabel.Text = "Snapshot inicial guardado. En el próximo escaneo verás qué carpetas crecieron.";
                GrowthSummaryLabel.ToolTip = null;
                return;
            }

            var since = previous.CapturedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            if (growths.Count == 0)
            {
                GrowthSummaryLabel.Text = $"Sin crecimientos ≥ 50 MB desde {since}.";
                GrowthSummaryLabel.ToolTip = null;
                return;
            }

            var summaryItems = string.Join(" · ", growths.Take(3).Select(g =>
                $"{System.IO.Path.GetFileName(g.Path.TrimEnd(System.IO.Path.DirectorySeparatorChar))} (+{ByteFormatter.BytesToHuman(g.DeltaBytes)})"));
            GrowthSummaryLabel.Text = $"Crecimiento vs {since}: {summaryItems}";
            GrowthSummaryLabel.ToolTip = string.Join("\n", growths.Select(g =>
                $"{g.Path}: +{ByteFormatter.BytesToHuman(g.DeltaBytes)} ({ByteFormatter.BytesToHuman(g.PreviousBytes)} → {ByteFormatter.BytesToHuman(g.CurrentBytes)})"));
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Snapshot", ex);
        }
    }

    // ===================== Limpieza rápida =====================

    private void BuildCleanupPanel()
    {
        foreach (var category in Cleaner.GetTempCategories())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            var checkBox = new CheckBox { IsChecked = category.DefaultChecked, VerticalAlignment = VerticalAlignment.Center };
            checkBox.Checked += (_, _) => UpdateQuickCleanButton();
            checkBox.Unchecked += (_, _) => UpdateQuickCleanButton();
            var nameLabel = new TextBlock { Text = category.Name, Width = 280, VerticalAlignment = VerticalAlignment.Center };
            var sizeLabel = new TextBlock
            {
                Text = "Calculando...",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("SubTextBrush"),
            };

            row.Children.Add(checkBox);
            row.Children.Add(nameLabel);
            row.Children.Add(sizeLabel);
            CleanupPanel.Children.Insert(CleanupPanel.Children.Count - 1, row);

            _categoryRows.Add((category, checkBox, sizeLabel, 0L));
        }

        var recycleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        _recycleCheckBox = new CheckBox { IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        _recycleCheckBox.Checked += (_, _) => UpdateQuickCleanButton();
        _recycleCheckBox.Unchecked += (_, _) => UpdateQuickCleanButton();
        var recycleNameLabel = new TextBlock { Text = "Papelera de reciclaje", Width = 280, VerticalAlignment = VerticalAlignment.Center };
        _recycleSizeLabel = new TextBlock
        {
            Text = "Calculando...",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("SubTextBrush"),
        };

        recycleRow.Children.Add(_recycleCheckBox);
        recycleRow.Children.Add(recycleNameLabel);
        recycleRow.Children.Add(_recycleSizeLabel);
        CleanupPanel.Children.Insert(CleanupPanel.Children.Count - 1, recycleRow);

        _ = RefreshCleanupSizesAsync();
    }

    private void UpdateQuickCleanButton()
    {
        if (!_ready)
            return;

        long selectedBytes = 0;
        var anyChecked = false;
        foreach (var row in _categoryRows)
        {
            if (row.CheckBox.IsChecked == true)
            {
                anyChecked = true;
                selectedBytes += row.LastSizeBytes;
            }
        }

        if (_recycleCheckBox.IsChecked == true)
        {
            anyChecked = true;
            selectedBytes += _recycleLastBytes;
        }

        CleanButton.IsEnabled = anyChecked && selectedBytes > 0;
        CleanButton.Content = selectedBytes > 0
            ? $"Limpiar seleccionados (~{ByteFormatter.BytesToHuman(selectedBytes)})"
            : "Limpiar seleccionados";
    }

    private async Task RefreshCleanupSizesAsync()
    {
        if (_cleanupRefreshing)
            return;

        _cleanupRefreshing = true;
        try
        {
            foreach (var (_, _, sizeLabel, _) in _categoryRows)
                sizeLabel.Text = "Calculando...";
            _recycleSizeLabel.Text = "Calculando...";

            var (categorySizes, recycleSize) = await Task.Run(() =>
            {
                var sizes = _categoryRows.Select(row => Cleaner.CategorySize(row.Category)).ToList();
                return (sizes, RecycleBin.GetSize());
            });

            for (var i = 0; i < _categoryRows.Count; i++)
            {
                var entry = _categoryRows[i];
                _categoryRows[i] = (entry.Category, entry.CheckBox, entry.SizeLabel, categorySizes[i]);
                entry.SizeLabel.Text = ByteFormatter.BytesToHuman(categorySizes[i]);
            }
            _recycleLastBytes = recycleSize;
            _recycleSizeLabel.Text = ByteFormatter.BytesToHuman(recycleSize);
            UpdateQuickCleanButton();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("CleanupSizes", ex);
            foreach (var (_, _, sizeLabel, _) in _categoryRows)
                sizeLabel.Text = "Error";
            _recycleSizeLabel.Text = "Error";
        }
        finally
        {
            _cleanupRefreshing = false;
        }
    }

    private async void RefreshCleanup_Click(object sender, RoutedEventArgs e) => await RefreshCleanupSizesAsync();

    private async void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
            return;

        if (CleanupTab.IsSelected)
            await RefreshCleanupSizesAsync();
        else if (WslDockerTab.IsSelected)
            await RefreshWslMemoryAsync();
    }

    // ===================== Proyectos (node_modules, bin, obj, .venv...) =====================

    private void BrowseProjects_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Elegí la carpeta de proyectos a analizar",
            InitialDirectory = Directory.Exists(ProjectRootBox.Text) ? ProjectRootBox.Text : null,
        };
        if (dialog.ShowDialog(this) == true)
            ProjectRootBox.Text = dialog.FolderName;
    }

    private async void ScanProjects_Click(object sender, RoutedEventArgs e)
    {
        var root = ProjectRootBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            MessageBox.Show("Elegí una carpeta válida para analizar.", "Proyectos");
            return;
        }

        ScanProjectsButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        DeleteProjectsButton.IsEnabled = false;
        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;
        BeginOperation($"Buscando artefactos en {root}...", 0);

        var progress = new Progress<string>(msg =>
        {
            ProjectSummaryLabel.Text = msg;
            SetStatus(msg, StatusKind.Busy);
        });

        try
        {
            _projectArtifacts = await ProjectArtifactScanner.ScanAsync(root, token, progress);
            ApplyProjectFilter();
            var total = _projectArtifacts.Sum(a => a.SizeBytes);
            EndOperation(
                token.IsCancellationRequested
                    ? $"Cancelado · {_projectArtifacts.Count:N0} carpetas encontradas"
                    : $"Proyectos: {_projectArtifacts.Count:N0} carpetas regenerables ({ByteFormatter.BytesToHuman(total)})",
                token.IsCancellationRequested ? StatusKind.Warning : StatusKind.Success);
        }
        catch (OperationCanceledException)
        {
            EndOperation("Búsqueda de proyectos cancelada.", StatusKind.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("ScanProjects", ex);
            EndOperation("Error al escanear proyectos.", StatusKind.Error);
        }
        finally
        {
            ScanProjectsButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
        }
    }

    private void ProjectFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            ApplyProjectFilter();
    }

    private void ApplyProjectFilter()
    {
        var minAgeDays = ProjectAgeCombo.SelectedIndex switch
        {
            1 => 14,
            2 => 30,
            3 => 90,
            _ => 0,
        };

        var filtered = _projectArtifacts
            .Where(a => minAgeDays <= 0 || (DateTime.UtcNow - a.LastWriteUtc).TotalDays >= minAgeDays)
            .Select(a => new ProjectArtifactRow(a))
            .ToList();

        foreach (var row in filtered)
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ProjectArtifactRow.IsSelected))
                    UpdateProjectSelectionState();
            };

        if (ProjectSelectAllCheck.IsChecked == true)
            foreach (var row in filtered)
                row.IsSelected = true;

        Comparison<ProjectArtifactRow> comparison = _sortProjectColumn switch
        {
            1 => (a, b) => string.Compare(a.ProjectName, b.ProjectName, StringComparison.OrdinalIgnoreCase),
            2 => (a, b) => string.Compare(a.Kind, b.Kind, StringComparison.OrdinalIgnoreCase),
            3 => (a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase),
            5 => (a, b) => a.Modified.CompareTo(b.Modified),
            _ => (a, b) => a.SizeBytes.CompareTo(b.SizeBytes),
        };
        ApplySort(filtered, comparison, _sortProjectAsc);

        ProjectArtifactList.ItemsSource = filtered;
        ProjectArtifactList.Tag = filtered.Count == 0 ? 1d : (double)filtered.Max(r => r.SizeBytes);
        UpdateHeaderArrows(ProjectArtifactList, ProjectHeaders, _sortProjectColumn, _sortProjectAsc);
        ProjectsEmptyLabel.Text = _projectArtifacts.Count == 0
            ? "Elegí tu carpeta de proyectos y presioná Analizar para encontrar node_modules, bin, obj, target o .venv."
            : "Ningún artefacto coincide con esa antigüedad.";
        ProjectsEmptyLabel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var total = filtered.Sum(r => r.SizeBytes);
        ProjectSummaryLabel.Text = filtered.Count == 0
            ? "Sin resultados"
            : $"{filtered.Count:N0} carpetas · {ByteFormatter.BytesToHuman(total)} recuperables";
        UpdateProjectSelectionState();
    }

    private void ProjectHeader_Click(object sender, RoutedEventArgs e) =>
        HandleHeaderClick(ProjectArtifactList, e, ref _sortProjectColumn, ref _sortProjectAsc, 1, 5, ApplyProjectFilter);

    private void ProjectPermanentCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        DeleteProjectsButton.Style = (Style)FindResource(ProjectPermanentCheck.IsChecked == true ? "DangerButton" : "PrimaryButton");
    }

    private void ProjectSelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || ProjectArtifactList.ItemsSource is not IEnumerable<ProjectArtifactRow> rows)
            return;

        var value = ProjectSelectAllCheck.IsChecked == true;
        foreach (var row in rows)
            row.IsSelected = value;
    }

    private void UpdateProjectSelectionState()
    {
        var selected = (ProjectArtifactList.ItemsSource as IEnumerable<ProjectArtifactRow>)?
            .Where(r => r.IsSelected)
            .ToList();

        if (selected is null || selected.Count == 0)
        {
            DeleteProjectsButton.IsEnabled = false;
            DeleteProjectsButton.Content = "Borrar seleccionados";
            return;
        }

        DeleteProjectsButton.IsEnabled = true;
        DeleteProjectsButton.Content = $"Borrar seleccionados ({selected.Count} · {ByteFormatter.BytesToHuman(selected.Sum(r => r.SizeBytes))})";
    }

    private async void DeleteProjects_Click(object sender, RoutedEventArgs e)
    {
        var selected = (ProjectArtifactList.ItemsSource as IEnumerable<ProjectArtifactRow>)?
            .Where(r => r.IsSelected)
            .ToList() ?? new List<ProjectArtifactRow>();

        if (selected.Count == 0)
            return;

        var total = selected.Sum(r => r.SizeBytes);
        var permanent = ProjectPermanentCheck.IsChecked == true;
        var confirm = MessageBox.Show(
            permanent
                ? $"Se borrarán DEFINITIVAMENTE {selected.Count} carpetas regenerables ({ByteFormatter.BytesToHuman(total)}).\nSe vuelven a generar con npm install / dotnet build.\n\n¿Continuar?"
                : $"Se enviarán a la Papelera {selected.Count} carpetas regenerables ({ByteFormatter.BytesToHuman(total)}).\n\n¿Continuar?",
            "Limpiar artefactos de proyectos", MessageBoxButton.YesNo,
            permanent ? MessageBoxImage.Warning : MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
            return;

        var action = permanent ? CleanupAction.Permanent : CleanupAction.RecycleBin;
        var candidates = selected
            .Select(r => new CleanupCandidate(r.Kind, r.Path, r.SizeBytes, r.Artifact.LastWriteUtc, true, action, false))
            .ToList();

        DeleteProjectsButton.IsEnabled = false;
        ScanProjectsButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;
        BeginOperation($"Limpiando {candidates.Count:N0} carpetas de proyectos...", candidates.Count);

        var progress = new Progress<CleanupProgress>(ReportCleanupProgress);
        try
        {
            var execution = await Task.Run(() => CleanupPlanner.Execute(candidates, progress, token));
            _projectArtifacts.RemoveAll(a => !Directory.Exists(a.Path));
            ApplyProjectFilter();
            RefreshSelectedDriveFooter();
            await RefreshCleanupSizesAsync();

            var verb = permanent ? "borradas" : "enviadas a la Papelera";
            var summary = $"{execution.Deleted:N0} {verb} · {execution.Failed:N0} omitidas · {ByteFormatter.BytesToHuman(execution.CandidateBytes)}";
            EndOperation(summary, execution.Failed == 0 ? StatusKind.Success : StatusKind.Warning);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("DeleteProjects", ex);
            EndOperation("Error al limpiar proyectos.", StatusKind.Error);
        }
        finally
        {
            ScanProjectsButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            UpdateProjectSelectionState();
        }
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _categoryRows.Where(r => r.CheckBox.IsChecked == true).ToList();
        var cleanRecycle = _recycleCheckBox.IsChecked == true;

        CleanButton.IsEnabled = false;
        try
        {
            // Refrescar antes de confirmar para que la fila y el cartel muestren lo mismo.
            await RefreshCleanupSizesAsync();

            var (total, itemCount) = await Task.Run(() =>
            {
                long sizeSum = 0;
                long countSum = 0;
                foreach (var row in selected)
                {
                    sizeSum += Cleaner.CategorySize(row.Category);
                    countSum += CountCategoryEntries(row.Category);
                }
                if (cleanRecycle)
                {
                    sizeSum += RecycleBin.GetSize();
                    countSum += RecycleBin.GetItemCount();
                }
                return (sizeSum, countSum);
            });

            if (total == 0)
            {
                MessageBox.Show("No hay nada para limpiar.", "Limpieza rápida");
                return;
            }

            var confirm = MessageBox.Show(
                $"Se liberarán aproximadamente {ByteFormatter.BytesToHuman(total)} en {itemCount} elementos. ¿Continuar?",
                "Confirmar limpieza",
                MessageBoxButton.YesNo);
            if (confirm != MessageBoxResult.Yes)
                return;

            int deletedTotal = 0;
            int failedTotal = 0;
            BeginOperation("Limpiando...", selected.Count);
            var step = 0;
            foreach (var (category, _, sizeLabel, _) in selected)
            {
                step++;
                SetStatus($"Limpiando {step}/{selected.Count} · {category.Name}", StatusKind.Busy);
                ScanProgressBar.Value = step;
                var (deleted, failed) = await Task.Run(() => Cleaner.DeleteCategory(category));
                deletedTotal += deleted;
                failedTotal += failed;
                var newSize = await Task.Run(() => Cleaner.CategorySize(category));
                sizeLabel.Text = ByteFormatter.BytesToHuman(newSize);
            }

            if (cleanRecycle)
            {
                SetStatus("Vaciando la Papelera...", StatusKind.Busy);
                await Task.Run(() => RecycleBin.Empty());
                var newRecycleSize = await Task.Run(() => RecycleBin.GetSize());
                _recycleSizeLabel.Text = ByteFormatter.BytesToHuman(newRecycleSize);
            }

            var summary = failedTotal == 0
                ? $"Listo. {deletedTotal} elementos enviados a la Papelera."
                : $"Listo. {deletedTotal} elementos enviados a la Papelera, {failedTotal} omitidos (en uso o sin permiso).";
            await RefreshCleanupSizesAsync();
            RefreshSelectedDriveFooter();
            EndOperation(summary, failedTotal == 0 ? StatusKind.Success : StatusKind.Warning);
            MessageBox.Show(summary, "Limpieza rápida");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Clean", ex);
            MessageBox.Show(
                $"No se pudo completar la limpieza:\n{ex.Message}",
                "Disk Space Monitor",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            CleanButton.IsEnabled = true;
        }
    }

    // ===================== Ordenamiento genérico y acciones contextuales =====================

    private static void ApplySort<T>(List<T> list, Comparison<T> comparison, bool ascending)
    {
        list.Sort(comparison);
        if (!ascending)
            list.Reverse();
    }

    private static void HandleHeaderClick(
        ListView list,
        RoutedEventArgs e,
        ref int currentColumn,
        ref bool ascending,
        int minColumn,
        int maxColumn,
        Action reRender)
    {
        if (e.OriginalSource is not GridViewColumnHeader header || header.Role == GridViewColumnHeaderRole.Padding)
            return;

        var column = GetColumnIndex(list, header);
        if (column < minColumn || column > maxColumn)
            return;

        if (currentColumn == column)
            ascending = !ascending;
        else
        {
            currentColumn = column;
            ascending = false;
        }

        reRender();
    }

    private void RevealSelectedFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FolderTree.SelectedItem is TreeViewItem { Tag: string path })
            RevealPath(path);
    }

    private void CopySelectedFolderPath_Click(object sender, RoutedEventArgs e)
    {
        if (FolderTree.SelectedItem is TreeViewItem { Tag: string path })
        {
            Clipboard.SetText(path);
            SetStatus($"Ruta copiada: {path}", StatusKind.Success);
        }
    }

    private void RevealSelected_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is ListView listView)
            RevealPath(GetSelectedPath(listView));
    }

    private void RevealSelected_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: ListView listView } })
            RevealPath(GetSelectedPath(listView));
    }

    private void CopySelectedPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: ListView listView } })
        {
            var path = GetSelectedPath(listView);
            if (!string.IsNullOrEmpty(path))
            {
                Clipboard.SetText(path);
                SetStatus($"Ruta copiada: {path}", StatusKind.Success);
            }
        }
    }

    private static string? GetSelectedPath(ListView listView) => listView.SelectedItem switch
    {
        FileRow f => f.File.Path,
        DbRow d => d.Path,
        DiskRow v => v.Path,
        CandidateRow c => c.Path,
        ProjectArtifactRow p => p.Path,
        _ => null,
    };

    private void RevealPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                var parent = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("RevealPath", ex);
            SetStatus("No se pudo abrir la ubicación en el Explorador.", StatusKind.Warning);
        }
    }

    private static int CountCategoryEntries(TempCategory category)
    {
        int count = 0;
        foreach (var path in category.Paths)
        {
            if (!Directory.Exists(path))
                continue;
            try
            {
                count += Directory.EnumerateFileSystemEntries(path).Count();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }
        return count;
    }
}

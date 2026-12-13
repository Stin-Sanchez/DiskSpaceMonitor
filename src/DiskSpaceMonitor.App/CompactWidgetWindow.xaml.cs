using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DiskSpaceMonitor.Core;

namespace DiskSpaceMonitor.App;

public partial class CompactWidgetWindow : Window
{
    public CompactWidgetWindow()
    {
        InitializeComponent();
        Topmost = true;
        Loaded += (_, _) => PositionBottomRight();
    }

    public event EventHandler? ExpandRequested;
    public event EventHandler? HideToTrayRequested;
    public event EventHandler? ShutdownWslRequested;

    public void UpdateStats(
        DriveSpace? driveC,
        DriveSpace? driveD,
        MemorySnapshot memory,
        IReadOnlyList<double> usedRamRatioHistory,
        IReadOnlyList<double> vmmemRatioHistory,
        bool wslActive)
    {
        if (driveC is not null)
        {
            DriveCLabel.Text = $"{driveC.Name.TrimEnd('\\')} {ByteFormatter.BytesToHuman(driveC.FreeBytes)} libres";
            DriveCBar.Value = driveC.UsedRatio;
            DriveCBar.Foreground = (Brush)FindResource(driveC.UsedRatio > 0.9 ? "DangerBrush" : "AccentBrush");
        }

        if (driveD is not null)
        {
            DriveDLabel.Text = $"{driveD.Name.TrimEnd('\\')} {ByteFormatter.BytesToHuman(driveD.FreeBytes)} libres";
            DriveDBar.Value = driveD.UsedRatio;
            DriveDBar.Foreground = (Brush)FindResource(driveD.UsedRatio > 0.9 ? "DangerBrush" : "AccentBrush");
        }

        var usedPct = memory.TotalPhysicalBytes > 0
            ? (memory.UsedPhysicalBytes * 100.0 / memory.TotalPhysicalBytes)
            : 0;
        RamLabel.Text =
            $"RAM usada {ByteFormatter.BytesToHuman(memory.UsedPhysicalBytes)} / {ByteFormatter.BytesToHuman(memory.TotalPhysicalBytes)} ({usedPct:N0}%) · libre {ByteFormatter.BytesToHuman(memory.AvailablePhysicalBytes)}";

        VmmemLabel.Text = memory.VmmemBytes > 0
            ? $"WSL vmmem: {ByteFormatter.BytesToHuman(memory.VmmemBytes)}"
            : (wslActive ? "WSL activo" : "WSL apagado");
        VmmemLabel.Foreground = (Brush)FindResource(memory.VmmemBytes > 0 || wslActive ? "WarningTextBrush" : "SubTextBrush");
        ShutdownWslButton.IsEnabled = memory.VmmemBytes > 0 || wslActive;

        DrawSparkline(usedRamRatioHistory, vmmemRatioHistory);
    }

    private void DrawSparkline(IReadOnlyList<double> totalHistory, IReadOnlyList<double> vmmemHistory)
    {
        MiniChartCanvas.Children.Clear();
        var w = MiniChartCanvas.ActualWidth;
        var h = MiniChartCanvas.ActualHeight;
        if (w <= 8 || h <= 6 || totalHistory.Count < 2)
            return;

        AddSeries(totalHistory, w, h, (Brush)FindResource("AccentBrush"), Color.FromArgb(45, 91, 140, 255));
        AddSeries(vmmemHistory, w, h, (Brush)FindResource("WarningBrush"), Color.FromArgb(55, 255, 180, 84));
    }

    private void AddSeries(IReadOnlyList<double> ratios, double width, double height, Brush stroke, Color fillColor)
    {
        if (ratios.Count < 2)
            return;

        var linePoints = new PointCollection(ratios.Count);
        var areaPoints = new PointCollection(ratios.Count + 2) { new Point(0, height) };
        var step = width / Math.Max(1, ratios.Count - 1);

        for (var i = 0; i < ratios.Count; i++)
        {
            var x = i * step;
            var y = height - (Math.Clamp(ratios[i], 0, 1) * (height - 4)) - 2;
            var pt = new Point(x, y);
            linePoints.Add(pt);
            areaPoints.Add(pt);
        }
        areaPoints.Add(new Point((ratios.Count - 1) * step, height));

        MiniChartCanvas.Children.Add(new Polygon
        {
            Points = areaPoints,
            Fill = new SolidColorBrush(fillColor),
        });
        MiniChartCanvas.Children.Add(new Polyline
        {
            Points = linePoints,
            Stroke = stroke,
            StrokeThickness = 1.6,
        });
    }

    private void PositionBottomRight()
    {
        var work = SystemParameters.WorkArea;
        Left = work.Right - Width - 18;
        Top = work.Bottom - Height - 18;
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void PinToggle_Changed(object sender, RoutedEventArgs e) =>
        Topmost = PinToggle.IsChecked == true;

    private void Expand_Click(object sender, RoutedEventArgs e) =>
        ExpandRequested?.Invoke(this, EventArgs.Empty);

    private void Tray_Click(object sender, RoutedEventArgs e) =>
        HideToTrayRequested?.Invoke(this, EventArgs.Empty);

    private void ShutdownWsl_Click(object sender, RoutedEventArgs e) =>
        ShutdownWslRequested?.Invoke(this, EventArgs.Empty);
}

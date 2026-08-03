// src/DiskSpaceMonitor.App/MainWindow.xaml.cs
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DiskSpaceMonitor.Core;

namespace DiskSpaceMonitor.App;

public partial class MainWindow : Window
{
    private Dictionary<string, long> _sizeMap = new();
    private CancellationTokenSource? _cancellationTokenSource;
    private readonly List<(TempCategory Category, CheckBox CheckBox, TextBlock SizeLabel)> _categoryRows = new();
    private CheckBox _recycleCheckBox = null!;
    private TextBlock _recycleSizeLabel = null!;

    public MainWindow()
    {
        InitializeComponent();
        foreach (var drive in Scanner.ListDrives())
            DriveCombo.Items.Add(drive);
        if (DriveCombo.Items.Count > 0)
            DriveCombo.SelectedIndex = 0;
        BuildCleanupPanel();
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveCombo.SelectedItem is not string root)
            return;

        FolderTree.Items.Clear();
        _sizeMap = new Dictionary<string, long>();
        _cancellationTokenSource = new CancellationTokenSource();
        ScanButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        StatusLabel.Text = "Escaneando...";

        var progress = new Progress<ScanProgress>(p =>
            StatusLabel.Text = $"Escaneando... {p.DirectoriesScanned:N0} carpetas, {p.FilesScanned:N0} archivos");

        try
        {
            var result = await Scanner.BuildSizeMapAsync(root, _cancellationTokenSource.Token, progress);

            _sizeMap = result.SizeMap;
            var status = result.Cancelled ? "Cancelado" : "Completo";
            StatusLabel.Text = $"{status} — {result.InaccessibleCount} elementos sin acceso";
            InsertChildren(null, root);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Scan", ex);
            StatusLabel.Text = "Error durante el escaneo";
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
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cancellationTokenSource?.Cancel();
    }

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

        foreach (var child in children)
        {
            var size = _sizeMap.GetValueOrDefault(child, 0);
            var item = new TreeViewItem
            {
                Header = $"{Path.GetFileName(child)}  ({ByteFormatter.BytesToHuman(size)})",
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

    private void BuildCleanupPanel()
    {
        foreach (var category in Cleaner.GetTempCategories())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var checkBox = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            var nameLabel = new TextBlock { Text = category.Name, Width = 220, VerticalAlignment = VerticalAlignment.Center };
            var sizeLabel = new TextBlock { Text = "Calculando...", VerticalAlignment = VerticalAlignment.Center };

            row.Children.Add(checkBox);
            row.Children.Add(nameLabel);
            row.Children.Add(sizeLabel);
            CleanupPanel.Children.Insert(CleanupPanel.Children.Count - 1, row);

            _categoryRows.Add((category, checkBox, sizeLabel));
        }

        var recycleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        _recycleCheckBox = new CheckBox { IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        var recycleNameLabel = new TextBlock { Text = "Papelera de reciclaje", Width = 220, VerticalAlignment = VerticalAlignment.Center };
        _recycleSizeLabel = new TextBlock { Text = "Calculando...", VerticalAlignment = VerticalAlignment.Center };

        recycleRow.Children.Add(_recycleCheckBox);
        recycleRow.Children.Add(recycleNameLabel);
        recycleRow.Children.Add(_recycleSizeLabel);
        CleanupPanel.Children.Insert(CleanupPanel.Children.Count - 1, recycleRow);

        _ = PopulateCleanupSizesAsync();
    }

    private async Task PopulateCleanupSizesAsync()
    {
        foreach (var (category, _, sizeLabel) in _categoryRows)
        {
            try
            {
                var size = await Task.Run(() => Cleaner.CategorySize(category));
                sizeLabel.Text = ByteFormatter.BytesToHuman(size);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("CategorySize", ex);
                sizeLabel.Text = "Error";
            }
        }

        try
        {
            var recycleSize = await Task.Run(() => RecycleBin.GetSize());
            _recycleSizeLabel.Text = ByteFormatter.BytesToHuman(recycleSize);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("RecycleBinSize", ex);
            _recycleSizeLabel.Text = "Error";
        }
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _categoryRows.Where(r => r.CheckBox.IsChecked == true).ToList();
        var cleanRecycle = _recycleCheckBox.IsChecked == true;

        CleanButton.IsEnabled = false;
        try
        {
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
            foreach (var (category, _, sizeLabel) in selected)
            {
                var (deleted, failed) = await Task.Run(() => Cleaner.DeleteCategory(category));
                deletedTotal += deleted;
                failedTotal += failed;
                var newSize = await Task.Run(() => Cleaner.CategorySize(category));
                sizeLabel.Text = ByteFormatter.BytesToHuman(newSize);
            }

            if (cleanRecycle)
            {
                await Task.Run(() => RecycleBin.Empty());
                var newRecycleSize = await Task.Run(() => RecycleBin.GetSize());
                _recycleSizeLabel.Text = ByteFormatter.BytesToHuman(newRecycleSize);
            }

            MessageBox.Show(
                $"Listo. {deletedTotal} elementos borrados, {failedTotal} fallidos.",
                "Limpieza rápida");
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

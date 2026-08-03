# Disk Space Monitor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.
>
> **No git commits during implementation.** The human partner manages git for this
> project themselves. Do not run `git init`, `git add`, or `git commit` at any step —
> skip the commit step in every task and leave changes on disk.

**Goal:** Build a Windows WPF app that scans a drive to show which folders consume the most space, and offers one-click cleanup of known temp locations.

**Architecture:** `DiskSpaceMonitor.Core` is a plain class library with no UI dependency, fully unit-tested with xUnit. `DiskSpaceMonitor.App` is a WPF app (code-behind, no MVVM framework) that references Core. GUI wiring is verified manually since WPF isn't practical to unit test.

**Tech Stack:** .NET 9 SDK, C#, WPF (`net9.0-windows`), `Microsoft.VisualBasic.FileIO` (ships with the Windows Desktop runtime, no NuGet package) for recycle-bin-safe deletes, P/Invoke to `shell32.dll` for recycle bin size/empty, xUnit for tests.

## Global Constraints

- Windows only. All three projects target `net9.0-windows`.
- No new NuGet packages beyond the xUnit test template's defaults. Recycle-bin-safe delete uses `Microsoft.VisualBasic.FileIO` (ships with the SDK/runtime, referenced via `<Reference Include="Microsoft.VisualBasic" />`), not a third-party package.
- Analysis view shows folders only, not individual files.
- No browser cache cleanup, no treemap graphic, no MSI/installer packaging — out of scope for v1.
- Every delete (manual or quick-clean) goes through a confirmation dialog showing item count and space to free.
- Temp/Update-cache deletes use `RecycleOption.SendToRecycleBin` (recoverable). Recycle-bin emptying (`RecycleBin.Empty()`) is a direct, irreversible system call — that's the nature of the action.
- Scan and delete operations never let an unhandled exception crash the app; per-item errors are counted and skipped, catching `UnauthorizedAccessException` and `IOException` specifically (not bare `Exception`).
- No git commits during implementation (see banner above).

---

### Task 1: Solution and project scaffolding, ByteFormatter

**Files:**
- Create: `DiskSpaceMonitor.sln`
- Create: `src/DiskSpaceMonitor.Core/DiskSpaceMonitor.Core.csproj`, `src/DiskSpaceMonitor.Core/ByteFormatter.cs`
- Create: `tests/DiskSpaceMonitor.Core.Tests/DiskSpaceMonitor.Core.Tests.csproj`, `tests/DiskSpaceMonitor.Core.Tests/ByteFormatterTests.cs`

**Interfaces:**
- Produces: `DiskSpaceMonitor.Core.ByteFormatter.BytesToHuman(long size) -> string`

- [ ] **Step 1: Scaffold the solution and the two projects**

Run from the repo root (`D:\Proyectos_Personales\Proyectos\disk-space-monitor`):

```bash
dotnet new sln -n DiskSpaceMonitor
dotnet new classlib -n DiskSpaceMonitor.Core -o src/DiskSpaceMonitor.Core -f net9.0-windows
dotnet new xunit -n DiskSpaceMonitor.Core.Tests -o tests/DiskSpaceMonitor.Core.Tests -f net9.0-windows
dotnet sln add src/DiskSpaceMonitor.Core/DiskSpaceMonitor.Core.csproj
dotnet sln add tests/DiskSpaceMonitor.Core.Tests/DiskSpaceMonitor.Core.Tests.csproj
dotnet add tests/DiskSpaceMonitor.Core.Tests/DiskSpaceMonitor.Core.Tests.csproj reference src/DiskSpaceMonitor.Core/DiskSpaceMonitor.Core.csproj
```

Delete the template's placeholder `Class1.cs` from `src/DiskSpaceMonitor.Core/` and the sample `UnitTest1.cs` from `tests/DiskSpaceMonitor.Core.Tests/` — they aren't part of this task.

- [ ] **Step 2: Write the failing test**

```csharp
// tests/DiskSpaceMonitor.Core.Tests/ByteFormatterTests.cs
using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ByteFormatterTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024L * 1024 * 3, "3.0 MB")]
    public void BytesToHuman_FormatsCorrectly(long size, string expected)
    {
        Assert.Equal(expected, ByteFormatter.BytesToHuman(size));
    }
}
```

- [ ] **Step 3: Run the test to verify it fails**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests`
Expected: build error — `ByteFormatter` does not exist.

- [ ] **Step 4: Write the minimal implementation**

```csharp
// src/DiskSpaceMonitor.Core/ByteFormatter.cs
namespace DiskSpaceMonitor.Core;

public static class ByteFormatter
{
    public static string BytesToHuman(long size)
    {
        double value = size;
        foreach (var unit in new[] { "B", "KB", "MB", "GB", "TB" })
        {
            if (value < 1024)
                return unit == "B" ? $"{value:0} {unit}" : $"{value:0.0} {unit}";
            value /= 1024;
        }
        return $"{value:0.0} PB";
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests`
Expected: PASS (4 test cases)

---

### Task 2: Drive detection

**Files:**
- Create: `src/DiskSpaceMonitor.Core/Scanner.cs`
- Create: `tests/DiskSpaceMonitor.Core.Tests/ScannerTests.cs`

**Interfaces:**
- Consumes: nothing new
- Produces: `DiskSpaceMonitor.Core.Scanner.ListDrives() -> List<string>` (e.g. `["C:\\", "D:\\"]`)

- [ ] **Step 1: Write the failing test**

```csharp
// tests/DiskSpaceMonitor.Core.Tests/ScannerTests.cs
using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class ScannerListDrivesTests
{
    [Fact]
    public void ListDrives_IncludesSystemDrive()
    {
        // ponytail: DriveInfo can't be faked without a wrapper interface that
        // nothing else needs; this asserts against the real machine instead,
        // which always has a C: drive on Windows.
        var drives = Scanner.ListDrives();
        Assert.Contains(drives, d => d.StartsWith("C", StringComparison.OrdinalIgnoreCase));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests --filter ScannerListDrivesTests`
Expected: build error — `Scanner` does not exist.

- [ ] **Step 3: Write the minimal implementation**

```csharp
// src/DiskSpaceMonitor.Core/Scanner.cs
namespace DiskSpaceMonitor.Core;

public static class Scanner
{
    public static List<string> ListDrives()
    {
        return DriveInfo.GetDrives()
            .Where(d => d.IsReady)
            .Select(d => d.Name)
            .ToList();
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests --filter ScannerListDrivesTests`
Expected: PASS (1 test)

---

### Task 3: Recursive folder size aggregation

**Files:**
- Modify: `src/DiskSpaceMonitor.Core/Scanner.cs`
- Modify: `tests/DiskSpaceMonitor.Core.Tests/ScannerTests.cs`

**Interfaces:**
- Consumes: nothing new
- Produces: `DiskSpaceMonitor.Core.ScanResult` (`Dictionary<string, long> SizeMap`, `int InaccessibleCount`, `bool Cancelled`); `Scanner.BuildSizeMapAsync(string root, CancellationToken cancellationToken = default) -> Task<ScanResult>`

- [ ] **Step 1: Write the failing tests**

```csharp
// tests/DiskSpaceMonitor.Core.Tests/ScannerTests.cs (add to existing file, new class)
public class ScannerBuildSizeMapTests
{
    [Fact]
    public async Task BuildSizeMapAsync_AggregatesSizesBottomUp()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sub = root.CreateSubdirectory("sub");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "a.txt"), new byte[100]);
            await File.WriteAllBytesAsync(Path.Combine(sub.FullName, "b.txt"), new byte[50]);

            var result = await Scanner.BuildSizeMapAsync(root.FullName);

            Assert.Equal(50, result.SizeMap[sub.FullName]);
            Assert.Equal(150, result.SizeMap[root.FullName]);
            Assert.Equal(0, result.InaccessibleCount);
            Assert.False(result.Cancelled);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BuildSizeMapAsync_StopsWhenCancelled()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = await Scanner.BuildSizeMapAsync(root.FullName, cts.Token);

            Assert.True(result.Cancelled);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests --filter ScannerBuildSizeMapTests`
Expected: build error — `ScanResult` / `BuildSizeMapAsync` do not exist.

- [ ] **Step 3: Write the minimal implementation**

```csharp
// src/DiskSpaceMonitor.Core/Scanner.cs (add ScanResult class, and this method to Scanner)
public class ScanResult
{
    public Dictionary<string, long> SizeMap { get; } = new();
    public int InaccessibleCount { get; set; }
    public bool Cancelled { get; set; }
}

public static class Scanner
{
    public static List<string> ListDrives() { /* unchanged from Task 2 */ }

    public static Task<ScanResult> BuildSizeMapAsync(string root, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var result = new ScanResult();
            ScanDirectory(root, result, cancellationToken);
            return result;
        });
    }

    private static long ScanDirectory(string dir, ScanResult result, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            result.Cancelled = true;
            return 0;
        }

        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            result.InaccessibleCount++;
            return 0;
        }

        long total = 0;
        foreach (var sub in subDirs)
        {
            total += ScanDirectory(sub, result, cancellationToken);
            if (result.Cancelled)
                break;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    result.InaccessibleCount++;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            result.InaccessibleCount++;
        }

        result.SizeMap[dir] = total;
        return total;
    }
}
```

Note: `ListDrives()` keeps its Task 2 body — only add `ScanResult` and the two new methods (`BuildSizeMapAsync`, `ScanDirectory`) to the file.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests`
Expected: PASS (all tests so far: 4 + 1 + 2 = 7)

---

### Task 4: Temp category resolution and size calculation

**Files:**
- Create: `src/DiskSpaceMonitor.Core/Cleaner.cs`
- Create: `tests/DiskSpaceMonitor.Core.Tests/CleanerTests.cs`

**Interfaces:**
- Consumes: nothing new
- Produces: `DiskSpaceMonitor.Core.TempCategory` (`string Name`, `List<string> Paths`); `Cleaner.GetTempCategories(IDictionary<string, string?>? environment = null) -> List<TempCategory>`; `Cleaner.CategorySize(TempCategory category) -> long`

- [ ] **Step 1: Write the failing tests**

```csharp
// tests/DiskSpaceMonitor.Core.Tests/CleanerTests.cs
using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class GetTempCategoriesTests
{
    [Fact]
    public void ResolvesFromEnvironmentOverride()
    {
        var env = new Dictionary<string, string?>
        {
            ["TEMP"] = "C:\\Users\\test\\AppData\\Local\\Temp",
            ["WINDIR"] = "C:\\Windows",
        };

        var categories = Cleaner.GetTempCategories(env);

        Assert.Contains(categories, c => c.Name == "Temp de Windows/usuario");
        Assert.Contains(categories, c => c.Name == "Caché de Windows Update");

        var windowsTemp = categories.Single(c => c.Name == "Temp de Windows/usuario");
        Assert.Contains("C:\\Users\\test\\AppData\\Local\\Temp", windowsTemp.Paths);
        Assert.Contains("C:\\Windows\\Temp", windowsTemp.Paths);

        var updateCache = categories.Single(c => c.Name == "Caché de Windows Update");
        Assert.Contains("C:\\Windows\\SoftwareDistribution\\Download", updateCache.Paths);
    }
}

public class CategorySizeTests
{
    [Fact]
    public void SumsKnownFiles()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(tmp.FullName, "a.tmp"), new byte[200]);
            var sub = tmp.CreateSubdirectory("sub");
            File.WriteAllBytes(Path.Combine(sub.FullName, "b.tmp"), new byte[300]);

            var category = new TempCategory { Name = "test", Paths = new List<string> { tmp.FullName } };
            Assert.Equal(500, Cleaner.CategorySize(category));
        }
        finally
        {
            tmp.Delete(recursive: true);
        }
    }

    [Fact]
    public void IgnoresMissingPaths()
    {
        var category = new TempCategory { Name = "test", Paths = new List<string> { "C:\\definitely\\not\\real\\path" } };
        Assert.Equal(0, Cleaner.CategorySize(category));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests --filter "GetTempCategoriesTests|CategorySizeTests"`
Expected: build error — `Cleaner` / `TempCategory` do not exist.

- [ ] **Step 3: Write the minimal implementation**

```csharp
// src/DiskSpaceMonitor.Core/Cleaner.cs
namespace DiskSpaceMonitor.Core;

public class TempCategory
{
    public required string Name { get; init; }
    public required List<string> Paths { get; init; }
}

public static class Cleaner
{
    public static List<TempCategory> GetTempCategories(IDictionary<string, string?>? environment = null)
    {
        string? Get(string key)
        {
            if (environment != null)
                return environment.TryGetValue(key, out var value) ? value : null;
            return Environment.GetEnvironmentVariable(key);
        }

        var windir = Get("WINDIR") ?? "C:\\Windows";
        var temp = Get("TEMP");

        var windowsTempPaths = new List<string> { Path.Combine(windir, "Temp") };
        if (!string.IsNullOrEmpty(temp))
            windowsTempPaths.Insert(0, temp);

        return new List<TempCategory>
        {
            new() { Name = "Temp de Windows/usuario", Paths = windowsTempPaths },
            new() { Name = "Caché de Windows Update", Paths = new List<string> { Path.Combine(windir, "SoftwareDistribution", "Download") } },
        };
    }

    public static long CategorySize(TempCategory category)
    {
        long total = 0;
        foreach (var path in category.Paths)
        {
            if (Directory.Exists(path))
                total += DirectorySizeSafely(path);
        }
        return total;
    }

    private static long DirectorySizeSafely(string dir)
    {
        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return 0;
        }

        long total = 0;
        foreach (var sub in subDirs)
            total += DirectorySizeSafely(sub);

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }

        return total;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests`
Expected: PASS (all tests so far: 7 + 1 + 2 = 10)

---

### Task 5: Safe deletion via Microsoft.VisualBasic.FileIO

**Files:**
- Modify: `src/DiskSpaceMonitor.Core/DiskSpaceMonitor.Core.csproj`, `src/DiskSpaceMonitor.Core/Cleaner.cs`
- Modify: `tests/DiskSpaceMonitor.Core.Tests/CleanerTests.cs`

**Interfaces:**
- Consumes: `TempCategory` from Task 4
- Produces: `Cleaner.DeleteCategory(TempCategory category) -> (int Deleted, int Failed)`

- [ ] **Step 1: Add the Microsoft.VisualBasic reference**

```xml
<!-- src/DiskSpaceMonitor.Core/DiskSpaceMonitor.Core.csproj — add inside the existing <Project> element -->
<ItemGroup>
  <Reference Include="Microsoft.VisualBasic" />
</ItemGroup>
```

- [ ] **Step 2: Write the failing test**

```csharp
// tests/DiskSpaceMonitor.Core.Tests/CleanerTests.cs (add to existing file)
public class DeleteCategoryTests
{
    [Fact]
    public void MovesFilesToTrash()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(tmp.FullName, "a.tmp"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(tmp.FullName, "b.tmp"), Array.Empty<byte>());

            var category = new TempCategory { Name = "test", Paths = new List<string> { tmp.FullName } };
            var (deleted, failed) = Cleaner.DeleteCategory(category);

            Assert.Equal(2, deleted);
            Assert.Equal(0, failed);
            Assert.Empty(Directory.EnumerateFileSystemEntries(tmp.FullName));
        }
        finally
        {
            tmp.Delete(recursive: true);
        }
    }
}
```

Note: this test calls the real `FileSystem.DeleteFile` on throwaway files created inside a temp directory — safe, but it does move two empty temp files into your real Windows Recycle Bin.

- [ ] **Step 3: Run the test to verify it fails**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests --filter DeleteCategoryTests`
Expected: build error — `Cleaner.DeleteCategory` does not exist.

- [ ] **Step 4: Write the minimal implementation**

```csharp
// src/DiskSpaceMonitor.Core/Cleaner.cs — add `using Microsoft.VisualBasic.FileIO;` at the top,
// and add this method inside the existing `Cleaner` class
public static (int Deleted, int Failed) DeleteCategory(TempCategory category)
{
    int deleted = 0;
    int failed = 0;
    foreach (var path in category.Paths)
    {
        if (!Directory.Exists(path))
            continue;

        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            try
            {
                if (Directory.Exists(entry))
                    FileSystem.DeleteDirectory(entry, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                else
                    FileSystem.DeleteFile(entry, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }
    }
    return (deleted, failed);
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests`
Expected: PASS (all tests so far: 10 + 1 = 11)

---

### Task 6: Recycle bin size query and empty

**Files:**
- Create: `src/DiskSpaceMonitor.Core/RecycleBin.cs`
- Create: `tests/DiskSpaceMonitor.Core.Tests/RecycleBinTests.cs`

**Interfaces:**
- Consumes: nothing new
- Produces: `DiskSpaceMonitor.Core.RecycleBin.GetSize() -> long`, `RecycleBin.Empty() -> void`

`GetSize()` only queries system state, so it gets a real automated test. `Empty()` is destructive to real system state — per the spec, that's verified manually, not automated.

- [ ] **Step 1: Write the implementation**

```csharp
// src/DiskSpaceMonitor.Core/RecycleBin.cs
using System.Runtime.InteropServices;

namespace DiskSpaceMonitor.Core;

public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQueryRBInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQueryRBInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SherbNoconfirmation = 0x00000001;
    private const uint SherbNoprogressui = 0x00000002;
    private const uint SherbNosound = 0x00000004;

    public static long GetSize()
    {
        var info = new SHQueryRBInfo { cbSize = Marshal.SizeOf<SHQueryRBInfo>() };
        var result = SHQueryRecycleBin(null, ref info);
        return result == 0 ? info.i64Size : 0;
    }

    public static void Empty()
    {
        var flags = SherbNoconfirmation | SherbNoprogressui | SherbNosound;
        SHEmptyRecycleBin(IntPtr.Zero, null, flags);
    }
}
```

- [ ] **Step 2: Write the automated test for GetSize**

```csharp
// tests/DiskSpaceMonitor.Core.Tests/RecycleBinTests.cs
using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class RecycleBinTests
{
    [Fact]
    public void GetSize_ReturnsNonNegativeValue()
    {
        Assert.True(RecycleBin.GetSize() >= 0);
    }
}
```

- [ ] **Step 3: Run the test to verify it passes**

Run: `dotnet test tests/DiskSpaceMonitor.Core.Tests --filter RecycleBinTests`
Expected: PASS (1 test)

- [ ] **Step 4: Verify Empty() manually**

Run this from a `dotnet run` scratch snippet or the C# Interactive equivalent, or defer to the manual end-to-end check in Task 10 — do not add an automated test that calls `RecycleBin.Empty()`. Confirm by hand that after calling it, the Recycle Bin is empty and `RecycleBin.GetSize()` returns 0.

---

### Task 7: WPF skeleton with threaded scan

**Files:**
- Create: `src/DiskSpaceMonitor.App/DiskSpaceMonitor.App.csproj`, `src/DiskSpaceMonitor.App/App.xaml`, `src/DiskSpaceMonitor.App/App.xaml.cs`, `src/DiskSpaceMonitor.App/MainWindow.xaml`, `src/DiskSpaceMonitor.App/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `Scanner.ListDrives()`, `Scanner.BuildSizeMapAsync()`, `ByteFormatter.BytesToHuman()` from Tasks 1-3
- Produces: `MainWindow` class with `_sizeMap` populated after a scan — Task 8 and 9 add to this same file

No automated test — WPF requires a real display and isn't practical to unit test. Verified manually per the step below.

- [ ] **Step 1: Scaffold the WPF project and wire it into the solution**

```bash
dotnet new wpf -n DiskSpaceMonitor.App -o src/DiskSpaceMonitor.App -f net9.0-windows
dotnet sln add src/DiskSpaceMonitor.App/DiskSpaceMonitor.App.csproj
dotnet add src/DiskSpaceMonitor.App/DiskSpaceMonitor.App.csproj reference src/DiskSpaceMonitor.Core/DiskSpaceMonitor.Core.csproj
```

Leave the generated `App.xaml`/`App.xaml.cs` as-is (template defaults are correct for this project). Replace the generated `MainWindow.xaml` and `MainWindow.xaml.cs` with the content below.

- [ ] **Step 2: Write MainWindow.xaml**

```xml
<!-- src/DiskSpaceMonitor.App/MainWindow.xaml -->
<Window x:Class="DiskSpaceMonitor.App.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Disk Space Monitor" Height="600" Width="800">
    <DockPanel Margin="8">
        <StackPanel DockPanel.Dock="Top" Orientation="Horizontal" Margin="0,0,0,8">
            <ComboBox x:Name="DriveCombo" Width="100" Margin="0,0,8,0"/>
            <Button x:Name="ScanButton" Content="Escanear" Click="ScanButton_Click" Width="90" Margin="0,0,8,0"/>
            <Button x:Name="CancelButton" Content="Cancelar" Click="CancelButton_Click" Width="90" IsEnabled="False" Margin="0,0,8,0"/>
            <TextBlock x:Name="StatusLabel" Text="Listo" VerticalAlignment="Center"/>
        </StackPanel>
        <TreeView x:Name="FolderTree"/>
    </DockPanel>
</Window>
```

- [ ] **Step 3: Write MainWindow.xaml.cs**

```csharp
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

    public MainWindow()
    {
        InitializeComponent();
        foreach (var drive in Scanner.ListDrives())
            DriveCombo.Items.Add(drive);
        if (DriveCombo.Items.Count > 0)
            DriveCombo.SelectedIndex = 0;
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

        var trimmedRoot = root.TrimEnd('\\');
        var result = await Scanner.BuildSizeMapAsync(trimmedRoot, _cancellationTokenSource.Token);

        _sizeMap = result.SizeMap;
        ScanButton.IsEnabled = true;
        CancelButton.IsEnabled = false;
        var status = result.Cancelled ? "Cancelado" : "Completo";
        StatusLabel.Text = $"{status} — {result.InaccessibleCount} elementos sin acceso";
        InsertChildren(null, trimmedRoot);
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

            if (parent is null)
                FolderTree.Items.Add(item);
            else
                parent.Items.Add(item);
        }
    }
}
```

- [ ] **Step 4: Verify manually**

Run: `dotnet run --project src/DiskSpaceMonitor.App`
Expected: window opens titled "Disk Space Monitor", drive dropdown shows real drive letters, clicking "Escanear" disables the button, shows "Escaneando...", and after a while populates the top-level folders sorted by size with human-readable sizes in the header text. Clicking "Cancelar" mid-scan stops it and shows "Cancelado — N elementos sin acceso".

---

### Task 8: On-demand tree expansion

**Files:**
- Modify: `src/DiskSpaceMonitor.App/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `_sizeMap` from Task 7
- Produces: expandable TreeView nodes (no new public interface — internal UI behavior)

- [ ] **Step 1: Write the implementation**

```csharp
// src/DiskSpaceMonitor.App/MainWindow.xaml.cs — in InsertChildren, inside the foreach loop,
// right after `item.Tag = child;` line (i.e. after constructing `item` and before adding it
// to parent/FolderTree), add:
            if (HasSubdirectories(child))
            {
                item.Items.Add(new TreeViewItem { Header = "" });
                item.Expanded += TreeItem_Expanded;
            }

// Add these two new private methods to the MainWindow class:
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
```

The `e.OriginalSource is not TreeViewItem` guard matters: WPF's `Expanded` event bubbles up through ancestor `TreeViewItem`s, so without this check, expanding a nested folder would also re-trigger the handler on every ancestor.

- [ ] **Step 2: Verify manually**

Run: `dotnet run --project src/DiskSpaceMonitor.App`
Expected: after a scan, folders that contain subfolders show an expand arrow. Clicking it replaces the placeholder with real children sorted by size, without triggering a new disk scan (instant, since it reads `_sizeMap`). Leaf folders (no subfolders) show no expand arrow.

---

### Task 9: Quick-clean panel

**Files:**
- Modify: `src/DiskSpaceMonitor.App/MainWindow.xaml`, `src/DiskSpaceMonitor.App/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `Cleaner.GetTempCategories()`, `Cleaner.CategorySize()`, `Cleaner.DeleteCategory()`, `RecycleBin.GetSize()`, `RecycleBin.Empty()` from Tasks 4-6
- Produces: no new public interface — internal UI behavior

- [ ] **Step 1: Add the panel to MainWindow.xaml**

```xml
<!-- src/DiskSpaceMonitor.App/MainWindow.xaml — add this GroupBox as a child of DockPanel,
     placed before <TreeView x:Name="FolderTree"/> so DockPanel.Dock="Bottom" reserves
     space at the bottom -->
        <GroupBox DockPanel.Dock="Bottom" Header="Limpieza rápida" Margin="0,8,0,0">
            <StackPanel x:Name="CleanupPanel" Margin="8">
                <Button Content="Limpiar seleccionados" Click="CleanButton_Click" Width="180" HorizontalAlignment="Left" Margin="0,8,0,0"/>
            </StackPanel>
        </GroupBox>
```

- [ ] **Step 2: Add the wiring to MainWindow.xaml.cs**

```csharp
// src/DiskSpaceMonitor.App/MainWindow.xaml.cs — add these fields to the class:
    private readonly List<(TempCategory Category, CheckBox CheckBox, TextBlock SizeLabel)> _categoryRows = new();
    private CheckBox _recycleCheckBox = null!;
    private TextBlock _recycleSizeLabel = null!;

// In the constructor, after the existing drive-combo setup, add:
        BuildCleanupPanel();

// Add these new methods to the class:
    private void BuildCleanupPanel()
    {
        foreach (var category in Cleaner.GetTempCategories())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var checkBox = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            var nameLabel = new TextBlock { Text = category.Name, Width = 220, VerticalAlignment = VerticalAlignment.Center };
            var sizeLabel = new TextBlock { Text = ByteFormatter.BytesToHuman(Cleaner.CategorySize(category)), VerticalAlignment = VerticalAlignment.Center };

            row.Children.Add(checkBox);
            row.Children.Add(nameLabel);
            row.Children.Add(sizeLabel);
            CleanupPanel.Children.Insert(CleanupPanel.Children.Count - 1, row);

            _categoryRows.Add((category, checkBox, sizeLabel));
        }

        var recycleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        _recycleCheckBox = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        var recycleNameLabel = new TextBlock { Text = "Papelera de reciclaje", Width = 220, VerticalAlignment = VerticalAlignment.Center };
        _recycleSizeLabel = new TextBlock { Text = ByteFormatter.BytesToHuman(RecycleBin.GetSize()), VerticalAlignment = VerticalAlignment.Center };

        recycleRow.Children.Add(_recycleCheckBox);
        recycleRow.Children.Add(recycleNameLabel);
        recycleRow.Children.Add(_recycleSizeLabel);
        CleanupPanel.Children.Insert(CleanupPanel.Children.Count - 1, recycleRow);
    }

    private void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _categoryRows.Where(r => r.CheckBox.IsChecked == true).ToList();
        var cleanRecycle = _recycleCheckBox.IsChecked == true;

        long total = selected.Sum(r => Cleaner.CategorySize(r.Category));
        if (cleanRecycle)
            total += RecycleBin.GetSize();

        if (total == 0)
        {
            MessageBox.Show("No hay nada para limpiar.", "Limpieza rápida");
            return;
        }

        var confirm = MessageBox.Show(
            $"Se liberarán aproximadamente {ByteFormatter.BytesToHuman(total)}. ¿Continuar?",
            "Confirmar limpieza",
            MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
            return;

        int deletedTotal = 0;
        int failedTotal = 0;
        foreach (var (category, _, sizeLabel) in selected)
        {
            var (deleted, failed) = Cleaner.DeleteCategory(category);
            deletedTotal += deleted;
            failedTotal += failed;
            sizeLabel.Text = ByteFormatter.BytesToHuman(Cleaner.CategorySize(category));
        }

        if (cleanRecycle)
        {
            RecycleBin.Empty();
            _recycleSizeLabel.Text = ByteFormatter.BytesToHuman(RecycleBin.GetSize());
        }

        MessageBox.Show(
            $"Listo. {deletedTotal} elementos borrados, {failedTotal} fallidos.",
            "Limpieza rápida");
    }
```

- [ ] **Step 3: Verify manually**

Run: `dotnet run --project src/DiskSpaceMonitor.App`
Expected: below the tree, a "Limpieza rápida" panel shows 3 rows (Temp de Windows/usuario, Caché de Windows Update, Papelera de reciclaje) each with a checkbox and current size. Unchecking all and clicking "Limpiar seleccionados" shows "No hay nada para limpiar." Checking at least one and clicking it shows a confirmation dialog with the total size; confirming triggers deletion and a summary dialog with deleted/failed counts, and the row sizes refresh to reflect the cleanup.

---

### Task 10: README and end-to-end verification

**Files:**
- Create: `README.md`

**Interfaces:**
- Consumes: everything from Tasks 1-9
- Produces: nothing new — this task is verification and documentation

- [ ] **Step 1: Write README.md**

```markdown
# Disk Space Monitor

Mini app de escritorio (Windows, WPF/.NET 9) para ver qué carpetas consumen más
espacio en un disco, y limpiar temporales conocidos con un click.

## Uso

    dotnet run --project src/DiskSpaceMonitor.App

Elegí una unidad, presioná "Escanear", expandí carpetas para ver el detalle,
y usá el panel "Limpieza rápida" para liberar espacio de forma segura.

## Tests

    dotnet test
```

- [ ] **Step 2: Run the full automated test suite**

Run: `dotnet test`
Expected: all tests across `DiskSpaceMonitor.Core.Tests` PASS (12 tests: 4 ByteFormatter + 1 ListDrives + 2 BuildSizeMap + 1 GetTempCategories + 2 CategorySize + 1 DeleteCategory + 1 RecycleBin.GetSize).

- [ ] **Step 3: Run the full manual end-to-end verification**

Run: `dotnet run --project src/DiskSpaceMonitor.App`
Expected:
- Window opens, scan a real drive (e.g. D:\), confirm folders appear sorted by size with correct human-readable sizes.
- Expand a few nested folders, confirm instant (no re-scan).
- Scan a location likely to contain a protected system folder (e.g. `C:\`) and confirm the status bar reports a non-zero "elementos sin acceso" count without the app crashing — this is the manual check for the permission-denied path noted in the spec.
- Use "Limpieza rápida" to check current temp sizes.
- Optional, only if comfortable: run an actual cleanup on a low-stakes category and confirm the freed space roughly matches what was shown in the confirmation dialog.

- [ ] **Step 4: Build in Release configuration as a final sanity check**

Run: `dotnet build -c Release`
Expected: build succeeds with no errors across all three projects.

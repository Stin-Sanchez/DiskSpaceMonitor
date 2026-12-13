using System.ComponentModel;
using System.Windows.Media;
using DiskSpaceMonitor.Core;

namespace DiskSpaceMonitor.App;

/// <summary>Fila de la grilla "Archivos grandes" (presentación).</summary>
public sealed class FileRow
{
    public FileRow(FileEntry file) => File = file;

    public FileEntry File { get; }
    public string Name => File.Name;
    public string Tooltip => File.Path;
    public long Size => File.Size;
    public string SizeHuman => ByteFormatter.BytesToHuman(Size);
    public DateTime Modified => File.LastWriteTimeUtc.ToLocalTime();
    public string Category => FileTypeCategories.Categorize(File.Extension);
    public System.Windows.Media.Geometry IconGeometry => CategoryVisuals.IconGeometry(Category);
    public Brush Color => CategoryVisuals.Color(Category);
}

/// <summary>Fila de la grilla "Por tipo" (presentación).</summary>
public sealed class TypeRow
{
    public TypeRow(ExtensionStat stat) => Stat = stat;

    public ExtensionStat Stat { get; }
    public string ExtensionLabel => Stat.Extension;
    public string Category => Stat.Category;
    public System.Windows.Media.Geometry IconGeometry => CategoryVisuals.IconGeometry(Category);
    public Brush Color => CategoryVisuals.Color(Category);
    public long TotalSize => Stat.TotalSize;
    public int Count => Stat.Count;
    public string SizeHuman => ByteFormatter.BytesToHuman(TotalSize);
}

/// <summary>Fila de la grilla "WSL / Docker" (presentación).</summary>
public sealed class DiskRow
{
    public DiskRow(VirtualDiskInfo disk) => Disk = disk;

    public VirtualDiskInfo Disk { get; }
    public string Name => Disk.Name;
    public string Path => Disk.Path;
    public string Tooltip => Disk.Path;
    public bool IsWsl => Disk.Kind == VirtualDiskKind.WslDistro;
    public bool CanCompact => Disk.Kind is VirtualDiskKind.WslDistro or VirtualDiskKind.DockerDesktop or VirtualDiskKind.HyperV;

    public string KindLabel => Disk.Kind switch
    {
        VirtualDiskKind.WslDistro => "WSL",
        VirtualDiskKind.DockerDesktop => "Docker",
        VirtualDiskKind.HyperV => "Hyper-V",
        VirtualDiskKind.Emulator => "Emulador",
        _ => "Otro",
    };

    public long SizeBytes => Disk.SizeBytes;
    public string SizeHuman => ByteFormatter.BytesToHuman(SizeBytes);

    public DateTime Modified => Disk.LastWriteTimeUtc == DateTime.MinValue
        ? DateTime.MinValue
        : Disk.LastWriteTimeUtc.ToLocalTime();

    public string State => Disk.Kind switch
    {
        VirtualDiskKind.WslDistro => Disk.InUse ? "En uso" : "Detenido",
        VirtualDiskKind.Emulator => "Archivo local",
        _ => "Disco virtual",
    };
}

/// <summary>Fila de la grilla "Bases de datos" (presentación).</summary>
public sealed class DbRow : INotifyPropertyChanged
{
    private bool _isSelected;

    public DbRow(FileEntry file, DbArtifactClassification? classification = null, string? detail = null)
    {
        File = file;
        Classification = classification ?? DbArtifacts.Classify(file.Path);
        Detail = detail;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Casilla para elegir qué borrar (TwoWay).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public FileEntry File { get; }
    public DbArtifactClassification Classification { get; }
    public string? Detail { get; }
    public string Name => File.Name;
    public string Path => File.Path;
    public string Tooltip => string.IsNullOrEmpty(Detail) ? File.Path : $"{File.Path}\n{Detail}";
    public bool Deletable => Classification.Deletable;
    public long Size => File.Size;
    public string SizeHuman => ByteFormatter.BytesToHuman(Size);
    public DateTime Modified => File.LastWriteTimeUtc.ToLocalTime();
    public string KindLabel => Classification.KindLabel;
    public string RiskLabel => Classification.Risk switch
    {
        DbRisk.Safe => "Seguro",
        DbRisk.Caution => "Precaución",
        _ => "No borrar",
    };
    public Brush RiskColor => Classification.Risk switch
    {
        DbRisk.Safe => CategoryVisuals.RiskSafe,
        DbRisk.Caution => CategoryVisuals.RiskCaution,
        _ => CategoryVisuals.RiskDanger,
    };
}

/// <summary>Fila de la grilla de volúmenes de Docker (presentación).</summary>
public sealed class VolumeRow
{
    public VolumeRow(DockerVolume volume) => Volume = volume;

    public DockerVolume Volume { get; }
    public string Name => Volume.Name;
    public bool InUse => Volume.InUse;
    public long SizeBytes => Volume.SizeBytes;
    public string SizeHuman => ByteFormatter.BytesToHuman(SizeBytes);
    public string State => Volume.InUse ? "En uso" : "Sin uso";
}

/// <summary>Regla de limpieza con su casilla "activa" (TwoWay) para editar desde la UI.</summary>
public sealed class RuleRow : INotifyPropertyChanged
{
    private bool _enabled;

    public RuleRow(CleanupRule rule)
    {
        Rule = rule;
        _enabled = rule.Enabled;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CleanupRule Rule { get; }
    public string Name => Rule.Name;
    public string TargetPath => CleanupRuleStore.ExpandPath(Rule.Path);
    public string Pattern => Rule.Pattern;
    public string AgeLabel => Rule.MinAgeDays <= 0 ? "Cualquier fecha" : $"Más de {Rule.MinAgeDays} días";
    public string ActionLabel => Rule.Action == CleanupAction.Permanent ? "Permanente" : "Papelera";
    public string AdminLabel => Rule.RequiresAdmin ? "Sí" : "No";

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            Rule.Enabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
        }
    }
}

/// <summary>Fila de la vista previa de limpieza (presentación).</summary>
public sealed class CandidateRow
{
    public CandidateRow(CleanupCandidate candidate) => Candidate = candidate;

    public CleanupCandidate Candidate { get; }
    public string RuleName => Candidate.RuleName;
    public string Path => Candidate.Path;
    public string Tooltip => Candidate.Path;
    public long SizeBytes => Candidate.SizeBytes;
    public string SizeHuman => ByteFormatter.BytesToHuman(SizeBytes);
    public string ActionLabel => Candidate.Action == CleanupAction.Permanent ? "Permanente" : "Papelera";
    public DateTime Modified => Candidate.LastWriteUtc == DateTime.MinValue
        ? DateTime.MinValue
        : Candidate.LastWriteUtc.ToLocalTime();
}

/// <summary>Fila de la grilla de contenedores Docker en WSL / Docker.</summary>
public sealed class ContainerRow
{
    public ContainerRow(DockerContainer container) => Container = container;

    public DockerContainer Container { get; }
    public string Name => Container.Name;
    public string Image => Container.Image;
    public string Status => Container.Status;
    public bool IsRunning => Container.IsRunning;
    public bool IsSqlServer => Container.IsSqlServer;
    public string StateLabel => Container.IsRunning ? "Corriendo" : "Detenido";
    public Brush StateColor => Container.IsRunning ? CategoryVisuals.RiskSafe : CategoryVisuals.RiskCaution;
}

/// <summary>Fila de la grilla de artefactos de proyectos (node_modules, bin, obj, .venv...).</summary>
public sealed class ProjectArtifactRow : INotifyPropertyChanged
{
    private bool _isSelected;

    public ProjectArtifactRow(ProjectArtifact artifact) => Artifact = artifact;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public ProjectArtifact Artifact { get; }
    public string ProjectName => Artifact.ProjectName;
    public string Kind => Artifact.Kind;
    public string FolderName => System.IO.Path.GetFileName(Artifact.Path);
    public string Path => Artifact.Path;
    public string Tooltip => Artifact.Path;
    public long SizeBytes => Artifact.SizeBytes;
    public string SizeHuman => ByteFormatter.BytesToHuman(SizeBytes);
    public DateTime Modified => Artifact.LastWriteUtc == DateTime.MinValue
        ? DateTime.MinValue
        : Artifact.LastWriteUtc.ToLocalTime();
}

/// <summary>Fila compacta del top de procesos consumidores de RAM.</summary>
public sealed class TopProcessRow
{
    public TopProcessRow(ProcessMemoryInfo info, long maxBytes)
    {
        DisplayName = info.InstanceCount > 1 ? $"{info.Name} ({info.InstanceCount})" : info.Name;
        WorkingSetBytes = info.WorkingSetBytes;
        MaxBytes = Math.Max(1, maxBytes);
        SizeHuman = ByteFormatter.BytesToHuman(info.WorkingSetBytes);
    }

    public string DisplayName { get; }
    public long WorkingSetBytes { get; }
    public long MaxBytes { get; }
    public string SizeHuman { get; }
}

using DiskSpaceMonitor.Core;
using Xunit;

namespace DiskSpaceMonitor.Core.Tests;

public class CleanupRuleStoreTests
{
    [Fact]
    public void DefaultRules_AreNotEmptyAndSensible()
    {
        var rules = CleanupRuleStore.DefaultRules();
        Assert.NotEmpty(rules);
        Assert.Contains(rules, r => r.Pattern.Contains(".bak"));
        Assert.All(rules, r => Assert.False(string.IsNullOrWhiteSpace(r.Name)));
    }

    [Fact]
    public void SaveAndLoad_RoundTripsProperties()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "rules.json");
            var rules = new List<CleanupRule>
            {
                new()
                {
                    Name = "Test", Path = "%TEMP%", Pattern = "*.tmp", Recursive = false,
                    IncludeDirectories = true, MinAgeDays = 7, MinSizeBytes = 1024,
                    Action = CleanupAction.Permanent, RequiresAdmin = true, Enabled = false,
                },
            };

            CleanupRuleStore.Save(path, rules);
            var loaded = CleanupRuleStore.Load(path);

            var rule = Assert.Single(loaded);
            Assert.Equal("Test", rule.Name);
            Assert.Equal("*.tmp", rule.Pattern);
            Assert.False(rule.Recursive);
            Assert.True(rule.IncludeDirectories);
            Assert.Equal(7, rule.MinAgeDays);
            Assert.Equal(1024, rule.MinSizeBytes);
            Assert.Equal(CleanupAction.Permanent, rule.Action);
            Assert.True(rule.RequiresAdmin);
            Assert.False(rule.Enabled);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Load_MissingFileReturnsDefaults()
    {
        var loaded = CleanupRuleStore.Load(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.json"));
        Assert.NotEmpty(loaded);
    }

    [Fact]
    public void ExpandPath_ExpandsEnvironmentVariables()
    {
        var expanded = CleanupRuleStore.ExpandPath("%TEMP%");
        Assert.DoesNotContain("%TEMP%", expanded);
        Assert.False(string.IsNullOrWhiteSpace(expanded));
    }

    [Fact]
    public void MergeMissingDefaults_AppendsNewRulesWithoutOverwritingExisting()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "rules.json");
            CleanupRuleStore.Save(path, new[]
            {
                new CleanupRule { Name = "Temp de usuario", Path = "%TEMP%", Enabled = false },
                new CleanupRule { Name = "Mi regla custom", Path = @"D:\tmp", Enabled = true },
            });

            var added = CleanupRuleStore.MergeMissingDefaults(path);
            var loaded = CleanupRuleStore.Load(path);

            Assert.True(added >= 5);
            Assert.False(loaded.Single(r => r.Name == "Temp de usuario").Enabled);
            Assert.Contains(loaded, r => r.Name == "Mi regla custom");
            Assert.Contains(loaded, r => r.Name == "Crash dumps de apps (.dmp)");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

public class AppSettingsTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsAdminNoticeFlag()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            var defaults = AppSettings.Load(path);
            Assert.False(defaults.AdminNoticeShown);
            Assert.True(defaults.MinimizeToTrayOnClose);

            AppSettings.Save(path, new AppSettings { AdminNoticeShown = true, MinimizeToTrayOnClose = false });
            var loaded = AppSettings.Load(path);
            Assert.True(loaded.AdminNoticeShown);
            Assert.False(loaded.MinimizeToTrayOnClose);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

public class CleanupPlannerTests
{
    [Fact]
    public void Plan_FiltersByPatternAndAge()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var oldFile = Path.Combine(root.FullName, "old.bak");
            var newFile = Path.Combine(root.FullName, "new.bak");
            var other = Path.Combine(root.FullName, "notes.txt");
            File.WriteAllBytes(oldFile, new byte[100]);
            File.WriteAllBytes(newFile, new byte[100]);
            File.WriteAllBytes(other, new byte[100]);
            File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-40));

            var rules = new List<CleanupRule>
            {
                new() { Name = "bak", Path = root.FullName, Pattern = "*.bak", Recursive = true, MinAgeDays = 30 },
            };

            var candidates = CleanupPlanner.Plan(rules);

            var candidate = Assert.Single(candidates);
            Assert.Equal(oldFile, candidate.Path);
            Assert.Equal(100, candidate.SizeBytes);
            Assert.False(candidate.IsDirectory);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Plan_IncludeDirectories_ReturnsTopLevelDirectoryWithSize()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cache = root.CreateSubdirectory("cache");
            File.WriteAllBytes(Path.Combine(cache.FullName, "blob.bin"), new byte[250]);
            File.WriteAllBytes(Path.Combine(root.FullName, "loose.tmp"), new byte[10]);

            var rules = new List<CleanupRule>
            {
                new() { Name = "todo", Path = root.FullName, Pattern = "*", Recursive = true, IncludeDirectories = true },
            };

            var candidates = CleanupPlanner.Plan(rules);

            var directoryCandidate = candidates.Single(c => c.IsDirectory);
            Assert.Equal(cache.FullName, directoryCandidate.Path);
            Assert.Equal(250, directoryCandidate.SizeBytes);
            Assert.Contains(candidates, c => c.Path.EndsWith("loose.tmp", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Plan_IgnoresDisabledRulesAndMissingPaths()
    {
        var rules = new List<CleanupRule>
        {
            new() { Name = "off", Path = "%TEMP%", Enabled = false },
            new() { Name = "missing", Path = @"C:\definitely\not\here", Enabled = true },
        };

        Assert.Empty(CleanupPlanner.Plan(rules));
    }

    [Fact]
    public void Execute_PermanentlyDeletesAndCountsBytes()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(root.FullName, "gone.tmp");
            File.WriteAllBytes(file, new byte[500]);

            var candidates = new List<CleanupCandidate>
            {
                new("test", file, 500, DateTime.UtcNow, false, CleanupAction.Permanent, false),
            };

            var execution = CleanupPlanner.Execute(candidates);

            Assert.Equal(1, execution.Deleted);
            Assert.Equal(0, execution.Failed);
            Assert.Equal(500, execution.CandidateBytes);
            Assert.False(File.Exists(file));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Execute_CountsLockedFilesAsFailed()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(root.FullName, "locked.tmp");
            File.WriteAllBytes(file, new byte[16]);

            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var candidates = new List<CleanupCandidate>
                {
                    new("test", file, 16, DateTime.UtcNow, false, CleanupAction.Permanent, false),
                };

                var execution = CleanupPlanner.Execute(candidates);

                Assert.Equal(0, execution.Deleted);
                Assert.Equal(1, execution.Failed);
                Assert.True(File.Exists(file));
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

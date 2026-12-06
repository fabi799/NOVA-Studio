using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Nova;

public sealed record SchemaMetadata(int Version, DateTimeOffset MigratedAtUtc, string AppVersion);

public sealed record MigrationResult(bool Migrated, int FromVersion, int ToVersion, string? BackupDirectory);

/// <summary>
/// Versioned storage migration engine (NOVA Studio 4.0 -> 5.0) with real pre-migration backups and safe rollback.
/// </summary>
public static class MigrationService
{
    public const int CurrentSchemaVersion = 2;

    public static MigrationResult MigrateIfNeeded(string dataRoot)
    {
        Directory.CreateDirectory(dataRoot);
        string schemaFile = Path.Combine(dataRoot, "schema.json");
        int currentVersion = ReadSchemaVersion(schemaFile);
        if (currentVersion >= CurrentSchemaVersion)
        {
            return new MigrationResult(false, currentVersion, currentVersion, null);
        }

        string[] candidateFiles = ["settings.json", "performance.json", "autosave.json"];
        bool hasExistingData = candidateFiles.Any(f => File.Exists(Path.Combine(dataRoot, f)))
            || (Directory.Exists(Path.Combine(dataRoot, "projects")) && Directory.GetFiles(Path.Combine(dataRoot, "projects"), "*.json").Length > 0);

        string? backupDir = null;
        if (hasExistingData)
        {
            backupDir = CreateBackup(dataRoot, $"v{currentVersion}-to-v{CurrentSchemaVersion}");
        }

        // Migrate v1 (NOVA 4.0) performance.json profile names losslessly
        string perfPath = Path.Combine(dataRoot, "performance.json");
        if (File.Exists(perfPath))
        {
            PerformanceOptions opts = SafeFiles.Read<PerformanceOptions>(perfPath, Configuration.Normalize);
            if (opts.Profile == "Ahorro de recursos") opts.Profile = "Eficiencia";
            else if (opts.Profile == "Máxima fluidez") opts.Profile = "Fluidez";
            Store.Atomic(perfPath, Store.Serialize(opts));
        }

        SchemaMetadata meta = new(CurrentSchemaVersion, DateTimeOffset.UtcNow, "5.0.0");
        Store.Atomic(schemaFile, Store.Serialize(meta));
        return new MigrationResult(true, currentVersion, CurrentSchemaVersion, backupDir);
    }

    public static string CreateBackup(string dataRoot, string label = "manual")
    {
        string backupRoot = Path.Combine(dataRoot, "backups");
        string safeLabel = string.Concat(label.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'));
        string backupDir = Path.Combine(backupRoot, $"{safeLabel}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(backupDir);

        foreach (string file in new[] { "settings.json", "performance.json", "autosave.json", "favorites.json", "schema.json" })
        {
            string src = Path.Combine(dataRoot, file);
            if (File.Exists(src))
            {
                File.Copy(src, Path.Combine(backupDir, file), overwrite: true);
            }
        }

        string projectsSrc = Path.Combine(dataRoot, "projects");
        if (Directory.Exists(projectsSrc))
        {
            string projectsDst = Path.Combine(backupDir, "projects");
            Directory.CreateDirectory(projectsDst);
            foreach (string pf in Directory.GetFiles(projectsSrc, "*.json"))
            {
                File.Copy(pf, Path.Combine(projectsDst, Path.GetFileName(pf)), overwrite: true);
            }
        }

        return backupDir;
    }

    public static IReadOnlyList<string> ListBackups(string dataRoot)
    {
        string backupRoot = Path.Combine(dataRoot, "backups");
        if (!Directory.Exists(backupRoot))
        {
            return Array.Empty<string>();
        }
        return Directory.GetDirectories(backupRoot)
            .OrderByDescending(Directory.GetCreationTimeUtc)
            .ToArray();
    }

    public static void RestoreBackup(string dataRoot, string backupDir)
    {
        string fullRoot = Path.GetFullPath(dataRoot);
        string fullBackups = Path.GetFullPath(Path.Combine(fullRoot, "backups")) + Path.DirectorySeparatorChar;
        string fullBackup = Path.GetFullPath(backupDir);
        if (!fullBackup.StartsWith(fullBackups, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(fullBackup))
        {
            throw new InvalidDataException("Carpeta de copia de seguridad no válida.");
        }

        string[] rootFiles = ["settings.json", "performance.json", "autosave.json", "favorites.json", "schema.json"];
        List<(string DestPath, string Content)> staged = new();

        // 1. Pre-validate every file in the backup BEFORE mutating live data
        foreach (string file in rootFiles)
        {
            string src = Path.Combine(fullBackup, file);
            if (!File.Exists(src)) continue;
            string content = File.ReadAllText(src);
            ValidateBackupFile(file, content);
            staged.Add((Path.Combine(fullRoot, file), content));
        }

        string projectsBackup = Path.Combine(fullBackup, "projects");
        if (Directory.Exists(projectsBackup))
        {
            string projectsDst = Path.Combine(fullRoot, "projects");
            foreach (string pf in Directory.GetFiles(projectsBackup, "*.json"))
            {
                string content = File.ReadAllText(pf);
                ValidateBackupProject(content);
                staged.Add((Path.Combine(projectsDst, Path.GetFileName(pf)), content));
            }
        }

        if (staged.Count == 0)
        {
            throw new InvalidDataException("La copia de seguridad seleccionada no contiene archivos restaurables.");
        }

        // 2. Create pre-restore safety snapshot of current live data
        string? safetyBackup = null;
        bool hasLive = rootFiles.Any(f => File.Exists(Path.Combine(fullRoot, f)))
            || (Directory.Exists(Path.Combine(fullRoot, "projects")) && Directory.GetFiles(Path.Combine(fullRoot, "projects"), "*.json").Length > 0);
        if (hasLive)
        {
            safetyBackup = CreateBackup(fullRoot, "pre-restore");
        }

        // 3. Apply staged files atomically; rollback from safety snapshot on any write failure
        try
        {
            foreach ((string destPath, string content) in staged)
            {
                Store.Atomic(destPath, content);
            }
        }
        catch
        {
            if (!string.IsNullOrEmpty(safetyBackup) && Directory.Exists(safetyBackup))
            {
                try
                {
                    RestoreRawUnchecked(fullRoot, safetyBackup, rootFiles);
                }
                catch (Exception rbEx)
                {
                    Store.Log(rbEx);
                }
            }
            throw;
        }
    }

    private static void ValidateBackupFile(string fileName, string content)
    {
        try
        {
            using JsonDocument _ = JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Archivo de respaldo corrupto ({fileName}): {ex.Message}", ex);
        }

        if (string.Equals(fileName, "autosave.json", StringComparison.OrdinalIgnoreCase))
        {
            ValidateBackupProject(content);
        }
        else if (string.Equals(fileName, "settings.json", StringComparison.OrdinalIgnoreCase))
        {
            if (JsonSerializer.Deserialize<Preferences>(content, Store.Json) == null)
                throw new InvalidDataException("settings.json vacío en copia de seguridad.");
        }
        else if (string.Equals(fileName, "performance.json", StringComparison.OrdinalIgnoreCase))
        {
            if (JsonSerializer.Deserialize<PerformanceOptions>(content, Store.Json) == null)
                throw new InvalidDataException("performance.json vacío en copia de seguridad.");
        }
    }

    private static void ValidateBackupProject(string content)
    {
        Project? proj = JsonSerializer.Deserialize<Project>(content, Store.Json);
        if (proj == null)
        {
            throw new InvalidDataException("Proyecto vacío en copia de seguridad.");
        }
        Store.Validate(proj);
    }

    private static void RestoreRawUnchecked(string fullRoot, string sourceDir, string[] rootFiles)
    {
        foreach (string file in rootFiles)
        {
            string src = Path.Combine(sourceDir, file);
            if (File.Exists(src))
            {
                Store.Atomic(Path.Combine(fullRoot, file), File.ReadAllText(src));
            }
        }
        string projectsBackup = Path.Combine(sourceDir, "projects");
        if (Directory.Exists(projectsBackup))
        {
            string projectsDst = Path.Combine(fullRoot, "projects");
            Directory.CreateDirectory(projectsDst);
            foreach (string pf in Directory.GetFiles(projectsBackup, "*.json"))
            {
                Store.Atomic(Path.Combine(projectsDst, Path.GetFileName(pf)), File.ReadAllText(pf));
            }
        }
    }

    private static int ReadSchemaVersion(string schemaFile)
    {
        if (!File.Exists(schemaFile))
        {
            return 1;
        }
        try
        {
            SchemaMetadata? meta = JsonSerializer.Deserialize<SchemaMetadata>(File.ReadAllText(schemaFile), Store.Json);
            return meta?.Version ?? 1;
        }
        catch
        {
            return 1;
        }
    }
}

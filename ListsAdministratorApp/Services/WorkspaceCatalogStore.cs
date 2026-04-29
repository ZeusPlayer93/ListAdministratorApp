using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ListsAdministratorApp.Services;

public sealed class WorkspaceCatalogStore
{
    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
    };

    public WorkspaceCatalogStore()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ListsAdministratorApp");

        Directory.CreateDirectory(folder);
        _filePath = Path.Combine(folder, "workspaces.json");
    }

    public IReadOnlyList<string> Load()
    {
        return LoadState().Roots;
    }

    public void Save(IEnumerable<string> roots)
    {
        Save(roots, LoadState().LastSelectedRootPath);
    }

    public void Save(IEnumerable<string> roots, string? lastSelectedRootPath)
    {
        var data = new WorkspaceCatalogData
        {
            Roots = roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            LastSelectedRootPath = lastSelectedRootPath,
        };

        var json = JsonSerializer.Serialize(data, _jsonOptions);
        File.WriteAllText(_filePath, json);
    }

    public string? LoadLastSelectedRootPath()
    {
        return LoadState().LastSelectedRootPath;
    }

    private WorkspaceCatalogData LoadState()
    {
        if (!File.Exists(_filePath))
        {
            return new WorkspaceCatalogData();
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var data = JsonSerializer.Deserialize<WorkspaceCatalogData>(json, _jsonOptions);
            if (data is null)
            {
                return new WorkspaceCatalogData();
            }

            data.Roots = data.Roots.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
            return data;
        }
        catch
        {
            return new WorkspaceCatalogData();
        }
    }

    private sealed class WorkspaceCatalogData
    {
        public string[] Roots { get; set; } = Array.Empty<string>();

        public string? LastSelectedRootPath { get; set; }
    }
}

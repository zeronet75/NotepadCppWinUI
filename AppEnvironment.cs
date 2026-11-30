using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Windows.ApplicationModel;
using Windows.Storage;

namespace NotepadCppWinUI;

/// <summary>
/// Rutas y datos según el modo de ejecución: paquete MSIX o portable (sin identidad).
/// </summary>
internal static class AppEnvironment
{
    public static bool IsPackaged { get; } = DetectPackaged();

    private static bool DetectPackaged()
    {
        try
        {
            _ = Package.Current.Id;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string DataDirectory
    {
        get
        {
            if (IsPackaged)
            {
                try { return ApplicationData.Current.LocalFolder.Path; } catch { }
            }
            var dir = Path.Combine(AppContext.BaseDirectory, "Data");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ManualFile
    {
        get
        {
            var local = Path.Combine(AppContext.BaseDirectory, "Manual.html");
            if (File.Exists(local)) return local;
            try
            {
                var packaged = Path.Combine(Package.Current.InstalledLocation.Path, "Manual.html");
                if (File.Exists(packaged)) return packaged;
            }
            catch { }
            return local;
        }
    }

    public static string Version
    {
        get
        {
            try
            {
                var v = Package.Current.Id.Version;
                return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
            }
            catch
            {
                return typeof(AppEnvironment).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            }
        }
    }
}

/// <summary>
/// Almacén de ajustes: LocalSettings en MSIX; settings.json junto al EXE en portable.
/// </summary>
internal static class SettingsStore
{
    private static readonly Dictionary<string, object> Values = Load();

    private static string FilePath => Path.Combine(AppEnvironment.DataDirectory, "settings.json");

    private static Dictionary<string, object> Load()
    {
        var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (AppEnvironment.IsPackaged)
        {
            try
            {
                foreach (var pair in ApplicationData.Current.LocalSettings.Values)
                    dict[pair.Key] = pair.Value;
            }
            catch { }
            return dict;
        }

        try
        {
            if (!File.Exists(FilePath)) return dict;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                dict[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? "",
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => property.Value.GetDouble(),
                    _ => property.Value.ToString(),
                };
            }
        }
        catch { }
        return dict;
    }

    public static bool TryGetValue(string key, out object? value) => Values.TryGetValue(key, out value);

    public static void Set(string key, object value)
    {
        Values[key] = value;
        Persist();
    }

    public static void Remove(string key)
    {
        Values.Remove(key);
        if (AppEnvironment.IsPackaged)
        {
            try { ApplicationData.Current.LocalSettings.Values.Remove(key); } catch { }
        }
        Persist();
    }

    private static void Persist()
    {
        if (AppEnvironment.IsPackaged)
        {
            try
            {
                var target = ApplicationData.Current.LocalSettings.Values;
                foreach (var pair in Values)
                    target[pair.Key] = pair.Value;
            }
            catch { }
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(Values, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch { }
    }
}

using System.IO;
using System.Text.Json;

namespace ConerClean.Services;

/// <summary>사용자 로컬 설정(%LOCALAPPDATA%\ConerClean\settings.json) 읽기/쓰기.</summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>지정 출력 폴더. null 또는 공백이면 기본값(원본과 같은 폴더).</summary>
    public string? OutputDirectory { get; set; }

    public static string GetSettingsPath()
    {
        string? overrideDir = Environment.GetEnvironmentVariable("CONERCLEAN_SETTINGS_DIR");
        string baseDir = !string.IsNullOrWhiteSpace(overrideDir)
            ? overrideDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConerClean");
        return Path.Combine(baseDir, "settings.json");
    }

    public static AppSettings Load()
    {
        try
        {
            string path = GetSettingsPath();
            if (!File.Exists(path))
                return new AppSettings();

            string json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            if (string.IsNullOrWhiteSpace(settings.OutputDirectory))
                settings.OutputDirectory = null;
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        string path = GetSettingsPath();
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        OutputDirectory = string.IsNullOrWhiteSpace(OutputDirectory) ? null : OutputDirectory.Trim();
        string json = JsonSerializer.Serialize(this, JsonOptions);

        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }
}

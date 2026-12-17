using System;
using System.IO;
using System.Text.Json;

namespace WeTypeImeCompat;

internal static class ConfigurationMigration
{
    internal static PluginConfiguration? Load(FileInfo current, Func<PluginConfiguration?> read,
        Action<PluginConfiguration> save, Action<string> info, Action<Exception> error, Action<Exception> saveError)
    {
        try
        {
            // GetPluginConfig also lets Dalamud recover its own stored copy.
            var existing = read();
            if (existing != null || File.Exists(current.FullName))
                return existing;

            var legacy = Path.Combine(current.DirectoryName!, "WeTypeGameInput.json");
            string json;
            try
            {
                json = File.ReadAllText(legacy);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }

            // Read into a fixed type, ignoring legacy Newtonsoft $type metadata.
            var migrated = JsonSerializer.Deserialize<PluginConfiguration>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new JsonException("Empty legacy configuration.");

            if (File.Exists(current.FullName))
                return read();

            try
            {
                save(migrated);
            }
            catch (Exception ex)
            {
                saveError(ex);
                return migrated;
            }
            info("WeTypeImeCompat imported WeTypeGameInput settings.");
            return migrated;
        }
        catch (Exception ex)
        {
            error(ex);
            return null;
        }
    }
}

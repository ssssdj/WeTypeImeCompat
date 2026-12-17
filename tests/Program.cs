using System.Text.Json;
using WeTypeImeCompat;

var temp = Directory.CreateTempSubdirectory();
try
{
    var current = new FileInfo(Path.Combine(temp.FullName, "WeTypeImeCompat.json"));
    var old = Path.Combine(temp.FullName, "WeTypeGameInput.json");
    int writes = 0, errors = 0;
    PluginConfiguration? Run(bool fail = false) => ConfigurationMigration.Load(current,
        () => null, value =>
        {
            if (fail) throw new IOException();
            writes++;
            File.WriteAllText(current.FullName, JsonSerializer.Serialize(value));
        }, Console.WriteLine, _ => errors++, _ => errors++);

    if (Run() != null || errors != 0) throw new Exception("No legacy file");
    File.WriteAllText(old, "{");
    if (Run() != null || errors != 1) throw new Exception("Malformed JSON");
    const string legacy = """{"$type":"WeTypeGameInput.PluginConfiguration, WeTypeGameInput","Mode":"cancel","Enabled":false}""";
    File.WriteAllText(old, legacy);
    if (PluginConfiguration.Read(Run(true)) != (ImeMode.Cancel, false) || errors != 2 || File.Exists(current.FullName)) throw new Exception("Save failure");
    if (Run() is not {Version: 2, Mode: "cancel", Enabled: false} || File.ReadAllText(old) != legacy)
        throw new Exception("Import");
    var saved = File.ReadAllText(current.FullName);
    File.WriteAllText(old, "{}");
    Run();
    if (writes != 1 || saved != File.ReadAllText(current.FullName)) throw new Exception("Overwrite");
    File.Delete(current.FullName);
    if (PluginConfiguration.Read(Run()) != (ImeMode.Isolate, true)) throw new Exception("Defaults");
    if (PluginConfiguration.Read(new() { Mode = "observe" }).Enabled) throw new Exception("Legacy mode");
    Console.WriteLine("Migration tests passed");
    ImeTests.Run();
}
finally
{
    temp.Delete(true);
}

// Minimal host contract for tests outside the game.
namespace Dalamud.Configuration
{
    public interface IPluginConfiguration { int Version { get; set; } }
}

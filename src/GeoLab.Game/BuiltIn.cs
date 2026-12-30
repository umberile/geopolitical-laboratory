using System.Reflection;

namespace GeoLab.Game;

/// <summary>
/// The fonts and scenarios that are stored inside the program, so that the program works as a
/// single file with nothing beside it.
/// </summary>
internal static class BuiltIn
{
    private const string ScenarioFolder = "scenarios/";

    public static IReadOnlyList<string> Scenarios { get; } = Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(n => n.StartsWith(ScenarioFolder, StringComparison.Ordinal)).Select(n => n[ScenarioFolder.Length..])
        .Order(StringComparer.Ordinal).ToArray();

    public static byte[] Font(string name) => Read("fonts/" + name);

    public static string Scenario(string name)
    {
        using var reader = new StreamReader(new MemoryStream(Read(ScenarioFolder + name)));
        return reader.ReadToEnd();
    }

    private static byte[] Read(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException($"{name} is missing from the program.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}

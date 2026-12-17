namespace PMIS.Data;

public static class FormationDirectory
{
    public static IReadOnlyList<string> Names { get; } = LoadNames();

    private static IReadOnlyList<string> LoadNames()
    {
        using var stream = typeof(FormationDirectory).Assembly.GetManifestResourceStream("PMIS.Data.Formations.txt")
            ?? throw new InvalidOperationException("The formation directory is missing.");
        using var reader = new StreamReader(stream);
        var names = new List<string>();
        while (reader.ReadLine() is { } name)
            names.Add(name);
        return names.AsReadOnly();
    }
}

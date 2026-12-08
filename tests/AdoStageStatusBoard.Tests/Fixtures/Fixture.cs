namespace AdoStageStatusBoard.Tests.Fixtures;

/// <summary>Reads recorded Azure DevOps responses copied next to the test assembly.</summary>
internal static class Fixture
{
    public static string Read(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    }
}

namespace AspireStarter.Cli.Tests;

// One ReactBuildFixture for every class that reads the bundle. As two class fixtures they built the
// same app at the same time, and Vite 8.4 refuses a second build of a project while one is running.
[CollectionDefinition(Name)]
public sealed class ReactBuildCollection : ICollectionFixture<ReactBuildFixture>
{
    public const string Name = "React build";
}

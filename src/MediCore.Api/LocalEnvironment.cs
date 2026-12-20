namespace MediCore.Api;

public static class LocalEnvironment
{
    public static void LoadIfDevelopment()
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        if (!string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase)) return;
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var file = Path.Combine(directory.FullName, ".env.local");
            if (File.Exists(file))
            {
                foreach (var line in File.ReadLines(file))
                {
                    var value = line.Trim();
                    if (value.Length == 0 || value.StartsWith('#')) continue;
                    var separator = value.IndexOf('=');
                    if (separator < 1) throw new InvalidOperationException("Invalid .env.local entry.");
                    var key = value[..separator].Trim();
                    if (Environment.GetEnvironmentVariable(key) is null)
                        Environment.SetEnvironmentVariable(key, value[(separator + 1)..]);
                }
                return;
            }
            directory = directory.Parent;
        }
    }
}

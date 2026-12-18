using LiftArena.Host.Platform;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace LiftArena.IntegrationTests;

/// <summary>#205: the public development keys never run outside Development.</summary>
public class DevelopmentSecretsTests
{
    private static IConfiguration Config(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))).Build();

    [Fact]
    public void Outside_development_a_development_key_stops_the_app_naming_the_setting_not_the_value()
    {
        var config = Config(("Auth:SigningKey", "development-only-signing-key-change-me-0123456789"), ("CheckIn:MasterKey", "a-real-secret-from-key-vault-0123456789"));

        var error = Should.Throw<InvalidOperationException>(() => DevelopmentSecrets.EnsureNoneOutsideDevelopment(config, new Environment("Production")));
        error.Message.ShouldContain("Auth:SigningKey");
        error.Message.ShouldNotContain("CheckIn:MasterKey");
        error.Message.ShouldNotContain("change-me", Case.Insensitive);
    }

    [Fact]
    public void Development_may_use_them_and_real_secrets_pass_everywhere()
    {
        Should.NotThrow(() => DevelopmentSecrets.EnsureNoneOutsideDevelopment(Config(("Auth:SigningKey", "development-only-x")), new Environment("Development")));
        Should.NotThrow(() => DevelopmentSecrets.EnsureNoneOutsideDevelopment(Config(("Auth:SigningKey", "real-secret")), new Environment("Production")));
    }

    [Fact]
    public void Every_development_key_in_the_repository_carries_the_marker()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json");
        var keys = new ConfigurationBuilder().AddJsonFile(file).Build().AsEnumerable()
            .Where(s => s.Key.EndsWith("Key", StringComparison.Ordinal) && !string.IsNullOrEmpty(s.Value) && !s.Key.StartsWith("Stripe", StringComparison.Ordinal))
            .ToList();
        keys.ShouldNotBeEmpty();
        keys.ShouldAllBe(s => s.Value!.Contains(DevelopmentSecrets.Marker));
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "LiftArena.Host";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

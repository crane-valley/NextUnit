using Microsoft.Extensions.DependencyInjection;
using NextUnit;
using NextUnit.AspNetCore;

namespace WebApi.Sample.Tests;

[NotInParallel("WebApplicationFactory")]
public sealed class FactoryConfigurationTests
{
    [Test]
    public async Task RepeatedConfigurationComposesInRegistrationOrderAsync()
    {
        var events = new List<string>();
        await using var factory = new TestWebApplicationFactory<Program>()
            .WithWebHostBuilder(_ => events.Add("host1"))
            .WithTestServices(services =>
            {
                events.Add("services1");
                services.AddSingleton(new Marker());
            })
            .WithWebHostBuilder(_ => events.Add("host2"))
            .WithTestServices(_ => events.Add("services2"));

        _ = factory.Services;
        Assert.Equal("host1,host2,services1,services2", string.Join(",", events));
        Assert.NotNull(factory.GetRequiredService<Marker>());
        Assert.Throws<InvalidOperationException>(() => factory.WithTestServices(_ => { }));
        Assert.Throws<InvalidOperationException>(() => factory.WithWebHostBuilder(_ => { }));
    }

    [Test]
    public async Task MissingConfigurationFailsBeforeStartingTheHostAsync()
    {
        await using var factory = new TestWebApplicationFactory<Program>();
        Assert.Throws<ArgumentNullException>(() => factory.WithWebHostBuilder(null!));
        Assert.Throws<ArgumentNullException>(() => factory.WithTestServices(null!));
    }

    private sealed class Marker;
}

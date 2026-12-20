using Microsoft.Extensions.DependencyInjection;
using NextUnit;

namespace WebApi.Sample.Tests;

/// <summary>
/// Tests demonstrating service resolution from the test fixture.
/// </summary>
[NotInParallel("WebApplicationFactory")]
public class ServiceResolutionTests : WebApiTestBase
{
    [Test]
    public void GetRequiredService_ReturnsWeatherService()
    {
        var weatherService = GetRequiredService<IWeatherService>();

        Assert.NotNull(weatherService);
    }

    [Test]
    public void GetService_ReturnsWeatherService()
    {
        var weatherService = GetService<IWeatherService>();

        Assert.NotNull(weatherService);
    }

    [Test]
    public void GetService_UnregisteredService_ReturnsNull()
    {
        var service = GetService<IUnregisteredService>();

        Assert.Null(service);
    }

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.AddScoped<ScopedService>();
    }

    private sealed class ScopedService;

    [Test]
    public void CreateScope_AllowsScopedServiceResolution()
    {
        using var first = CreateScope();
        using var second = CreateScope();

        var service = first.ServiceProvider.GetRequiredService<ScopedService>();
        Assert.Same(service, first.ServiceProvider.GetRequiredService<ScopedService>());
        Assert.NotSame(service, second.ServiceProvider.GetRequiredService<ScopedService>());
    }

    [Test]
    public void WeatherService_GetForecast_ReturnsData()
    {
        var weatherService = GetRequiredService<IWeatherService>();

        var forecasts = weatherService.GetForecast();

        Assert.NotEmpty(forecasts);
    }
}

// Dummy interface for testing unregistered service
public interface IUnregisteredService { }

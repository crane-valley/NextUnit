using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NextUnit;
using NextUnit.AspNetCore;

namespace WebApi.Sample.Tests;

/// <summary>
/// Integration tests demonstrating service mocking with NextUnit.AspNetCore.
/// </summary>
[NotInParallel("WebApplicationFactory")]
public class WeatherApiWithMockTests : WebApiTestBase
{
    protected override void ConfigureTestServices(IServiceCollection services)
    {
        // Replace IWeatherService with a mock implementation
        services.Replace<IWeatherService>(new MockWeatherService());
    }

    [Test]
    public async Task GetWeatherForecast_WithMock_ReturnsMockedDataAsync()
    {
        var forecasts = await Client.GetFromJsonAsync<WeatherForecast[]>("/weatherforecast");

        Assert.NotNull(forecasts);
        var result = forecasts!;
        Assert.Single(result);
        Assert.Equal("MockCity", result[0].City);
        Assert.Equal(25, result[0].TemperatureC);
    }

    [Test]
    public async Task GetWeatherForecastByCity_WithMock_ReturnsOkForMockCityAsync()
    {
        using var response = await Client.GetAsync("/weatherforecast/MockCity");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Test]
    public async Task GetWeatherForecastByCity_WithMock_ReturnsNotFoundForOtherCitiesAsync()
    {
        using var response = await Client.GetAsync("/weatherforecast/Tokyo");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

/// <summary>
/// A mock implementation of IWeatherService for testing.
/// </summary>
public class MockWeatherService : IWeatherService
{
    private static readonly DateOnly _fixedDate = new(2026, 1, 25);

    public IEnumerable<WeatherForecast> GetForecast()
    {
        return
        [
            new WeatherForecast("MockCity", _fixedDate, 25, "Sunny")
        ];
    }

    public WeatherForecast? GetForecastForCity(string city)
    {
        if (city.Equals("MockCity", StringComparison.OrdinalIgnoreCase))
        {
            return new WeatherForecast("MockCity", _fixedDate, 25, "Sunny");
        }
        return null;
    }
}

# ASP.NET Core Integration Testing with NextUnit

This guide covers how to write integration tests for ASP.NET Core applications using NextUnit.

## Installation

Start with a NextUnit test project. The `NextUnit` package supplies the runner and generator.
`NextUnit.AspNetCore` adds the web testing helpers. This example assumes the application is in
`WebApi.Sample/` next to the new test project and targets .NET 10.

```bash
dotnet new install NextUnit.Templates
dotnet new nextunit -n WebApi.Sample.Tests
cd WebApi.Sample.Tests
dotnet add package NextUnit.AspNetCore
dotnet add reference ../WebApi.Sample/WebApi.Sample.csproj
```

If the application uses top-level statements, make its entry point accessible to the tests.
Add `public partial class Program { }` at the end of the application's `Program.cs`, as in
[the sample app](../samples/WebApi.Sample/Program.cs). Do not add an entry point to the test project.

To support custom output paths or a solution that nests the application under `samples/`,
add the following item group inside the test project's `Project` element. Adjust the assembly
name, path relative to the test project, and project filename to match your application.

```xml
<ItemGroup>
  <AssemblyAttribute Include="Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryContentRootAttribute">
    <_Parameter1>WebApi.Sample</_Parameter1>
    <_Parameter2>$([System.IO.Path]::GetFullPath('$(MSBuildProjectDirectory)/../WebApi.Sample'))</_Parameter2>
    <_Parameter3>WebApi.Sample.csproj</_Parameter3>
    <_Parameter4>0</_Parameter4>
  </AssemblyAttribute>
</ItemGroup>
```

`NextUnit.AspNetCore` provides:

- `WebApplicationTest<TEntryPoint>` - Base class for integration tests
- `TestWebApplicationFactory<TEntryPoint>` - Enhanced WebApplicationFactory
- `ServiceCollectionExtensions` - Helpers for service mocking

## Quick Start

### Basic Integration Test

Replace `UnitTest1.cs` with this example and run `dotnet run -- --minimum-expected-tests 1`.
The sample application exposes `/weatherforecast`.

```csharp
using System.Net;
using NextUnit;
using NextUnit.AspNetCore;

[NotInParallel("WebApplicationFactory")]
public class WeatherApiTests : WebApplicationTest<Program>
{
    [Test]
    public async Task GetWeatherForecast_ReturnsOk()
    {
        using var response = await Client.GetAsync("/weatherforecast");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
```

### Key Points

1. **Inherit from `WebApplicationTest<TEntryPoint>`** - `TEntryPoint` is typically your `Program` class
2. **Add `[NotInParallel("WebApplicationFactory")]`** - On each test class, or once on a shared base class of your own
3. **Use `Client` property** - Pre-configured `HttpClient` for making requests

## WebApplicationTest Base Class

The `WebApplicationTest<TEntryPoint>` base class provides:

### Properties

| Property | Description |
| ---------- | ------------- |
| `Factory` | The `TestWebApplicationFactory<TEntryPoint>` instance (lazily initialized) |
| `Client` | Pre-configured `HttpClient` (lazily initialized) |
| `IsFactoryInitialized` | Whether the factory has been created |
| `IsClientInitialized` | Whether the client has been created |

### Virtual Methods for Customization

Override these methods to customize behavior:

```csharp
[NotInParallel("WebApplicationFactory")]
public class CustomizedTests : WebApplicationTest<Program>
{
    // Configure the web host (e.g., change environment, logging)
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
    }

    // Replace services with mocks
    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.Replace<IWeatherService>(new MockWeatherService());
    }

    // Configure the HttpClient (e.g., set headers)
    protected override void ConfigureClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Add("X-Test-Header", "value");
    }
}
```

### Service Resolution

Access services from the application's DI container:

```csharp
[Test]
public void CanResolveServices()
{
    // Get required service (throws if not registered)
    var weatherService = GetRequiredService<IWeatherService>();

    // Get optional service (returns null if not registered)
    var optionalService = GetService<IOptionalService>();

    // Create a scope for scoped services
    using var scope = CreateScope();
    var scopedService = scope.ServiceProvider.GetRequiredService<IScopedService>();
}
```

## Service Mocking

### Using ServiceCollectionExtensions

The `ServiceCollectionExtensions` class provides convenient methods for replacing services:

```csharp
protected override void ConfigureTestServices(IServiceCollection services)
{
    // Replace with an instance
    services.Replace<IWeatherService>(new MockWeatherService());

    // Replace with implementation type
    services.Replace<IWeatherService, MockWeatherService>(ServiceLifetime.Scoped);

    // Replace with factory
    services.Replace<IWeatherService>(sp => new MockWeatherService(), ServiceLifetime.Singleton);

    // Remove all registrations
    services.RemoveAll<IWeatherService>();
}
```

### Complete Mock Example

Save this in a separate file alongside the basic test.

```csharp
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NextUnit;
using NextUnit.AspNetCore;

[NotInParallel("WebApplicationFactory")]
public class WeatherApiWithMockTests : WebApplicationTest<Program>
{
    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.Replace<IWeatherService>(new MockWeatherService());
    }

    [Test]
    public async Task GetWeatherForecast_WithMock_ReturnsMockedData()
    {
        var forecasts = await Client.GetFromJsonAsync<WeatherForecast[]>("/weatherforecast");

        Assert.NotNull(forecasts);
        Assert.Single(forecasts!);
        Assert.Equal("MockCity", forecasts![0].City);
    }
}

public class MockWeatherService : IWeatherService
{
    private static readonly WeatherForecast _forecast = new("MockCity", new DateOnly(2026, 1, 25), 25, "Sunny");

    public IEnumerable<WeatherForecast> GetForecast() => [_forecast];

    public WeatherForecast? GetForecastForCity(string city) =>
        string.Equals(city, _forecast.City, StringComparison.OrdinalIgnoreCase) ? _forecast : null;
}
```

## TestWebApplicationFactory

Use `TestWebApplicationFactory<TEntryPoint>` directly to configure a host for a single test.
Register callbacks before creating a client or resolving services.
Host callbacks run in registration order, followed by test-service callbacks in registration
order. Adding configuration after host configuration has started throws `InvalidOperationException`.
If host startup fails, use a fresh factory to register different callbacks.

```csharp
[NotInParallel("WebApplicationFactory")]
public class AdvancedTests
{
    [Test]
    public async Task DirectFactoryUsage()
    {
        await using var factory = new TestWebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
            })
            .WithTestServices(services =>
            {
                services.Replace<IWeatherService>(new MockWeatherService());
            });

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/weatherforecast");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
```

### Fluent API

| Method | Description |
| -------- | ------------- |
| `WithWebHostBuilder(Action<IWebHostBuilder>)` | Configure the web host |
| `WithTestServices(Action<IServiceCollection>)` | Configure test services |
| `GetRequiredService<T>()` | Get a required service |
| `GetService<T>()` | Get an optional service |
| `CreateScope()` | Create a service scope |
| `CreateAsyncScope()` | Create an async service scope |

## Important Notes

### NotInParallel Attribute

**Every test class sharing a factory needs `[NotInParallel("WebApplicationFactory")]`.**

Since 3.0.0 the attribute is inherited, so you can declare it once on a shared base class of your own
rather than on every concrete class:

```csharp
[NotInParallel("WebApplicationFactory")]
public abstract class ApiTestBase : WebApplicationTest<Program>
{
}

// Inherits the constraint
public class MyApiTests : ApiTestBase
{
    // ...
}
```

`WebApplicationTest<TEntryPoint>` itself does not declare it, deliberately: an inherited
`[NotInParallel]` cannot be opted back out of, so declaring it there would serialize every suite
using the base class against every other, including the ones that do not share a factory.

### Lazy Initialization

The `Factory` and `Client` properties are lazily initialized on first access. This means:

- No resources are allocated until you use them
- You can safely override configuration methods before accessing properties
- Disposal is handled automatically via `IDisposable`/`IAsyncDisposable`

### Disposal

`WebApplicationTest<TEntryPoint>` implements both `IDisposable` and `IAsyncDisposable`. NextUnit handles
disposal automatically after each test.

## Best Practices

1. **Use `[NotInParallel]` consistently** - All tests sharing the same `WebApplicationFactory` constraint key run serially
2. **Mock external dependencies** - Replace services that make network calls or access databases
3. **Use scopes for scoped services** - Create a scope when resolving scoped services
4. **Keep tests isolated** - Each test instance gets its own lazy factory

## Sample Project

See `samples/WebApi.Sample.Tests/` for complete examples:

- `WeatherApiTests.cs` - Basic integration tests
- `WeatherApiWithMockTests.cs` - Service mocking examples
- `ServiceResolutionTests.cs` - Service resolution patterns

## See Also

- [Getting Started](GETTING_STARTED.md)
- [Best Practices](BEST_PRACTICES.md)
- [Microsoft.AspNetCore.Mvc.Testing Documentation](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests)

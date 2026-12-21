using NextUnit;

namespace WebApi.Sample.Tests;

[NotInParallel("WebApplicationFactory")]
public sealed class WebApplicationLifetimeTests
{
    [Test]
    public async Task CleanupCanResolveExistingServicesAsync()
    {
        var fixture = new Fixture();
        var service = fixture.Service;
        await fixture.DisposeAsync();
        Assert.Same(service, fixture.Observed);
        Assert.Throws<ObjectDisposedException>(() => _ = fixture.Service);
    }

    [Test]
    public async Task FailingOverrideStillReleasesTheFactoryAsync()
    {
        var fixture = new Fixture { FailCleanup = true };
        var service = fixture.Service;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DisposeAsync().AsTask());
        Assert.Same(service, fixture.Observed);
        Assert.False(fixture.HasFactory);
        Assert.Throws<ObjectDisposedException>(() => _ = fixture.Service);
    }

    private sealed class Fixture : WebApiTestBase
    {
        public bool FailCleanup { get; init; }
        public IWeatherService? Observed { get; private set; }
        public IWeatherService Service => GetRequiredService<IWeatherService>();
        public bool HasFactory => IsFactoryInitialized;

        protected override async ValueTask DisposeAsyncCore()
        {
            Observed = Service;
            if (FailCleanup)
            {
                throw new InvalidOperationException("Cleanup failed");
            }
            await base.DisposeAsyncCore();
        }
    }
}

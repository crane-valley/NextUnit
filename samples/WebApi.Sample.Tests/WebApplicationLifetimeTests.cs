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

    [Test]
    public async Task CleanupCanInitializeServicesBeforeBaseDisposalAsync()
    {
        var fixture = new Fixture();
        await fixture.DisposeAsync();
        Assert.NotNull(fixture.Observed);
        Assert.False(fixture.HasFactory);
        Assert.Throws<ObjectDisposedException>(() => _ = fixture.Service);
    }

    [Test]
    public async Task CleanupPreservesOverrideAndClientFailuresAsync()
    {
        var fixture = new FailingFixture();
        var error = await Assert.ThrowsAsync<AggregateException>(() => fixture.DisposeAsync().AsTask());
        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Equal("Override failed", error.InnerExceptions[0].Message);
        Assert.Equal("Client failed", error.InnerExceptions[1].Message);
    }

    private sealed class FailingFixture : WebApiTestBase
    {
        protected override HttpClient CreateClient() => new FailingClient();

        protected override ValueTask DisposeAsyncCore()
        {
            _ = Client;
            throw new InvalidOperationException("Override failed");
        }
    }

    private sealed class FailingClient : HttpClient
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                throw new InvalidOperationException("Client failed");
            }
        }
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

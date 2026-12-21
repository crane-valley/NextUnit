using NextUnit;
using NextUnit.AspNetCore;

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

    [Test]
    public async Task DisposingDuringCreationDoesNotPublishAnOrphanAsync()
    {
        var fixture = new ReentrantFixture();
        Assert.Throws<ObjectDisposedException>(() => _ = fixture.ReadClient);
        Assert.Throws<ObjectDisposedException>(() => _ = fixture.ReadClient);
        await fixture.DisposeAsync();
        Assert.Equal(1, fixture.ClientDisposals);
        Assert.False(fixture.HasClient);

        var other = new ReentrantFixture();
        Assert.Throws<ObjectDisposedException>(() => _ = other.ReadFactory);
        Assert.Throws<ObjectDisposedException>(() => _ = other.ReadFactory);
        await other.DisposeAsync();
        Assert.True(other.FactoryDisposed);
        Assert.False(other.HasFactory);
    }

    [Test]
    public async Task DisposingFromCreationOnACustomContextCannotDeadlockAsync(CancellationToken token)
    {
        await Task.Run(() =>
        {
            var original = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            try
            {
                var fixture = new ReentrantFixture();
                Assert.Throws<ObjectDisposedException>(() => _ = fixture.ReadClient);
                Assert.Equal(1, fixture.ClientDisposals);
                Assert.False(fixture.HasClient);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(original);
            }
        }, token).WaitAsync(TimeSpan.FromSeconds(10), token);
    }

    [Test]
    public async Task ConcurrentDisposalDoesNotReleaseAFactoryDuringClientCreationAsync(CancellationToken token)
    {
        var timeout = TimeSpan.FromSeconds(10);
        var fixture = new ConcurrentFixture();
        var create = Task.Run(() => fixture.ReadClient, token);
        await fixture.Entered.Task.WaitAsync(timeout, token);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispose = Task.Run(async () =>
        {
            started.SetResult();
            await fixture.DisposeAsync();
        }, token);
        try
        {
            await started.Task.WaitAsync(timeout, token);
            Assert.False(fixture.Released);
        }
        finally
        {
            fixture.Resume.TrySetResult();
            await Task.WhenAll(create, dispose).WaitAsync(timeout, token);
        }
        Assert.True(fixture.Released);
        Assert.Equal(1, fixture.ClientDisposals);
        Assert.Throws<ObjectDisposedException>(() => _ = fixture.ReadClient);
    }

    private sealed class ConcurrentFixture : WebApiTestBase
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Released { get; private set; }
        public int ClientDisposals { get; private set; }
        public HttpClient ReadClient => Client;
        protected override TestWebApplicationFactory<Program> CreateFactory() => new FactoryProbe(() => Released = true);

        protected override HttpClient CreateClient()
        {
            _ = Factory;
            Entered.SetResult();
            Resume.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Assert.False(Released);
            return new ClientProbe(() => ClientDisposals++);
        }
    }

    private sealed class ReentrantFixture : WebApiTestBase
    {
        public HttpClient ReadClient => Client;
        public TestWebApplicationFactory<Program> ReadFactory => Factory;
        public bool HasFactory => IsFactoryInitialized;
        public bool HasClient => IsClientInitialized;
        public bool FactoryDisposed { get; private set; }
        public int ClientDisposals { get; private set; }

        protected override HttpClient CreateClient()
        {
            Dispose();
            return new ClientProbe(() => ClientDisposals++);
        }

        protected override TestWebApplicationFactory<Program> CreateFactory()
        {
            Dispose();
            return new FactoryProbe(() => FactoryDisposed = true);
        }
    }

    private sealed class ClientProbe(Action released) : HttpClient
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                released();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class FactoryProbe(Action released) : TestWebApplicationFactory<Program>
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                released();
            }
            base.Dispose(disposing);
        }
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

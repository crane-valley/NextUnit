using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace NextUnit.AspNetCore;

/// <summary>
/// Base class for ASP.NET Core integration tests using NextUnit.
/// </summary>
/// <typeparam name="TEntryPoint">The entry point class of the application under test, typically the Program class.</typeparam>
/// <remarks>
/// <para>
/// This class provides a test fixture that creates a <see cref="TestWebApplicationFactory{TEntryPoint}"/>
/// and <see cref="HttpClient"/> for testing ASP.NET Core applications. The factory and client are
/// lazily initialized on first access.
/// </para>
/// <para>
/// <strong>Important:</strong> A test class deriving from this one needs
/// <c>[NotInParallel("WebApplicationFactory")]</c> so that classes sharing a factory do not run
/// concurrently. This class does not declare it, because the constraint is inherited and a class that
/// declares it takes every derived class with it, with no way to opt back out. Declare it once on your
/// own shared base class instead, or on each concrete test class.
/// </para>
/// <example>
/// <code>
/// [NotInParallel("WebApplicationFactory")]
/// public class MyApiTests : WebApplicationTest&lt;Program&gt;
/// {
///     [Test]
///     public async Task GetWeather_ReturnsOk()
///     {
///         using var response = await Client.GetAsync("/weatherforecast");
///         Assert.Equal(HttpStatusCode.OK, response.StatusCode);
///     }
/// }
/// </code>
/// </example>
/// </remarks>
public abstract class WebApplicationTest<TEntryPoint> : IDisposable, IAsyncDisposable
    where TEntryPoint : class
{
    private TestWebApplicationFactory<TEntryPoint>? _factory;
    private HttpClient? _client;
    private TaskCompletionSource? _disposal;
    private bool _resourcesReleased;
    private bool _disposingFromCreation;
    private readonly object _creationLock = new();
    private readonly object _resourceLock = new();

    /// <summary>
    /// Gets the <see cref="TestWebApplicationFactory{TEntryPoint}"/> used by this test class.
    /// The factory is lazily initialized on first access.
    /// </summary>
    protected TestWebApplicationFactory<TEntryPoint> Factory =>
        Volatile.Read(ref _factory) ?? Initialize(ref _factory, CreateFactory);

    /// <summary>
    /// Gets the <see cref="HttpClient"/> configured for this test.
    /// A new client is created on first access. To get a fresh client, call <see cref="CreateClient"/>.
    /// </summary>
    protected HttpClient Client => Volatile.Read(ref _client) ?? Initialize(ref _client, CreateClient);

    private T Initialize<T>(ref T? slot, Func<T> create) where T : class, IDisposable
    {
        lock (_creationLock)
        {
            lock (_resourceLock)
            {
                ObjectDisposedException.ThrowIf(_resourcesReleased, this);
                if (slot is not null)
                {
                    return slot;
                }
            }

            // An override can synchronously dispose this fixture on a different scheduler.
            // Leave the resource lock free until we can publish or discard what it created.
            var created = create();
            lock (_resourceLock)
            {
                if (!_resourcesReleased)
                {
                    Volatile.Write(ref slot, created);
                    return created;
                }
            }
            created.Dispose();
            throw new ObjectDisposedException(GetType().FullName);
        }
    }

    /// <summary>
    /// Gets a value indicating whether the factory has been initialized.
    /// </summary>
    protected bool IsFactoryInitialized => Volatile.Read(ref _factory) is not null;

    /// <summary>
    /// Gets a value indicating whether the client has been initialized.
    /// </summary>
    protected bool IsClientInitialized => Volatile.Read(ref _client) is not null;

    /// <summary>
    /// Called to configure the web host builder before the factory is created.
    /// Override this method to customize the web host configuration.
    /// </summary>
    /// <param name="builder">The <see cref="IWebHostBuilder"/> to configure.</param>
    protected virtual void ConfigureWebHost(IWebHostBuilder builder)
    {
    }

    /// <summary>
    /// Called to configure test services for the application.
    /// Override this method to replace services with mocks or test implementations.
    /// </summary>
    /// <param name="services">The <see cref="IServiceCollection"/> to configure.</param>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }

    /// <summary>
    /// Called to configure the <see cref="HttpClient"/> after it is created.
    /// Override this method to set default headers, base address, or other client options.
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to configure.</param>
    protected virtual void ConfigureClient(HttpClient client)
    {
    }

    /// <summary>
    /// Creates the <see cref="TestWebApplicationFactory{TEntryPoint}"/>.
    /// Override this method to customize factory creation.
    /// </summary>
    /// <returns>A new <see cref="TestWebApplicationFactory{TEntryPoint}"/>.</returns>
    protected virtual TestWebApplicationFactory<TEntryPoint> CreateFactory()
    {
        return new TestWebApplicationFactory<TEntryPoint>()
            .WithWebHostBuilder(ConfigureWebHost)
            .WithTestServices(ConfigureTestServices);
    }

    /// <summary>
    /// Creates a new <see cref="HttpClient"/> from the factory.
    /// </summary>
    /// <returns>A new <see cref="HttpClient"/>.</returns>
    protected virtual HttpClient CreateClient()
    {
        var client = Factory.CreateClient();
        ConfigureClient(client);
        return client;
    }

    /// <summary>
    /// Gets a required service from the application's service provider.
    /// </summary>
    /// <typeparam name="TService">The type of service to retrieve.</typeparam>
    /// <returns>The requested service instance.</returns>
    protected TService GetRequiredService<TService>() where TService : notnull
    {
        return Factory.GetRequiredService<TService>();
    }

    /// <summary>
    /// Gets a service from the application's service provider, or null if not registered.
    /// </summary>
    /// <typeparam name="TService">The type of service to retrieve.</typeparam>
    /// <returns>The requested service instance, or null if not registered.</returns>
    protected TService? GetService<TService>()
    {
        return Factory.GetService<TService>();
    }

    /// <summary>
    /// Creates a new service scope for resolving scoped services.
    /// </summary>
    /// <returns>A new <see cref="IServiceScope"/>.</returns>
    protected IServiceScope CreateScope()
    {
        return Factory.CreateScope();
    }

    /// <summary>
    /// Creates an <see cref="AsyncServiceScope"/> for resolving scoped services asynchronously.
    /// </summary>
    /// <returns>A new <see cref="AsyncServiceScope"/>.</returns>
    protected AsyncServiceScope CreateAsyncScope()
    {
        return Factory.CreateAsyncScope();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        var offload = SynchronizationContext.Current is not null || TaskScheduler.Current != TaskScheduler.Default;
        BeginDisposal(offload).GetAwaiter().GetResult();
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => new(BeginDisposal(offload: false));

    private Task BeginDisposal(bool offload)
    {
        TaskCompletionSource completion;
        var fromCreation = Monitor.IsEntered(_creationLock);
        lock (_creationLock)
        {
            if (_disposal is not null)
            {
                return _disposal.Task;
            }
            _disposingFromCreation = fromCreation;
            completion = _disposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        _ = offload ? Task.Run(() => FinishDisposalAsync(completion)) : FinishDisposalAsync(completion);
        return completion.Task;
    }

    private async Task FinishDisposalAsync(TaskCompletionSource completion)
    {
        Exception? failure = null;
        try
        {
            await DisposeAsyncCore().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // An override can fail before calling the base implementation.
        try
        {
            await ReleaseResourcesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = failure is null ? ex : new AggregateException(failure, ex);
        }

        if (failure is not null)
        {
            completion.SetException(failure);
            return;
        }
        GC.SuppressFinalize(this);
        completion.SetResult();
    }

    /// <summary>
    /// Asynchronously releases the managed resources used by the test class.
    /// </summary>
    [SuppressMessage("Naming", "IDE1006:Naming Styles", Justification = "Matches the standard async dispose pattern.")]
    protected virtual ValueTask DisposeAsyncCore() => ReleaseResourcesAsync();

    private async ValueTask ReleaseResourcesAsync()
    {
        TestWebApplicationFactory<TEntryPoint>? factory;
        HttpClient? client;
        // A concurrent creator may still be using the factory. Only disposal requested
        // by that creator itself can bypass the wait, including when Dispose offloads it.
        if (_disposingFromCreation)
        {
            (factory, client) = DetachResources();
        }
        else
        {
            lock (_creationLock)
            {
                (factory, client) = DetachResources();
            }
        }
        if (factory is not null)
        {
            try
            {
                await factory.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception factoryFailure)
            {
                try
                {
                    client?.Dispose();
                }
                catch (Exception clientFailure)
                {
                    throw new AggregateException(factoryFailure, clientFailure);
                }
                throw;
            }
        }
        client?.Dispose();
    }

    private (TestWebApplicationFactory<TEntryPoint>?, HttpClient?) DetachResources()
    {
        lock (_resourceLock)
        {
            _resourcesReleased = true;
            var resources = (_factory, _client);
            Volatile.Write(ref _factory, null);
            Volatile.Write(ref _client, null);
            return resources;
        }
    }
}

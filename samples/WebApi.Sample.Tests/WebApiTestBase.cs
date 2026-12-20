using NextUnit.AspNetCore;

namespace WebApi.Sample.Tests;

/// <summary>
/// The test project supplies the application content root to WebApplicationFactory.
/// </summary>
public abstract class WebApiTestBase : WebApplicationTest<Program>;

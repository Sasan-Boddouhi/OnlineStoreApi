using FluentAssertions;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.HealthChecks;

// Batch 79: QueueHealthCheck_WhenShuttingDown_ReturnsUnhealthy removed alongside the unused
// in-memory background-job framework (OPS-04 / EM-03: no production producer).
public sealed class HealthEndpointsTests : IClassFixture<IntegrationTestFactory<Program>>
{
    private readonly IntegrationTestFactory<Program> _factory;

    public HealthEndpointsTests(IntegrationTestFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task LiveEndpoint_AlwaysReturns200()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReadyEndpoint_HealthyState_Returns200()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
    }
}

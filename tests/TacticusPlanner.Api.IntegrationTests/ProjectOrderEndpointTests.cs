using System.Net;
using TacticusPlanner.Api.Features.Projects;
using TacticusPlanner.Domain.Projects;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Spec: <c>project-order</c> — <c>PUT projects/order</c> and the list order it sets.</summary>
public sealed class ProjectOrderEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    [Fact]
    public async Task NewProjectsAreListedAfterTheDefaultInCreationOrder()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");
        var c = await CreateProjectAsync(client, "C");

        var listed = await ListAsync(client);

        Assert.True(listed[0].IsDefault);
        Assert.Equal([a.ProjectId, b.ProjectId, c.ProjectId], listed.Skip(1).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task ReorderSetsTheListOrderAndKeepsTheDefaultFirst()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");
        var c = await CreateProjectAsync(client, "C");

        var response = await ReorderAsync(client, c.ProjectId, a.ProjectId, b.ProjectId);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ProjectOrderResponse>(TestContext.Current.CancellationToken);
        Assert.Equal([c.ProjectId, a.ProjectId, b.ProjectId], body!.ProjectIds);
        var listed = await ListAsync(client);
        Assert.True(listed[0].IsDefault);
        Assert.Equal([c.ProjectId, a.ProjectId, b.ProjectId], listed.Skip(1).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task ReorderLeavesRevisionsAloneSoALoadedEditStillSaves()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");

        (await ReorderAsync(client, b.ProjectId, a.ProjectId)).EnsureSuccessStatusCode();

        var listed = await ListAsync(client);
        Assert.Equal(a.Revision, listed.Single(project => project.ProjectId == a.ProjectId).Revision);
        Assert.Equal(b.Revision, listed.Single(project => project.ProjectId == b.ProjectId).Revision);
        var saved = await SetStatusAsync(client, a, ProjectStatus.Archived);
        Assert.Equal(ProjectStatus.Archived, saved.Status);
    }

    [Fact]
    public async Task ProjectCreatedAfterAReorderGoesToTheBottom()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");
        (await ReorderAsync(client, b.ProjectId, a.ProjectId)).EnsureSuccessStatusCode();

        var c = await CreateProjectAsync(client, "C");

        Assert.Equal(
            [b.ProjectId, a.ProjectId, c.ProjectId],
            (await ListAsync(client)).Skip(1).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task ArchivedProjectsAreLeftOutAndKeepTheirPlace()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");
        var c = await CreateProjectAsync(client, "C");
        var archived = await SetStatusAsync(client, b, ProjectStatus.Archived);

        (await ReorderAsync(client, c.ProjectId, a.ProjectId)).EnsureSuccessStatusCode();
        await SetStatusAsync(client, archived, ProjectStatus.Active);

        // B kept its old value (2): between C (1) and A (2), tie broken by creation time.
        Assert.Equal(
            [c.ProjectId, a.ProjectId, b.ProjectId],
            (await ListAsync(client)).Skip(1).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task MismatchedSetIsRejectedWithTheCurrentOrder()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");
        var defaultProject = (await ListAsync(client))[0];

        var missing = await ReorderAsync(client, b.ProjectId);
        var withDefault = await ReorderAsync(client, defaultProject.ProjectId, b.ProjectId, a.ProjectId);
        var foreign = await ReorderAsync(client, b.ProjectId, Guid.NewGuid());

        foreach (var response in new[] { missing, withDefault, foreign })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(UpdateProjectOrderEndpoint.ProjectOrderSetMismatch, await response.ReadIssueCodeAsync());
            var current = await response.ReadCurrentAsync<ProjectOrderResponse>();
            Assert.Equal([a.ProjectId, b.ProjectId], current.ProjectIds);
        }
        Assert.Equal(
            [a.ProjectId, b.ProjectId],
            (await ListAsync(client)).Skip(1).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task DuplicateIdIsRejected()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(client, "A");
        var b = await CreateProjectAsync(client, "B");

        var response = await ReorderAsync(client, a.ProjectId, a.ProjectId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(UpdateProjectOrderEndpoint.ProjectOrderDuplicate, await response.ReadIssueCodeAsync());
        var current = await response.ReadCurrentAsync<ProjectOrderResponse>();
        Assert.Equal([a.ProjectId, b.ProjectId], current.ProjectIds);
        Assert.Equal(
            [a.ProjectId, b.ProjectId],
            (await ListAsync(client)).Skip(1).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task AnotherProfilesProjectsCannotBeReordered()
    {
        var owner = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var a = await CreateProjectAsync(owner, "A");
        var b = await CreateProjectAsync(owner, "B");
        var other = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await ReorderAsync(other, b.ProjectId, a.ProjectId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            [a.ProjectId, b.ProjectId],
            (await ListAsync(owner)).Skip(1).Select(project => project.ProjectId));
    }

    private static Task<HttpResponseMessage> ReorderAsync(HttpClient client, params Guid[] projectIds) =>
        client.PutAsJsonAsync(
            "/api/v1/projects/order",
            new UpdateProjectOrderRequest([.. projectIds]),
            TestContext.Current.CancellationToken);

    private static async Task<List<ProjectSummaryResponse>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<ListProjectsResponse>("/api/v1/projects", TestContext.Current.CancellationToken))!
            .Projects;

    private static async Task<ProjectSummaryResponse> CreateProjectAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/projects",
            new CreateProjectRequest(name, null, null),
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectSummaryResponse>(TestContext.Current.CancellationToken))!;
    }

    private static async Task<ProjectSummaryResponse> SetStatusAsync(
        HttpClient client, ProjectSummaryResponse project, ProjectStatus status)
    {
        var response = await client.PutAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}",
            new UpdateProjectRequest(project.Name, project.Description, project.Color, status, project.Revision),
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectSummaryResponse>(TestContext.Current.CancellationToken))!;
    }
}

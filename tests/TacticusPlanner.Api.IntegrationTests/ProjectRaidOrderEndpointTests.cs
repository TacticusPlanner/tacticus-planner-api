using System.Net;
using TacticusPlanner.Api.Features.Projects;
using TacticusPlanner.Domain.Projects;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Spec: project-raid-order — a project's own raid order.</summary>
public sealed class ProjectRaidOrderEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string ProjectsUrl = "/api/v1/projects";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AProjectFollowsTheAccountUntilTold()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.SendMutatedJsonAsync(
            HttpMethod.Post, ProjectsUrl, new CreateProjectRequest("Older client", null, null),
            body => body.AsObject().Remove("raidOrder"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var project = await response.Content.ReadFromJsonAsync<ProjectSummaryResponse>(Ct);
        Assert.Equal(ProjectRaidOrder.Account, project!.RaidOrder);
    }

    [Fact]
    public async Task CreateAndUpdateStoreTheRaidOrder()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var created = await CreateAsync(client, ProjectRaidOrder.Combined);
        Assert.Equal(ProjectRaidOrder.Combined, created.RaidOrder);

        var updated = await UpdateAsync(client, created, ProjectRaidOrder.ByPriority);

        Assert.Equal(ProjectRaidOrder.ByPriority, updated.RaidOrder);
        var list = await client.GetFromJsonAsync<ListProjectsResponse>(ProjectsUrl, Ct);
        Assert.Equal(
            ProjectRaidOrder.ByPriority,
            list!.Projects.Single(entry => entry.ProjectId == created.ProjectId).RaidOrder);
    }

    [Fact]
    public async Task AnUpdateWithoutARaidOrderKeepsIt()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var created = await CreateAsync(client, ProjectRaidOrder.Combined);

        var updated = await UpdateAsync(client, created, null);

        Assert.Equal(ProjectRaidOrder.Combined, updated.RaidOrder);
    }

    [Fact]
    public async Task AnUnknownRaidOrderIsRejected()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.SendMutatedJsonAsync(
            HttpMethod.Post, ProjectsUrl, new CreateProjectRequest("Unknown", null, null),
            body => body["raidOrder"] = "Shuffled");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<ProjectSummaryResponse> CreateAsync(HttpClient client, ProjectRaidOrder raidOrder)
    {
        var response = await client.PostAsJsonAsync(
            ProjectsUrl, new CreateProjectRequest("Uthar team", null, null, RaidOrder: raidOrder), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectSummaryResponse>(Ct))!;
    }

    private static async Task<ProjectSummaryResponse> UpdateAsync(
        HttpClient client, ProjectSummaryResponse project, ProjectRaidOrder? raidOrder)
    {
        var response = await client.PutAsJsonAsync(
            $"{ProjectsUrl}/{project.ProjectId}",
            new UpdateProjectRequest(project.Name, null, null, project.Status, project.Revision, RaidOrder: raidOrder),
            Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectSummaryResponse>(Ct))!;
    }
}

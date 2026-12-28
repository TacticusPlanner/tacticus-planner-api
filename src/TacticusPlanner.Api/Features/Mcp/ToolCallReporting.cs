using System.Security.Claims;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.ConnectedApps;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Api.Features.Mcp;

/// <summary>Reports which tools AI apps call and whether they work (<c>product-analytics-events</c>). To the request
/// logs every call is the same <c>POST /mcp</c>.</summary>
public static class ToolCallReporting
{
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => async (call, ct) =>
    {
        try
        {
            var result = await next(call, ct);
            Report(call, result.IsError is true ? AiAppToolOutcome.Failed : AiAppToolOutcome.Ok);
            return result;
        }
        catch (McpException)
        {
            Report(call, AiAppToolOutcome.Refused);
            throw;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            Report(call, AiAppToolOutcome.Failed);
            throw;
        }
    };

    /// <summary>The reported tool of a tool's name, or null when <see cref="AiAppTool"/> lacks it.</summary>
    public static AiAppTool? ToolOf(string name) =>
        Enum.TryParse<AiAppTool>(name.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var tool)
            ? tool
            : null;

    private static void Report(RequestContext<CallToolRequestParams> call, AiAppToolOutcome outcome)
    {
        // Null for a name the app made up.
        if (call.MatchedPrimitive is not McpServerTool matched || ToolOf(matched.ProtocolTool.Name) is not { } tool)
        {
            return;
        }

        var user = call.User!;
        var appId = user.FindFirstValue(AppKeyAuthenticationHandler.AppIdClaim);
        call.Services!.GetRequiredService<ProductEventReporter>().Report(
            ProfileId.From(Guid.Parse(user.FindFirstValue(AppKeyAuthenticationHandler.ProfileIdClaim)!)),
            new AiAppToolCalled(ConnectedApp.All.Single(app => app.Id == appId).ReportedAs, tool, outcome));
    }
}

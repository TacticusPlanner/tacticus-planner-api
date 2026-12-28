using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace TacticusPlanner.Api.Features.Mcp;

public static class DependencyInjection
{
    public const string ServerTitle = "Tacticus Planner";

    /// <summary>The MCP server AI apps call (<c>mcp-server</c>). Every tool reads as the player who connected the app:
    /// see <see cref="McpCalls"/>.</summary>
    public static IServiceCollection AddPlannerMcpServer(this IServiceCollection services)
    {
        var json = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation
                {
                    Name = "tacticus-planner",
                    Title = ServerTitle,
                    Version = "1.0.0",
                };
                options.ServerInstructions =
                    "Reads the signed-in player's planner data for the mobile game Warhammer 40,000: Tacticus. The "
                    + "data is as of the player's last sync, which happens in Tacticus Planner.";
            })
            // Any replica can answer any call.
            .WithHttpTransport(options => options.Stateless = true)
            .WithRequestFilters(filters => filters.AddCallToolFilter(ToolCallReporting.Filter))
            .WithTools<RosterTool>(json);
        return services;
    }
}

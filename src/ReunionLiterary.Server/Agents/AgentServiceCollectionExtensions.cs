using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ReunionLiterary.Server.Agents;

/// <summary>Registers and maps agent access (W-14): the token scheme, the MCP server and its tools.</summary>
public static class AgentServiceCollectionExtensions
{
    /// <summary>The MCP endpoint's path.</summary>
    public const string EndpointPath = "/mcp";

    /// <summary>The authorization policy for the endpoint: an agent token, never the cookie.</summary>
    public const string Policy = "Agent";

    /// <summary>
    /// Adds the agent token scheme, the authorization policy and the MCP server (stateless Streamable HTTP, so every call is one request
    /// with its own token check). Call after <see cref="ServerServiceCollectionExtensions.AddReunionAccounts"/>.
    /// </summary>
    public static IServiceCollection AddReunionAgents(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AgentTokenAuthenticationHandler>(AgentClaims.Scheme, null);
        services.AddAuthorizationBuilder().AddPolicy(Policy, p => p.AddAuthenticationSchemes(AgentClaims.Scheme).RequireAuthenticatedUser()
            .RequireClaim(AgentClaims.TokenId));
        services.TryAddSingleton<AgentRateLimiter>();
        services.TryAddSingleton<IDocumentPresence, NoDocumentPresence>();
        services.TryAddScoped<AgentToolRunner>();
        services.AddMcpServer(o =>
            {
                o.ServerInfo = new ModelContextProtocol.Protocol.Implementation { Name = "Reunion Literary Editor", Version = "1.0" };
                o.ServerInstructions =
                    "Reunion Literary Editor holds writing projects (universes): trees of items such as books, chapters, scenes and characters, "
                    + "many with a document. Start with list_universes, then get_structure and get_tree. Name types by their keys, and check the typeName "
                    + "of what you make; a planning document is a page of notes, not a folder. Edits need the revision ID you read "
                    + "(get_item, read_document); if someone changed it meanwhile, read it again. Every change is kept in history and can be undone "
                    + "by the people you work for. To help a person design the structure of a new universe, call start_universe_design first; "
                    + "you save a design, and only the person can create a universe from it.";
            })
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<ReunionMcpTools>()
            .WithTools<UniverseDesignTools>()
            .WithPrompts<UniverseDesignPrompts>();
        // The design tools read their own arguments (so bad ones get clear messages), so their input schema is given here.
        services.AddOptions<ModelContextProtocol.Server.McpServerOptions>().PostConfigure(UniverseDesignTools.DescribeInput);
        return services;
    }

    /// <summary>Maps the MCP endpoint, open to agent tokens only.</summary>
    public static IEndpointConventionBuilder MapReunionAgents(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMcp(EndpointPath).RequireAuthorization(Policy).DisableAntiforgery();
}

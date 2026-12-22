using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OpenIddict.EntityFrameworkCore.Models;
using TacticusPlanner.Domain.ConnectedApps;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace TacticusPlanner.Persistence.Configurations;

/// <summary>
/// OpenIddict's tables (<c>connected-apps</c>): the apps that may connect, written by the migration, and players'
/// connections. A connection's subject is the profile id; there is no foreign key, so the account purge deletes them.
/// </summary>
public sealed class ConnectedAppsConfiguration :
    IEntityTypeConfiguration<OpenIddictEntityFrameworkCoreApplication>,
    IEntityTypeConfiguration<OpenIddictEntityFrameworkCoreAuthorization>,
    IEntityTypeConfiguration<OpenIddictEntityFrameworkCoreScope>,
    IEntityTypeConfiguration<OpenIddictEntityFrameworkCoreToken>
{
    private static readonly string[] AppPermissions =
    [
        Permissions.Endpoints.Authorization,
        Permissions.Endpoints.Token,
        Permissions.Endpoints.Revocation,
        Permissions.GrantTypes.AuthorizationCode,
        Permissions.GrantTypes.RefreshToken,
        Permissions.ResponseTypes.Code,
        Permissions.Prefixes.Scope + ConnectedAppScopes.Read,
    ];

    public void Configure(EntityTypeBuilder<OpenIddictEntityFrameworkCoreApplication> builder)
    {
        builder.ToTable("oauth_applications");
        builder.HasData(ConnectedApp.All.Select(app => new OpenIddictEntityFrameworkCoreApplication
        {
            Id = app.Id,
            ConcurrencyToken = app.Id,
            ClientId = app.ClientId,
            DisplayName = app.Name,
            ApplicationType = app.RunsOnPlayersComputer ? ApplicationTypes.Native : ApplicationTypes.Web,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Explicit,
            RedirectUris = JsonSerializer.Serialize(app.RedirectUris),
            Permissions = JsonSerializer.Serialize(AppPermissions),
            Requirements = JsonSerializer.Serialize(new[] { Requirements.Features.ProofKeyForCodeExchange }),
        }));
    }

    public void Configure(EntityTypeBuilder<OpenIddictEntityFrameworkCoreAuthorization> builder)
    {
        builder.ToTable("oauth_authorizations");
        // Listing, disconnecting and the account purge look up by player.
        builder.HasIndex(authorization => authorization.Subject);
        builder.HasMany(authorization => authorization.Tokens).WithOne(token => token.Authorization!)
            .OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<OpenIddictEntityFrameworkCoreScope> builder) =>
        builder.ToTable("oauth_scopes");

    public void Configure(EntityTypeBuilder<OpenIddictEntityFrameworkCoreToken> builder) =>
        builder.ToTable("oauth_tokens");
}

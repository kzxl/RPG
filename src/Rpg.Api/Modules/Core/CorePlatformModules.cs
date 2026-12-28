using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Api.Auth;
using Rpg.Api.Endpoints;
using Rpg.Api.Hubs;
using Rpg.Api.Modules.Kernel;
using Rpg.Api.Modules.WorldRuntime;
using Rpg.Api.Services;
using Rpg.Application.Channels;
using Rpg.Application.Party;

namespace Rpg.Api.Modules.Core;

public sealed class IdentityModule : IRpgApiModule
{
    public string ModuleId => "identity"; public string Version => "1.0.0"; public int Order => 10;
    public IReadOnlyList<string> OwnedTablePrefixes => ["id_", "users", "refresh_tokens"]; public IReadOnlyList<string> Dependencies => [];
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<AuthService>();
        services.AddHostedService<RefreshTokenCleanupService>();
    }
    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapAuthEndpoints();
}

public sealed class CharactersModule : IRpgApiModule
{
    public string ModuleId => "characters"; public string Version => "1.0.0"; public int Order => 20;
    public IReadOnlyList<string> OwnedTablePrefixes => ["ch_", "characters"]; public IReadOnlyList<string> Dependencies => ["identity"];
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<CharacterWriteCoordinator>();
        services.AddSingleton<CharacterPersistenceService>();
    }
    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapCharacterEndpoints();
}

public sealed class WorldRuntimeModule : IRpgApiModule
{
    public string ModuleId => "world-runtime"; public string Version => "1.0.0"; public int Order => 30;
    public IReadOnlyList<string> OwnedTablePrefixes => ["wr_"]; public IReadOnlyList<string> Dependencies => ["characters"];
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ => new ChannelDirectory(configuration.GetSection("Channels").Get<List<ChannelDefinition>>()));
        services.AddSingleton(_ => new Rpg.Application.Runtime.FieldZoneRegistry());
        services.AddSingleton<GameInstanceManager>();
        services.AddHostedService(sp => sp.GetRequiredService<GameInstanceManager>());
        services.AddSingleton<GameHubGuardFilter>();
    }
    public void MapEndpoints(IEndpointRouteBuilder app)
    { app.MapCatalogEndpoints(); app.MapChannelEndpoints(); app.MapInstanceEndpoints(); app.MapHub<GameHub>("/hubs/game"); }
}

public sealed class PartyModule : IRpgApiModule
{
    public string ModuleId => "party"; public string Version => "1.0.0"; public int Order => 40;
    public IReadOnlyList<string> OwnedTablePrefixes => ["pt_"]; public IReadOnlyList<string> Dependencies => ["world-runtime"];
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    { services.AddSingleton<PartyDirectory>(); services.AddSingleton<SharedZoneRegistry>(); services.AddSingleton<PartyCombatCoordinator>(); }
    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapPartyEndpoints();
}

public sealed class EconomyModule : IRpgApiModule
{
    public string ModuleId => "economy"; public string Version => "1.0.0"; public int Order => 50;
    public IReadOnlyList<string> OwnedTablePrefixes => ["ec_", "account_stash_items", "market_listings", "pending_currency_payouts"]; public IReadOnlyList<string> Dependencies => ["characters", "world-runtime"];
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<SocialEconomyService>();
        services.AddSingleton<Rpg.Api.Services.Economy.CommissionAndTradeService>();
    }
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapSocialEconomyEndpoints();
        app.MapWorldEconomyEndpoints();
    }
}

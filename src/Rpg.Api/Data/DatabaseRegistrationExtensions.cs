using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Rpg.Api.Data;

public static class DatabaseRegistrationExtensions
{
    public const string ProviderConfigKey = "Database:Provider";
    public const string SqliteProvider = "Sqlite";
    public const string PostgreSqlProvider = "PostgreSql";
    public const string SqlServerProvider = "SqlServer";

    public static IServiceCollection AddRpgPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<SqlitePragmaInterceptor>();
        services.AddDbContextFactory<RpgDbContext>((sp, options) =>
        {
            IConfiguration effectiveConfig = sp.GetService<IConfiguration>() ?? configuration;
            string provider = (effectiveConfig[ProviderConfigKey] ?? SqliteProvider).Trim();
            string connectionString = effectiveConfig.GetConnectionString("DefaultConnection") ?? "Data Source=rpg_server.db";

            if (provider.Equals(SqliteProvider, StringComparison.OrdinalIgnoreCase))
            {
                options.UseSqlite(connectionString)
                    .AddInterceptors(sp.GetRequiredService<SqlitePragmaInterceptor>());
            }
            else if (provider.Equals(PostgreSqlProvider, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException(
                    "Database:Provider='PostgreSql' is not bundled in this build. Add Npgsql.EntityFrameworkCore.PostgreSQL and generate provider migrations before enabling it.");
            }
            else if (provider.Equals(SqlServerProvider, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException(
                    "Database:Provider='SqlServer' is not bundled in this build. Add Microsoft.EntityFrameworkCore.SqlServer and generate provider migrations before enabling it.");
            }
            else
            {
                throw new InvalidOperationException(
                    $"Unsupported Database:Provider '{provider}'. Expected '{SqliteProvider}', '{PostgreSqlProvider}', or '{SqlServerProvider}'.");
            }
        });

        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<RpgDbContext>>().CreateDbContext());
        return services;
    }
}

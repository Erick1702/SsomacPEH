using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ssomac.Infrastructure.Persistence;

namespace Ssomac.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSsomacDb(this IServiceCollection services, string cadenaConexion)
    {
        void Configurar(DbContextOptionsBuilder o) =>
            o.UseNpgsql(cadenaConexion).UseSnakeCaseNamingConvention();

        services.AddDbContext<AppDbContext>(Configurar);                                   // Identity
        services.AddDbContextFactory<AppDbContext>(Configurar, ServiceLifetime.Scoped);    // Blazor Server
        return services;
    }
}
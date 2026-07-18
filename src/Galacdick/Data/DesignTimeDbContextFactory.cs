using Microsoft.EntityFrameworkCore.Design;

namespace Galacdick.Data;

/// <summary>Фабрика для dotnet-ef: строит контекст на той же строке подключения, что и продакшн.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<BotDbContext>
{
    public BotDbContext CreateDbContext(string[] args) => BotDbContext.CreateProduction();
}

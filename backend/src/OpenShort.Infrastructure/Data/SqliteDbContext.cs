using Microsoft.EntityFrameworkCore;

namespace OpenShort.Infrastructure.Data;

public class SqliteDbContext : AppDbContext
{
    // Design-time constructor
    public SqliteDbContext(DbContextOptions<SqliteDbContext> options) : base(options)
    {
    }

    // Every save goes through these two, the ones of the Identity stores included
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        using var turn = await SqliteWriteQueue.Shared.EnterAsync(cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        using var turn = SqliteWriteQueue.Shared.Enter();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
}

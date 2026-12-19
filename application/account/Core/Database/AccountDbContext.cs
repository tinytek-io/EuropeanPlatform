using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using SharedKernel.EntityFramework;
using SharedKernel.ExecutionContext;

namespace Account.Database;

public sealed class AccountDbContext(DbContextOptions<AccountDbContext> options, IExecutionContext executionContext, TimeProvider timeProvider)
    : SharedKernelDbContext<AccountDbContext>(options, executionContext, timeProvider)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Registered before base, so its conventions (snake_case columns, string enums) cover OpenIddict's entities.
        modelBuilder.UseOpenIddict();

        base.OnModelCreating(modelBuilder);

        // OpenIddict names its tables explicitly in PascalCase, which the snake_case convention leaves alone.
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreApplication>().ToTable("openiddict_applications");
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreAuthorization>().ToTable("openiddict_authorizations");
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreScope>().ToTable("openiddict_scopes");
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreToken>().ToTable("openiddict_tokens");
    }
}

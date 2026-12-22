using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharedKernel.Domain;
using SharedKernel.EntityFramework;

namespace Account.Features.Tenants.Domain;

public sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.MapStronglyTypedLongId<Tenant, TenantId>(t => t.Id);

        builder.OwnsOne(t => t.Logo, b => b.ToJson());

        // The database default is "none allowed", and an empty set is the value that is left to that default.
        builder.Property(t => t.AllowedAiClientProviders)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'")
            .HasSentinel(ImmutableArray<string>.Empty)
            .HasConversion(
                v => JsonSerializer.Serialize(v.ToArray(), JsonSerializerOptions.Default),
                v => JsonSerializer.Deserialize<ImmutableArray<string>>(v, JsonSerializerOptions.Default)
            )
            .Metadata.SetValueComparer(new ValueComparer<ImmutableArray<string>>(
                    (c1, c2) => c1.SequenceEqual(c2),
                    c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())),
                    c => c
                )
            );
    }
}

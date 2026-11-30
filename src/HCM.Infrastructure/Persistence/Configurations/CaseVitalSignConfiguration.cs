using HCM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HCM.Infrastructure.Persistence.Configurations;

public class CaseVitalSignConfiguration : IEntityTypeConfiguration<CaseVitalSign>
{
    // Column sizes
    private const int KindMaxLength = 32;
    private const int UnitMaxLength = 16;
    private const int SourceMaxLength = 32;

    public void Configure(EntityTypeBuilder<CaseVitalSign> builder)
    {
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id)
            .HasDefaultValueSql("NEWSEQUENTIALID()")
            .ValueGeneratedOnAdd();

        builder.Property(v => v.Kind).IsRequired().HasMaxLength(KindMaxLength);
        builder.Property(v => v.Value).HasPrecision(7, 2);     // up to 99999.99, enough for any vital
        builder.Property(v => v.Unit).IsRequired().HasMaxLength(UnitMaxLength);
        builder.Property(v => v.Source).IsRequired().HasMaxLength(SourceMaxLength);

        builder.HasOne(v => v.Case)
            .WithMany(c => c.VitalSigns)
            .HasForeignKey(v => v.CaseId)
            .OnDelete(DeleteBehavior.Cascade);

        // The case screen reads "all readings for this case, newest first, per kind"
        builder.HasIndex(v => new { v.CaseId, v.Kind, v.EffectiveAt });

        // No FK to User — same as case notes
    }
}

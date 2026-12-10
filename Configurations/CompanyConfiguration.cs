using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Configurations
{
    public class CompanyConfiguration : IEntityTypeConfiguration<Company>
    {
        public void Configure(EntityTypeBuilder<Company> builder)
        {
            builder.ToTable("Company");

            builder.HasKey(c => c.CompanyId);

            builder.Property(c => c.CompanyId)
                .HasColumnName("company_id");

            builder.Property(c => c.Name)
                .HasColumnName("name")
                .HasMaxLength(200)
                .IsRequired();

            builder.Property(c => c.Status)
                .HasColumnName("status")
                .HasMaxLength(50)
                .IsRequired();

            builder.Property(c => c.CreatedAt)
                .HasColumnName("created_at")
                .HasColumnType("datetime2")
                .HasDefaultValueSql("SYSUTCDATETIME()")
                .IsRequired();

            // Company Owner
            builder.Property(c => c.OwnerUserId)
                .HasColumnName("owner_user_id");

            builder.HasOne(c => c.Owner)
                .WithMany()
                .HasForeignKey(c => c.OwnerUserId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasIndex(c => c.OwnerUserId)
                .IsUnique()
                .HasFilter("[owner_user_id] IS NOT NULL");

            // Attendance Rules
            builder.Property(c => c.WorkingDaysMask)
                .HasColumnName("working_days_mask")
                .HasDefaultValue(31)
                .ValueGeneratedNever()
                .IsRequired();

            builder.Property(c => c.GracePeriodMinutes)
                .HasColumnName("grace_period_minutes")
                .HasDefaultValue(15)
                .ValueGeneratedNever()
                .IsRequired();

            builder.Property(c => c.GeofenceRadiusMeters)
                .HasColumnName("geofence_radius_meters")
                .HasColumnType("decimal(10,2)")
                .HasDefaultValue(100m)
                .ValueGeneratedNever()
                .IsRequired();

            builder.Property(c => c.MaxGpsAccuracyMeters)
                .HasColumnName("max_gps_accuracy_meters")
                .HasColumnType("decimal(10,2)")
                .HasDefaultValue(100m)
                .ValueGeneratedNever()
                .IsRequired();

            // Existing Relationships
            builder.HasMany(c => c.Users)
                .WithOne(u => u.Company)
                .HasForeignKey(u => u.CompanyId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasMany(c => c.Branches)
                .WithOne(b => b.Company)
                .HasForeignKey(b => b.CompanyId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasMany(c => c.Shifts)
                .WithOne(s => s.Company)
                .HasForeignKey(s => s.CompanyId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasMany(c => c.Rewards)
                .WithOne(r => r.Company)
                .HasForeignKey(r => r.CompanyId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasMany(c => c.AIInsights)
                .WithOne(ai => ai.Company)
                .HasForeignKey(ai => ai.CompanyId)
                .OnDelete(DeleteBehavior.NoAction);
        }
    }
}


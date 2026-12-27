using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Thermal;

public class LabDb(DbContextOptions<LabDb> options)
    : IdentityDbContext<User, Role, int>(options)
{
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<Sample> Samples => Set<Sample>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Sensor> Sensors => Set<Sensor>();
    public DbSet<MeasurementSeries> Series => Set<MeasurementSeries>();
    public DbSet<Measurement> Measurements => Set<Measurement>();
    public DbSet<SamplePassport> Passports => Set<SamplePassport>();
    public DbSet<PassportSeries> Links => Set<PassportSeries>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<AuditEvent> Events => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<IdentityUserRole<int>>().HasIndex(x => x.UserId).IsUnique();
        model.Entity<Material>().HasIndex(x => x.Name).IsUnique();
        var sample = model.Entity<Sample>();
        sample.HasIndex(x => x.Code).IsUnique();
        sample.HasOne<Material>().WithMany().HasForeignKey(x => x.MaterialId);
        sample.ToTable(t => t.HasCheckConstraint("CK_Size",
            "LengthMm > 0 AND WidthMm > 0 AND ThicknessMm > 0"));

        var device = model.Entity<Device>();
        device.HasIndex(x => x.Serial).IsUnique();
        device.HasIndex(x => x.KeyHash).IsUnique();
        device.ToTable(t => t.HasCheckConstraint("CK_Source",
            "Source IN ('real','simulated')"));
        var sensor = model.Entity<Sensor>();
        sensor.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId);
        sensor.HasIndex(x => new { x.DeviceId, x.Channel }).IsUnique();
        sensor.HasIndex(x => x.Address).IsUnique();
        sensor.ToTable(t => t.HasCheckConstraint("CK_Channel", "Channel IN ('A','B','C')"));

        var run = model.Entity<MeasurementSeries>();
        run.HasOne<Sample>().WithMany().HasForeignKey(x => x.SampleId);
        run.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId);
        run.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        run.HasIndex(x => x.DeviceId).IsUnique().HasFilter("State = 'recording'");
        run.ToTable(t => t.HasCheckConstraint("CK_Plan",
            "IntervalMs >= 1000 AND ExpectedCount BETWEEN 1 AND 10000 " +
            "AND State IN ('prepared','recording','completed','interrupted') " +
            "AND Source IN ('real','simulated')"));

        var point = model.Entity<Measurement>();
        point.HasKey(x => new { x.SeriesId, x.Seq });
        point.HasOne<MeasurementSeries>().WithMany()
            .HasForeignKey(x => x.SeriesId);
        point.ToTable(t => t.HasCheckConstraint("CK_Point",
            "Seq > 0 AND ElapsedMs >= 0 AND QualityFlags BETWEEN 0 AND 7 " +
            "AND AC BETWEEN -55 AND 125 AND BC BETWEEN -55 AND 125 " +
            "AND CC BETWEEN -55 AND 125 AND QualityFlags = " +
            "(AC IS NULL) + 2*(BC IS NULL) + 4*(CC IS NULL)"));

        var passport = model.Entity<SamplePassport>();
        passport.HasIndex(x => new { x.SampleId, x.Version }).IsUnique();
        passport.HasOne<Sample>().WithMany().HasForeignKey(x => x.SampleId);
        passport.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId);
        passport.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId);
        // Обидва зовнішні ключі вимагають однакового зразка.
        var link = model.Entity<PassportSeries>();
        link.HasKey(x => new { x.PassportId, x.SeriesId });
        link.HasOne<SamplePassport>().WithMany()
            .HasForeignKey(x => new { x.PassportId, x.SampleId })
            .HasPrincipalKey(x => new { x.Id, x.SampleId });
        link.HasOne<MeasurementSeries>().WithMany()
            .HasForeignKey(x => new { x.SeriesId, x.SampleId })
            .HasPrincipalKey(x => new { x.Id, x.SampleId });
        model.Entity<Setting>().HasKey(x => x.Name);
        model.Entity<AuditEvent>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);

        var utc = new ValueConverter<DateTime, DateTime>(
            v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var fk in entity.GetForeignKeys())
                fk.DeleteBehavior = DeleteBehavior.Restrict;
            foreach (var p in entity.GetProperties())
                if (p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?))
                    p.SetValueConverter(utc);
        }
    }
}

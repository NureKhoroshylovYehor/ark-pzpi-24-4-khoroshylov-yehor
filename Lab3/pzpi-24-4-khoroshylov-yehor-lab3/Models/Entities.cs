using Microsoft.AspNetCore.Identity;

namespace Thermal;

public class User : IdentityUser<int> { public bool Blocked { get; set; } }
public class Role : IdentityRole<int> { }

public class Material
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class Sample
{
    public int Id { get; set; }
    public int MaterialId { get; set; }
    public string Code { get; set; } = "";
    public double LengthMm { get; set; }
    public double WidthMm { get; set; }
    public double ThicknessMm { get; set; }
    public bool IsArchived { get; set; }
}

public class Device
{
    public int Id { get; set; }
    public string Serial { get; set; } = "";
    public string KeyHash { get; set; } = "";
    public bool Enabled { get; set; }
    public string Source { get; set; } = "simulated";
}

public class Sensor
{
    public int Id { get; set; }
    public int DeviceId { get; set; }
    public string Channel { get; set; } = "";
    public string Address { get; set; } = "";
}

public class MeasurementSeries
{
    public int Id { get; set; }
    public int SampleId { get; set; }
    public int DeviceId { get; set; }
    public int UserId { get; set; }
    public string State { get; set; } = "prepared";
    public string Source { get; set; } = "";
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public int IntervalMs { get; set; }
    public int ExpectedCount { get; set; }
    public int? ImpactMs { get; set; }
    public string Method { get; set; } = "";
    public string PointA { get; set; } = "";
    public string PointB { get; set; } = "";
    public bool ContactOk { get; set; }
    public double LengthMm { get; set; }
    public double WidthMm { get; set; }
    public double ThicknessMm { get; set; }
    public bool Imported { get; set; }
    public string Setup { get; set; } = "";
    public string Addresses { get; set; } = "";
    public string MaterialName { get; set; } = "";
}

public class Measurement
{
    public int SeriesId { get; set; }
    public int Seq { get; set; }
    public int ElapsedMs { get; set; }
    public double? AC { get; set; }
    public double? BC { get; set; }
    public double? CC { get; set; }
    public int QualityFlags { get; set; }
}

public class SamplePassport
{
    public int Id { get; set; }
    public int SampleId { get; set; }
    public int Version { get; set; }
    public string State { get; set; } = "draft";
    public string Source { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Conditions { get; set; } = "";
    public string Limitations { get; set; } = "";
    public string RulesVersion { get; set; } = "raw-1";
    public int? AuthorId { get; set; }
    public string? Remark { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Snapshot { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public ReviewData? Calculations => Snapshot == null ? null :
        System.Text.Json.JsonSerializer.Deserialize<ReviewData>(Snapshot);
    public int? ReviewerId { get; set; }
    public DateTime? ApprovedUtc { get; set; }
}

public class PassportSeries
{
    public int PassportId { get; set; }
    public int SeriesId { get; set; }
    public int SampleId { get; set; }
}

public class Setting
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}

public class AuditEvent
{
    public int Id { get; set; }
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public string Result { get; set; } = "";
}

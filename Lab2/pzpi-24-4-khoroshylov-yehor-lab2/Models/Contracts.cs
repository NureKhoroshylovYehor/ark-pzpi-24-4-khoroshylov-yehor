using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Thermal;

public record LoginInput([Required, MaxLength(80)] string Login, [Required, MaxLength(256)] string Password);
public record MaterialInput([Required, MaxLength(100)] string Name);
public record Dimensions([Range(1, int.MaxValue)] int MaterialId,
    [Range(0.001, 10000)] double LengthMm, [Range(0.001, 10000)] double WidthMm,
    [Range(0.001, 10000)] double ThicknessMm);
public record NewSample([Required, RegularExpression("[A-Za-z0-9_-]{1,32}")] string Code,
    [Required] Dimensions Geometry);
public record Plan(int SampleId, int DeviceId, [RegularExpression("real|simulated"), Required] string Source,
    [Range(1, 10000)] int ExpectedCount, [Required, MaxLength(120)] string Method,
    [Required, MaxLength(120)] string PointA, [Required, MaxLength(120)] string PointB,
    bool ContactOk, [Range(1000, 60000)] int IntervalMs = 2000, [Range(0, int.MaxValue)] int? ImpactMs = null);
public record Point(int Seq, int ElapsedMs, [property: JsonPropertyName("aC")] double? AC,
    [property: JsonPropertyName("bC")] double? BC, [property: JsonPropertyName("cC")] double? CC,
    int QualityFlags);
public record Draft(int SampleId, [Required, MinLength(1), MaxLength(30)] int[] SeriesIds,
    [Required, MaxLength(500)] string Summary, [Required, MaxLength(500)] string Conditions,
    [Required, MaxLength(500)] string Limitations);

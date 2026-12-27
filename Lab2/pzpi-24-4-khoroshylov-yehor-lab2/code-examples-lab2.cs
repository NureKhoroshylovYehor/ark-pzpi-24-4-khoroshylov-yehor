// Data/LabDb.cs
        var point = model.Entity<Measurement>();
        point.HasKey(x => new { x.SeriesId, x.Seq });
        point.HasOne<MeasurementSeries>().WithMany()
            .HasForeignKey(x => x.SeriesId);
        point.ToTable(t => t.HasCheckConstraint("CK_Point",
            "Seq > 0 AND ElapsedMs >= 0 AND QualityFlags BETWEEN 0 AND 7 " +
            "AND AC BETWEEN -55 AND 125 AND BC BETWEEN -55 AND 125 " +
            "AND CC BETWEEN -55 AND 125 AND QualityFlags = " +
            "(AC IS NULL) + 2*(BC IS NULL) + 4*(CC IS NULL)"));

// Controllers/CatalogController.cs
    [Authorize(Roles = "operator"), HttpPost("samples")]
    public async Task<IActionResult> AddSample(NewSample input)
    {
        var code = input.Code.ToUpperInvariant();
        if (await db.Samples.AnyAsync(x => x.Code == code))
            return Clash("duplicate_code");
        if (!await db.Materials.AnyAsync(x => x.Id == input.Geometry.MaterialId))
            return NotFound();
        var item = new Sample { Code = code };
        SetGeometry(item, input.Geometry);
        db.Samples.Add(item);
        await db.SaveChangesAsync();
        return Created($"/api/samples/{item.Id}", item);
    }

// Services/Recorder.cs
    public static bool Valid(Point p, int count)
    {
        int flags = (p.AC == null ? 1 : 0) | (p.BC == null ? 2 : 0)
            | (p.CC == null ? 4 : 0);
        return p.Seq >= 1 && p.Seq <= count && p.ElapsedMs >= 0
            && (p.Seq == 1) == (p.ElapsedMs == 0)
            && InRange(p.AC) && InRange(p.BC) && InRange(p.CC)
            && p.QualityFlags == flags;
    }

    private static bool InRange(double? t) => t is null or (>= -55 and <= 125);

    public async Task<string?> Append(MeasurementSeries run, Point[] packet)
    {
        var all = (await Read(run.Id)).ToDictionary(x => x.Seq);
        foreach (var p in packet)
        {
            if (all.TryGetValue(p.Seq, out var saved))
            {
                if (saved != p) return "different_value";
                continue;
            }
            if (run.State != "recording") return "closed";
            if (!Valid(p, run.ExpectedCount)) return "invalid_point";
            all.Add(p.Seq, p);
            db.Measurements.Add(new Measurement
            {
                SeriesId = run.Id, Seq = p.Seq, ElapsedMs = p.ElapsedMs,
                AC = p.AC, BC = p.BC, CC = p.CC, QualityFlags = p.QualityFlags
            });
        }
        // Пакети можуть запізнюватися. Перевіряємо час у порядку номерів.
        int previous = -1;
        foreach (var p in all.Values.OrderBy(x => x.Seq))
        {
            if (p.ElapsedMs <= previous) return "invalid_time";
            previous = p.ElapsedMs;
        }
        await db.SaveChangesAsync();
        return null;
    }

// Controllers/SeriesController.cs
    [Authorize(Roles = "device"), HttpPost("series/{id:int}/measurements")]
    public async Task<IActionResult> Receive(int id, [FromBody] Point[] packet)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (run.DeviceId != Actor) return Forbid();
        if (packet.Length is < 1 or > 120 || packet.Any(p => p == null))
            return BadRequest(Errors.Message(HttpContext, "invalid_packet"));
        var error = await recorder.Append(run, packet);
        if (error is "closed" or "different_value") return Clash(error);
        if (error != null) return BadRequest(Errors.Message(HttpContext, error));
        return Ok(new { accepted = packet.Select(x => x.Seq).Distinct() });
    }


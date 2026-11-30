using Colourwave.Core;
using Xunit;

public class ColorMathTests
{
    [Fact]
    public void DefaultSettingsProduceIdentityRamp()
    {
        var r = ColorMath.BuildRamp(new ColorSettings());
        Assert.True(ColorMath.MaxDiff(r, ColorMath.Identity()) < 1e-9);
        var w = ColorMath.ToWords(r);
        Assert.Equal(0, w[0]);
        Assert.Equal(65535, w[255]);
        Assert.Equal(65535, w[767]);
    }

    [Fact]
    public void EveryParameterChangesTheOutputAndStaysInRange()
    {
        var identity = ColorMath.Identity();
        foreach (var p in Params.All)
        {
            if (p.Key is "saturation" or "vibrance") continue; // not part of the 1D ramp
            foreach (var v in new[] { p.Min, p.Max })
            {
                if (v == p.Default) continue;
                var s = new ColorSettings(); s[p.Key] = v;
                var r = ColorMath.BuildRamp(s);
                Assert.True(ColorMath.MaxDiff(r, identity) > 0.005, $"{p.Key}={v} had no effect");
                Assert.All(r.SelectMany(c => c), x => Assert.InRange(x, 0, 1));
            }
        }
    }

    [Fact]
    public void GammaAboveOneBrightensMidtones()
    {
        var s = new ColorSettings(); s["gamma"] = 1.5;
        Assert.True(ColorMath.BuildRamp(s)[1][128] > 128 / 255.0 + 0.05);
    }

    [Fact]
    public void WarmTemperatureRaisesRedOverBlue()
    {
        var s = new ColorSettings(); s["temperature"] = 60;
        var g = ColorMath.Gains(s);
        Assert.True(g[0] > g[2]);
        Assert.Equal(1, g.Max(), 6);
    }

    [Fact]
    public void SafetyClampKeepsScreenReadable()
    {
        var s = new ColorSettings(); s["brightness"] = -100; s["whiteLevel"] = -100; s["red"] = -100; s["green"] = -100; s["blue"] = -100;
        var r = ColorMath.BuildRamp(s);
        Assert.True(r.Max(c => c.Max()) >= 0.249);
    }

    [Fact]
    public void ComposeWithIdentityIsNoOp()
    {
        var s = new ColorSettings(); s["contrast"] = 30;
        var r = ColorMath.BuildRamp(s);
        Assert.True(ColorMath.MaxDiff(ColorMath.Compose(r, ColorMath.Identity()), r) < 1e-9);
    }

    [Fact]
    public void SaturationMatrixAtOneIsIdentity()
    {
        var m = ColorMath.SaturationMatrix(1);
        for (int i = 0; i < 5; i++) for (int j = 0; j < 5; j++) Assert.Equal(i == j ? 1f : 0f, m[i * 5 + j], 5);
        var grey = ColorMath.SaturationMatrix(0); // each row-sum of columns gives luma weights
        Assert.Equal(1f, grey[0] + grey[5] + grey[10], 5);
    }

    [Fact]
    public void DvcMapping()
    {
        Assert.Equal(0, ColorMath.DvcLevel(1));
        Assert.Equal(63, ColorMath.DvcLevel(2.5));
        Assert.InRange(ColorMath.DvcLevel(1.5), 30, 33);
    }
}

public class CurveTests
{
    [Fact]
    public void IdentityAndMonotone()
    {
        var c = new Curve();
        Assert.Equal(0.3, c.Evaluate(0.3), 9);
        c.Points = new() { new(0, 0), new(0.25, 0.4), new(0.5, 0.45), new(1, 1) };
        double prev = -1;
        for (int i = 0; i <= 100; i++) { var y = c.Evaluate(i / 100.0); Assert.True(y >= prev - 1e-12); prev = y; }
        Assert.Equal(0.4, c.Evaluate(0.25), 9);
    }

    [Fact]
    public void NormalizeFixesBadInput()
    {
        var c = new Curve { Points = new() { new(0.5, 2), new(0.5, 0.4), new(double.NaN, 0), new(0.2, -1) } };
        c.Normalize();
        Assert.Equal(0, c.Points[0].X);
        Assert.Equal(1, c.Points[^1].X);
        Assert.All(c.Points, p => Assert.InRange(p.Y, 0, 1));
        Assert.Equal(c.Points.Select(p => p.X).Distinct().Count(), c.Points.Count);
    }
}

public class SettingsTests
{
    [Fact]
    public void IndexerClampsAndRoundsAndNotifies()
    {
        var s = new ColorSettings();
        int changes = 0; s.Changed += () => changes++;
        s["gamma"] = 9; Assert.Equal(3.0, s["gamma"]);
        s["brightness"] = 12.4; Assert.Equal(12, s["brightness"]);
        s["brightness"] = 0; s["gamma"] = 1; Assert.True(s.IsDefault);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void JsonRoundTripIgnoresUnknownAndClamps()
    {
        var s = Json.Deserialize<ColorSettings>("{\"values\":{\"gamma\":99,\"bogus\":3,\"tint\":-20}}")!;
        Assert.Equal(3.0, s["gamma"]);
        Assert.Equal(-20, s["tint"]);
        var back = Json.Deserialize<ColorSettings>(Json.Serialize(s))!;
        Assert.True(back.SameAs(s));
    }

    [Fact]
    public void HistoryUndoRedo()
    {
        var s = new ColorSettings(); var h = new History(); h.Reset(s);
        s["contrast"] = 10; h.Commit(s);
        s["contrast"] = 20; h.Commit(s);
        Assert.Equal(10, h.Undo()!["contrast"]);
        Assert.Equal(0, h.Undo()!["contrast"]);
        Assert.Null(h.Undo());
        Assert.Equal(10, h.Redo()!["contrast"]);
    }
}

public class StorageTests
{
    static string TempDir() { var d = Path.Combine(Path.GetTempPath(), "cw-test-" + Guid.NewGuid()); Directory.CreateDirectory(d); return d; }

    [Fact]
    public void SettingsAndProfilesPersist()
    {
        var st = new Storage(TempDir());
        var s = st.LoadSettings();
        s.Accent = "#FF0000"; s.Hotkeys.Remove(HotkeyAction.ShowWindow);
        s.Displays["d1"] = new DisplayState { ProfileId = "x" };
        s.Displays["d1"].Settings["gamma"] = 1.3;
        st.SaveSettings(s);
        var p = new ColorProfile { Name = "Mine", GameExe = "game.exe", Hotkey = new(3, 0x41) };
        p.Settings["vibrance"] = 50;
        st.SaveProfiles(s, new[] { p });

        var s2 = st.LoadSettings();
        Assert.Equal("#FF0000", s2.Accent);
        Assert.NotNull(s2.Hotkeys[HotkeyAction.ShowWindow]); // missing defaults are restored
        Assert.Equal(1.3, s2.Displays["d1"].Settings["gamma"]);
        var p2 = Assert.Single(st.LoadProfiles(s2));
        Assert.Equal(50, p2.Settings["vibrance"]);
        Assert.Equal(new HotkeyBinding(3, 0x41), p2.Hotkey);
    }

    [Fact]
    public void CorruptFileFallsBackToBackup()
    {
        var st = new Storage(TempDir());
        var s = new AppSettings { Accent = "#111111" };
        st.SaveSettings(s);
        s.Accent = "#222222"; st.SaveSettings(s); // .bak now holds #111111
        File.WriteAllText(st.SettingsPath, "{ not json");
        Assert.Equal("#111111", st.LoadSettings().Accent);
        Assert.NotEmpty(st.Warnings);
    }

    [Fact]
    public void ExportImportGivesFreshIds()
    {
        var path = Path.Combine(TempDir(), "x.cwave");
        var src = Presets.BuiltIn.Take(3).ToList();
        Storage.Export(path, src);
        var back = Storage.Import(path);
        Assert.Equal(3, back.Count);
        Assert.All(back, p => Assert.False(p.IsBuiltIn));
        Assert.DoesNotContain(back, p => src.Any(s => s.Id == p.Id));
        Assert.True(back[0].Settings.SameAs(src[0].Settings));
    }
}

public class PresetTests
{
    [Fact]
    public void LibraryIsLargeUniqueAndDistinct()
    {
        Assert.True(Presets.BuiltIn.Count >= 30);
        Assert.Equal(Presets.BuiltIn.Count, Presets.BuiltIn.Select(p => p.Id).Distinct().Count());
        var ramps = Presets.BuiltIn.Select(p => Json.Serialize(p.Settings)).ToList();
        Assert.Equal(ramps.Count, ramps.Distinct().Count());
        Assert.All(Presets.BuiltIn, p => Assert.Contains(p.Category, Presets.Categories));
        foreach (var name in new[] { "Competitive", "FPS", "Visibility", "Low-light visibility", "High contrast", "Enemy visibility", "Balanced gaming",
            "Vibrant", "Ultra vibrant", "Natural", "Cinematic", "Warm", "Cool", "Neutral", "Soft", "Deep contrast", "Rich colour",
            "Rust", "CS2", "Fortnite", "Valorant", "Call of Duty", "Minecraft", "GTA", "General gaming" })
            Assert.Contains(Presets.BuiltIn, p => p.Name == name);
    }
}

public class UpdateTests
{
    static string Release(string tag, bool sums = true, string host = "github.com", bool pre = false) => $$"""
    { "tag_name": "{{tag}}", "prerelease": {{(pre ? "true" : "false")}}, "draft": false, "body": "notes", "assets": [
      { "name": "Colourwave-Setup-{{tag.TrimStart('v')}}.exe", "browser_download_url": "https://{{host}}/mxyyxml/colourwave/releases/download/{{tag}}/Colourwave-Setup.exe" }
      {{(sums ? $$""", { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/mxyyxml/colourwave/releases/download/{{tag}}/SHA256SUMS.txt" }""" : "")}}
    ] }
    """;

    [Fact]
    public void AcceptsOnlyNewerCompleteTrustedReleases()
    {
        var cur = new Version(1, 0, 0, 0);
        var r = Updates.Parse(Release("v1.2.0"), cur);
        Assert.NotNull(r);
        Assert.Equal(new Version(1, 2, 0), r!.Version);
        Assert.Null(Updates.Parse(Release("v1.0.0"), cur));                          // same version
        Assert.Null(Updates.Parse(Release("v0.9.0"), cur));                          // older
        Assert.Null(Updates.Parse(Release("v1.2.0", sums: false), cur));             // no checksums
        Assert.Null(Updates.Parse(Release("v1.2.0", host: "evil.example"), cur));    // untrusted host
        Assert.Null(Updates.Parse(Release("v1.2.0", pre: true), cur));               // prerelease
        Assert.False(Updates.IsTrustedUrl("http://github.com/x"));
    }

    [Fact]
    public void ChecksumLookupAndHash()
    {
        var hash = new string('a', 64);
        var sums = $"{new string('b', 64)}  Colourwave.exe\n{hash} *Colourwave-Setup-1.2.0.exe\n";
        Assert.Equal(hash, Updates.ExpectedHash(sums, "Colourwave-Setup-1.2.0.exe"));
        Assert.Null(Updates.ExpectedHash(sums, "other.exe"));
        Assert.Null(Updates.ExpectedHash("zz  Colourwave.exe", "Colourwave.exe"));
        using var ms = new MemoryStream("abc"u8.ToArray());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Updates.Sha256(ms));
    }

    [Fact]
    public void ImportRejectsHugeFiles()
    {
        var path = Path.Combine(Path.GetTempPath(), "cw-big-" + Guid.NewGuid() + ".cwave");
        File.WriteAllBytes(path, new byte[Storage.MaxImportBytes + 1]);
        Assert.Throws<InvalidDataException>(() => Storage.Import(path));
    }
}

public class CompatibilityTests
{
    [Fact]
    public void LinearMatrixIsIdentityByDefaultAndFollowsSettings()
    {
        var id = ColorMath.LinearMatrix(new ColorSettings());
        for (int i = 0; i < 25; i++) Assert.Equal(i % 6 == 0 ? 1f : 0f, id[i], 5);

        var s = new ColorSettings(); s["temperature"] = 60;
        var warm = ColorMath.LinearMatrix(s);
        Assert.True(warm[0] > warm[12]); // red gain above blue gain

        s = new ColorSettings(); s["contrast"] = 50;
        var c = ColorMath.LinearMatrix(s);
        Assert.True(c[0] > 1 && c[20] < 0);              // steeper slope, negative offset
        Assert.Equal(0.5, 0.5 * c[0] + c[20], 3);         // mid grey stays put

        s = new ColorSettings(); s["blackLevel"] = 50;
        Assert.True(ColorMath.LinearMatrix(s)[20] > 0);   // lifted blacks
    }

    [Fact]
    public void MovedMonitorKeepsItsSettings()
    {
        var saved = new Dictionary<string, DisplayState>
        {
            ["old-port"] = new() { Name = "DELL S2721DGF", ProfileId = "p1" },
            ["in-use"] = new() { Name = "DELL S2721DGF", ProfileId = "p2" },
        };
        Assert.Equal("p1", DisplayState.FindMoved(saved, "dell s2721dgf", new[] { "in-use", "new-port" })?.ProfileId);
        Assert.Null(DisplayState.FindMoved(saved, "Other", new[] { "new-port" }));
    }
}

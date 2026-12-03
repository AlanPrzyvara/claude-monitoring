using System.Text.Json;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Hours;
using ClaudeMonitoring.Core.Storage;
using Microsoft.Data.Sqlite;

namespace ClaudeMonitoring.Core.Tests;

public class ProjectColorTests
{
    [Fact]
    public void DefaultsAreStableAndIndependentOfInputOrder()
    {
        var a = ProjectColors.Assign(["api", "site", "meu-app"]);
        var b = ProjectColors.Assign(["meu-app", "api", "site", "API"]);
        Assert.Equal(3, b.Count);
        foreach (var (k, v) in a) Assert.Equal(v, b[k]);
    }

    [Fact]
    public void DefaultsAreDistinctWhilePaletteLasts()
    {
        var names = Enumerable.Range(0, ProjectColors.Palette.Length).Select(i => $"proj{i}").ToList();
        var map = ProjectColors.Assign(names);
        Assert.Equal(names.Count, map.Values.Distinct().Count());
        Assert.All(map.Values, v => Assert.Contains(v, ProjectColors.Palette));
    }

    [Fact]
    public void MoreProjectsThanPaletteStillGetColors()
    {
        var names = Enumerable.Range(0, ProjectColors.Palette.Length + 5).Select(i => $"p{i}").ToList();
        var map = ProjectColors.Assign(names);
        Assert.Equal(names.Count, map.Count);
        Assert.All(map.Values, v => Assert.Contains(v, ProjectColors.Palette));
    }

    [Fact]
    public void OverridesWinAndAreAvoidedByDefaults()
    {
        var plain = ProjectColors.Assign(["alpha", "beta"]);
        var taken = plain["beta"];
        var map = ProjectColors.Assign(["alpha", "beta"], new Dictionary<string, string> { ["ALPHA"] = taken.ToLowerInvariant() });
        Assert.Equal(taken, map["alpha"]);
        Assert.NotEqual(taken, map["beta"]);
    }

    [Fact]
    public void InvalidOverrideFallsBackToDefault()
    {
        var map = ProjectColors.Assign(["x"], new Dictionary<string, string> { ["x"] = "not-a-color" });
        Assert.Contains(map["x"], ProjectColors.Palette);
    }

    [Fact]
    public void StableHashIsDeterministic() => Assert.Equal(ProjectColors.StableHash("meu-app"), ProjectColors.StableHash("meu-app"));

    [Fact]
    public void DatabaseStoresProjectColorsCaseInsensitively()
    {
        using var db = new Database(":memory:");
        db.SetProjectColor("Meu-App", "#112233");
        db.SetProjectColor("meu-app", "#445566");
        var colors = db.LoadProjectColors();
        Assert.Single(colors);
        Assert.Equal("#445566", colors["MEU-APP"]);
        db.DeleteProjectColor("MEU-APP");
        Assert.Empty(db.LoadProjectColors());
    }

    [Fact]
    public void MigratesVersionOneDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cm-migrate-{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                // usage_samples/intervals: every real v1 database has them (later migrations index them)
                cmd.CommandText = "CREATE TABLE usage_samples(ts INTEGER); CREATE TABLE intervals(start INTEGER, \"end\" INTEGER); CREATE TABLE projects(cwd TEXT PRIMARY KEY, project TEXT NOT NULL); INSERT INTO projects VALUES('c','site'); PRAGMA user_version = 1;";
                cmd.ExecuteNonQuery();
            }
            using var db = new Database(path);
            db.SetProjectColor("site", "#ABCDEF");
            Assert.Equal("#ABCDEF", db.LoadProjectColors()["site"]);
            Assert.Equal(["site"], db.KnownProjectNames());
        }
        finally
        {
            foreach (var f in new[] { path, path + "-wal", path + "-shm" })
            {
                try { File.Delete(f); } catch { /* best effort */ }
            }
        }
    }
}

public class AppearanceSettingsTests
{
    [Fact]
    public void DefaultsAreSane()
    {
        var a = new AppearanceSettings();
        a.Normalize();
        Assert.Equal(AppearanceSettings.Acrylic, a.Backdrop);
        Assert.Equal(AppearanceSettings.DefaultAccent, a.AccentColor);
        Assert.True(a.AccentEffects);
        Assert.InRange(a.BackgroundOpacity, 0.01, 1);
    }

    [Fact]
    public void NormalizeClampsAndRepairs()
    {
        var a = new AppearanceSettings
        {
            Backdrop = "glass",
            BackgroundOpacity = 3,
            CardOpacity = double.NaN,
            ContentOpacity = 0,
            TintColor = "zzz",
            AccentColor = "ff8800",
        };
        a.Normalize();
        Assert.Equal(AppearanceSettings.Acrylic, a.Backdrop);
        Assert.Equal(1, a.BackgroundOpacity);
        Assert.Equal(0, a.CardOpacity);
        Assert.Equal(AppearanceSettings.MinContentOpacity, a.ContentOpacity);
        Assert.Equal(AppearanceSettings.DefaultTint, a.TintColor);
        Assert.Equal("#FF8800", a.AccentColor);
    }

    [Fact]
    public void ResetRestoresDefaults()
    {
        var a = new AppearanceSettings { Backdrop = AppearanceSettings.Solid, CardOpacity = 0.7, AccentEffects = false, AccentColor = "#000000" };
        a.ResetToDefaults();
        var d = new AppearanceSettings();
        Assert.Equal(JsonSerializer.Serialize(d), JsonSerializer.Serialize(a));
    }

    [Fact]
    public void OldSettingsWithoutAppearanceGetDefaults()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("""{"Accounts":[],"Zoom":1}""")!;
        s.Normalize();
        Assert.NotNull(s.Appearance);
        Assert.Equal(AppearanceSettings.Acrylic, s.Appearance.Backdrop);
    }

    [Theory]
    [InlineData("#d97757", "#D97757")]
    [InlineData("FFD97757", "#D97757")]
    [InlineData(" #000000 ", "#000000")]
    [InlineData("#12345", null)]
    [InlineData("", null)]
    public void HexColorNormalizes(string input, string? expected) => Assert.Equal(expected, HexColor.Normalize(input));
}

public class ShortcutTests
{
    [Fact]
    public void DefaultQuickNoteIsWinJ()
    {
        var s = Shortcuts.Normalize(null);
        var q = s.Single(x => x.Id == ShortcutBinding.QuickNote);
        Assert.Equal("Win + J", Shortcuts.Format(q.Modifiers, q.Key));
        Assert.True(q.Enabled);
        Assert.False(s.Single(x => x.Id == ShortcutBinding.ToggleWindow).IsSet);
    }

    [Theory]
    [InlineData(HotkeyModifiers.None, 0x4A, false)]
    [InlineData(HotkeyModifiers.Shift, 0x4A, false)]
    [InlineData(HotkeyModifiers.Ctrl, 0x11, false)]
    [InlineData(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x4B, true)]
    [InlineData(HotkeyModifiers.Alt, 0x70, true)]
    public void ValidatesCombinations(HotkeyModifiers mods, int key, bool valid) =>
        Assert.Equal(valid, Shortcuts.Validate(mods, key) is null);

    [Fact]
    public void FormatsInWindowsOrder() =>
        Assert.Equal("Win + Ctrl + Alt + Shift + F5", Shortcuts.Format(HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Ctrl | HotkeyModifiers.Win, 0x74));

    [Fact]
    public void NormalizeRepairsInvalidAndKeepsCustom()
    {
        var s = Shortcuts.Normalize([
            new ShortcutBinding { Id = ShortcutBinding.QuickNote, Modifiers = HotkeyModifiers.None, Key = 0x4A },
            new ShortcutBinding { Id = ShortcutBinding.ToggleWindow, Modifiers = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, Key = 0x4D, Enabled = false },
            new ShortcutBinding { Id = "unknown", Key = 1 },
        ]);
        Assert.Equal(2, s.Count);
        Assert.Equal(HotkeyModifiers.Win, s[0].Modifiers);
        Assert.Equal("Ctrl + Alt + M", Shortcuts.Format(s[1].Modifiers, s[1].Key));
        Assert.False(s[1].Enabled);
    }
}

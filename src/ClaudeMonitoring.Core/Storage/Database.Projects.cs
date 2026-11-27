namespace ClaudeMonitoring.Core.Storage;

/// <summary>Per-project colour overrides (schema v2).</summary>
public sealed partial class Database
{
    public Dictionary<string, string> LoadProjectColors() => Locked(c =>
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = Cmd(c, "SELECT project,color FROM project_colors");
        using var r = cmd.ExecuteReader();
        while (r.Read()) d[r.GetString(0)] = r.GetString(1);
        return d;
    });

    public void SetProjectColor(string project, string color) => Locked(c =>
    {
        using var cmd = Cmd(c, "INSERT INTO project_colors(project,color) VALUES($p,$c) ON CONFLICT(project) DO UPDATE SET color=excluded.color", null,
            ("$p", project), ("$c", color));
        cmd.ExecuteNonQuery();
    });

    public void DeleteProjectColor(string project) => Locked(c =>
    {
        using var cmd = Cmd(c, "DELETE FROM project_colors WHERE project=$p", null, ("$p", project));
        cmd.ExecuteNonQuery();
    });

    /// <summary>Distinct project names ever resolved (for stable default colours).</summary>
    public List<string> KnownProjectNames() => Locked(c =>
    {
        var list = new List<string>();
        using var cmd = Cmd(c, "SELECT DISTINCT project FROM projects");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });
}

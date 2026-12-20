using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

public sealed class OverlaySettings
{
    public string Corner { get; set; } = "left";
    public int Size { get; set; } = 300;
    public int Side { get; set; } = 24;
    public int Bottom { get; set; } = 24;
    public int Extent { get; set; } = 8192;
    public string Mode { get; set; } = "all";
    public int IconPercent { get; set; } = 100;
    public bool TopMost { get; set; } = true;

    public static string FilePath { get; } = ResolvePath();

    private static string ResolvePath()
    {
        string cwd = Path.Combine(Environment.CurrentDirectory, "overlay.ini");
        string exe = Path.Combine(AppContext.BaseDirectory, "overlay.ini");
        if (File.Exists(cwd)) return cwd;
        if (File.Exists(exe)) return exe;
        return cwd;
    }

    public OverlaySettings Clone() => (OverlaySettings)MemberwiseClone();

    public static OverlaySettings Load()
    {
        var s = new OverlaySettings();
        try
        {
            if (!File.Exists(FilePath)) { s.Normalize(); return s; }
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
            int GetInt(string key, int fallback)
            {
                return map.TryGetValue(key, out var text) &&
                       int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                    ? n : fallback;
            }
            if (map.TryGetValue("corner", out var corner)) s.Corner = corner;
            if (map.TryGetValue("mode", out var mode)) s.Mode = mode;
            if (map.TryGetValue("topmost", out var topmost))
                s.TopMost = !topmost.Equals("false", StringComparison.OrdinalIgnoreCase) && topmost != "0";
            s.Size = GetInt("size", s.Size);
            s.Side = GetInt("side", s.Side);
            s.Bottom = GetInt("bottom", s.Bottom);
            s.Extent = GetInt("extent", s.Extent);
            s.IconPercent = GetInt("iconpercent", s.IconPercent);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("overlay.ini: " + ex.Message);
        }
        s.Normalize();
        return s;
    }

    public void Normalize()
    {
        Corner = Corner == "right" ? "right" : "left";
        Mode = Mode == "missing" ? "missing" : "all";
        Size = Math.Clamp(Size, 120, 1600);
        Side = Math.Clamp(Side, 0, 4000);
        Bottom = Math.Clamp(Bottom, 0, 4000);
        Extent = Math.Clamp(Extent, 1000, 50000);
        IconPercent = Math.Clamp(IconPercent, 50, 200);
    }

    public bool Save()
    {
        Normalize();
        try
        {
            File.WriteAllLines(FilePath, new[]
            {
                "# EnemyMapMemory · Windows overlay",
                "# В Dota 2 задайте Minimap Hero Size, равный iconpercent.",
                "corner=" + Corner,
                "size=" + Size,
                "side=" + Side,
                "bottom=" + Bottom,
                "extent=" + Extent,
                "mode=" + Mode,
                "iconpercent=" + IconPercent,
                "topmost=" + (TopMost ? "true" : "false")
            });
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("overlay.ini: " + ex.Message);
            return false;
        }
    }
}

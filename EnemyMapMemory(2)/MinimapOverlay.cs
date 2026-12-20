using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed class MinimapOverlay : Form
{
    private const string HeroCdn = "https://cdn.cloudflare.steamstatic.com/apps/dota2/images/dota_react/heroes/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly Color FreshColor = Color.FromArgb(255, 94, 227, 166);
    private static readonly Color MemoryColor = Color.FromArgb(255, 255, 200, 87);
    private static readonly Color StaleColor = Color.FromArgb(255, 170, 178, 196);
    private static readonly IReadOnlyDictionary<int, string> IdToSlug =
        HeroIds.All.ToDictionary(p => p.Value, p => p.Key.Replace("npc_dota_hero_", ""));

    private readonly EnemyMapMemory _tracker;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 80 };
    private readonly ConcurrentDictionary<string, Bitmap> _icons = new();
    private readonly ConcurrentDictionary<string, byte> _pending = new();
    private readonly ConcurrentDictionary<string, DateTime> _retryAfter = new();
    private readonly string _iconFolder = Path.Combine(AppContext.BaseDirectory, "hero_icons");
    private OverlaySettings _settings = new();
    private Bitmap? _surface;
    private Font? _ageFont;
    private Font? _tagFont;
    private float _fontsForDiameter = -1f;
    private bool _resourcesDisposed;

    public bool Calibration { get; private set; }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            p.ExStyle |= 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080;
            return p;
        }
    }

    public MinimapOverlay(EnemyMapMemory tracker)
    {
        _tracker = tracker;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        _timer.Tick += (_, _) => { if (Visible) RenderLayered(); };
        _timer.Start();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e) { }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RenderLayered();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) RenderLayered();
    }

    public void SetCalibration(bool on)
    {
        Calibration = on;
        if (Visible) RenderLayered();
    }

    public void ApplySettings(OverlaySettings settings)
    {
        _settings = settings.Clone();
        _settings.Normalize();
        TopMost = _settings.TopMost;
        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        int side = Math.Min(_settings.Size, Math.Min(screen.Width, screen.Height));
        int x = _settings.Corner == "right" ? screen.Right - _settings.Side - side : screen.Left + _settings.Side;
        int y = screen.Bottom - _settings.Bottom - side;
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - side));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - side));
        Bounds = new Rectangle(x, y, side, side);
        _fontsForDiameter = -1f;
        RenderLayered();
    }

    private void RenderLayered()
    {
        if (!IsHandleCreated || IsDisposed) return;
        int w = Math.Max(1, Width), h = Math.Max(1, Height);
        if (_surface == null || _surface.Width != w || _surface.Height != h)
        {
            _surface?.Dispose();
            _surface = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        }
        using (var g = Graphics.FromImage(_surface))
        {
            g.Clear(Color.FromArgb(0));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            DrawOverlay(g, w, h);
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = _surface.GetHbitmap(Color.FromArgb(0));
        IntPtr oldBitmap = SelectObject(memDc, hBitmap);
        try
        {
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            var dst = new POINT { X = Left, Y = Top };
            var size = new SIZE { Cx = w, Cy = h };
            var src = new POINT();
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memDc, oldBitmap);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void DrawOverlay(Graphics g, int w, int h)
    {
        var snapshot = _tracker.Snapshot();
        var now = DateTime.UtcNow;
        float diameter = Math.Clamp(w * 0.074f * (_settings.IconPercent / 100f), 12f, w * 0.30f);
        EnsureFonts(diameter);
        float ring = Math.Max(2f, diameter * 0.105f);

        foreach (var pair in snapshot)
        {
            var hero = pair.Value;
            var pos = hero.LastPosition;
            if (Math.Abs(pos.X) > _settings.Extent || Math.Abs(pos.Y) > _settings.Extent) continue;
            double age = Math.Max(0, (now - hero.LastSeenTime).TotalSeconds);
            bool fresh = age <= 3, stale = age > 30;
            if (_settings.Mode == "missing" && fresh) continue;
            float cx = (0.5f + pos.X / (2f * _settings.Extent)) * w;
            float cy = (0.5f - pos.Y / (2f * _settings.Extent)) * h;
            if (cx < -diameter || cy < -diameter || cx > w + diameter || cy > h + diameter) continue;
            float opacity = stale ? 0.68f : fresh ? 1f : 0.95f;
            DrawMarker(g, hero, pair.Key, cx, cy, diameter, ring, age, fresh, stale, opacity);
        }

        if (Calibration)
        {
            using var frame = new Pen(Color.FromArgb(220, 114, 221, 255), Math.Max(1.5f, w / 180f)) { DashStyle = DashStyle.Dash };
            float half = frame.Width / 2f;
            g.DrawRectangle(frame, half, half, w - frame.Width, h - frame.Width);
            using var line = new Pen(Color.FromArgb(105, 114, 221, 255), 1f);
            g.DrawLine(line, w / 2f, 0, w / 2f, h);
            g.DrawLine(line, 0, h / 2f, w, h / 2f);
        }
    }

    private void DrawMarker(Graphics g, EnemyMemory hero, int id, float cx, float cy, float d, float ring, double age, bool fresh, bool stale, float opacity)
    {
        Color col = fresh ? FreshColor : stale ? StaleColor : MemoryColor;
        float r = d / 2f;
        var circle = new RectangleF(cx - r, cy - r, d, d);

        using (var shadow = new SolidBrush(Color.FromArgb((int)(80 * opacity), 0, 0, 0)))
            g.FillEllipse(shadow, cx - r + 1.5f, cy - r + 3f, d, d);
        using (var back = new SolidBrush(Color.FromArgb((int)(245 * opacity), 13, 17, 25)))
            g.FillEllipse(back, circle);

        float inset = ring + 1.2f;
        var face = new RectangleF(cx - r + inset, cy - r + inset, d - 2f * inset, d - 2f * inset);
        string slug = SlugFor(hero, id);
        Bitmap? portrait = slug.Length > 0 ? GetOrQueueIcon(slug) : null;
        if (portrait != null)
        {
            using var clip = new GraphicsPath();
            clip.AddEllipse(face);
            var state = g.Save();
            try
            {
                g.SetClip(clip, CombineMode.Intersect);
                float s = Math.Min(portrait.Width, portrait.Height);
                float sx = (portrait.Width - s) / 2f, sy = (portrait.Height - s) / 2f;
                var dest = Rectangle.Round(face);
                if (stale)
                {
                    using var attrs = new ImageAttributes();
                    attrs.SetColorMatrix(new ColorMatrix(new[]
                    {
                        new[] { 0.30f, 0.30f, 0.30f, 0f, 0f },
                        new[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                        new[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                        new[] { 0f, 0f, 0f, 0.78f, 0f },
                        new[] { 0f, 0f, 0f, 0f, 1f }
                    }));
                    g.DrawImage(portrait, dest, sx, sy, s, s, GraphicsUnit.Pixel, attrs);
                }
                else
                {
                    g.DrawImage(portrait, dest, sx, sy, s, s, GraphicsUnit.Pixel);
                }
            }
            finally { g.Restore(state); }
        }
        else
        {
            using var inner = new SolidBrush(Color.FromArgb((int)(232 * opacity), 31, 38, 54));
            g.FillEllipse(inner, face);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            using var text = new SolidBrush(Color.FromArgb((int)(238 * opacity), 226, 233, 247));
            g.DrawString(TagFor(hero, id), _tagFont!, text, face, format);
        }

        using (var pen = new Pen(Color.FromArgb((int)(255 * opacity), col), ring))
            g.DrawEllipse(pen, cx - r + ring / 2f, cy - r + ring / 2f, d - ring, d - ring);

        string ageLabel = age < 1 ? "<1с" : age < 60 ? ((int)age) + "с" : ((int)age / 60) + ":" + ((int)age % 60).ToString("00");
        var measured = g.MeasureString(ageLabel, _ageFont!);
        float bh = Math.Max(14f, _ageFont!.Size + 6f);
        float bw = Math.Max(26f, measured.Width + 9f);
        var badge = new RectangleF(cx - bw / 2f, cy + r + 2f, bw, bh);
        if (badge.Bottom > Height - 1f) badge.Y = cy - r - bh - 2f;
        if (badge.Right > Width - 1f) badge.X = Width - bw - 1f;
        if (badge.X < 1f) badge.X = 1f;
        using (var path = RoundRect(badge, bh / 2f))
        using (var back = new SolidBrush(Color.FromArgb((int)(228 * opacity), 8, 10, 15)))
            g.FillPath(back, path);
        using (var path = RoundRect(badge, bh / 2f))
        using (var pen = new Pen(Color.FromArgb((int)(135 * opacity), col), 1f))
            g.DrawPath(pen, path);
        using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        using var brush = new SolidBrush(Color.FromArgb((int)(248 * opacity), 244, 243, 251));
        g.DrawString(ageLabel, _ageFont, brush, badge, centered);
    }

    private void EnsureFonts(float diameter)
    {
        if (_ageFont != null && Math.Abs(_fontsForDiameter - diameter) < 0.35f) return;
        _ageFont?.Dispose();
        _tagFont?.Dispose();
        float size = Math.Max(8f, diameter * 0.31f);
        _ageFont = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        _tagFont = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        _fontsForDiameter = diameter;
    }

    private static string SlugFor(EnemyMemory hero, int id)
    {
        string name = hero.Name ?? string.Empty;
        if (name.StartsWith("npc_dota_hero_", StringComparison.OrdinalIgnoreCase))
            return name.Substring("npc_dota_hero_".Length).ToLowerInvariant();
        if (IdToSlug.TryGetValue(id, out var slug)) return slug;
        return name.ToLowerInvariant().Replace(' ', '_');
    }

    private static string TagFor(EnemyMemory hero, int id)
    {
        string slug = SlugFor(hero, id);
        if (slug.Length == 0) return id.ToString();
        var parts = slug.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return id.ToString();
        if (parts.Length > 1) return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
        return parts[0].Substring(0, Math.Min(3, parts[0].Length)).ToUpperInvariant();
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180f, 90f);
        path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
        path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    private Bitmap? GetOrQueueIcon(string slug)
    {
        if (_icons.TryGetValue(slug, out var bmp)) return bmp;
        if (_retryAfter.TryGetValue(slug, out var until) && until > DateTime.UtcNow) return null;
        if (_pending.TryAdd(slug, 0)) _ = Task.Run(() => LoadIcon(slug));
        return null;
    }

    private void LoadIcon(string slug)
    {
        string cached = Path.Combine(_iconFolder, slug + ".png");
        try
        {
            byte[]? bytes = null;
            if (File.Exists(cached))
            {
                bytes = File.ReadAllBytes(cached);
                if (bytes.Length < 64)
                {
                    bytes = null;
                    try { File.Delete(cached); } catch { }
                }
            }
            if (bytes == null)
            {
                // Сначала официальная иконка героя, затем широкий портрет как запасной вариант.
                foreach (var url in new[] { HeroCdn + "icons/" + slug + ".png", HeroCdn + slug + ".png" })
                {
                    try
                    {
                        using var response = Http.GetAsync(url).GetAwaiter().GetResult();
                        if (!response.IsSuccessStatusCode) continue;
                        var data = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        if (data.Length == 0) continue;
                        bytes = data;
                        Directory.CreateDirectory(_iconFolder);
                        File.WriteAllBytes(cached, data);
                        break;
                    }
                    catch { }
                }
            }
            if (bytes == null)
            {
                _retryAfter[slug] = DateTime.UtcNow.AddSeconds(60);
                return;
            }
            using var stream = new MemoryStream(bytes);
            using var source = new Bitmap(stream);
            var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            using (var cg = Graphics.FromImage(copy)) cg.DrawImageUnscaled(source, 0, 0);
            copy.SetResolution(96f, 96f);
            _icons[slug] = copy;
        }
        catch
        {
            _retryAfter[slug] = DateTime.UtcNow.AddSeconds(60);
        }
        finally
        {
            _pending.TryRemove(slug, out _);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_resourcesDisposed)
        {
            _resourcesDisposed = true;
            _timer.Stop();
            _timer.Dispose();
            _ageFont?.Dispose();
            _tagFont?.Dispose();
            _surface?.Dispose();
            foreach (var bmp in _icons.Values) bmp.Dispose();
            _icons.Clear();
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int Cx; public int Cy; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}

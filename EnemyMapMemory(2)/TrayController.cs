using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public sealed class TrayController : ApplicationContext
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly MinimapOverlay _overlay;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _showItem;
    private readonly ToolStripMenuItem _calibrationItem;
    private readonly System.Windows.Forms.Timer _keys = new() { Interval = 120 };
    private readonly Icon _trayIcon;
    private OverlaySettings _settings;
    private SettingsForm? _form;
    private bool _exiting;
    private bool _keysUnavailable;
    private bool _cleaned;

    public TrayController(EnemyMapMemory tracker)
    {
        _settings = OverlaySettings.Load();
        _overlay = new MinimapOverlay(tracker);
        _trayIcon = MakeIcon();
        _menu = new ContextMenuStrip();

        var settingsItem = new ToolStripMenuItem("Настройки…");
        settingsItem.Click += (_, _) => ShowSettings();
        _showItem = new ToolStripMenuItem("Скрыть виджет");
        _showItem.Click += (_, _) => ToggleOverlay();
        _calibrationItem = new ToolStripMenuItem("Рамка калибровки");
        _calibrationItem.Click += (_, _) => SetCalibration(!_overlay.Calibration);

        _menu.Items.Add(settingsItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_showItem);
        _menu.Items.Add(_calibrationItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Выход", null, (_, _) => Exit());
        _menu.Opening += (_, _) =>
        {
            _showItem.Text = _overlay.Visible ? "Скрыть виджет" : "Показать виджет";
            _calibrationItem.Checked = _overlay.Calibration;
        };

        _tray = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "EnemyMapMemory — оверлей миникарты",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowSettings();

        _overlay.ApplySettings(_settings);
        _overlay.Show();

        _keys.Tick += (_, _) => PollConsole();
        _keys.Start();
    }

    private void ShowSettings()
    {
        if (_form == null || _form.IsDisposed)
        {
            _form = new SettingsForm(_settings);
            _form.Applied += s =>
            {
                _settings = s.Clone();
                _settings.Normalize();
                _overlay.ApplySettings(_settings);
            };
            _form.CalibrationChanged += SetCalibration;
            _form.FormClosing += OnFormClosing;
        }
        _form.Bind(_settings);
        _form.BindCalibration(_overlay.Calibration);
        if (!_form.Visible) _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
        _form.BringToFront();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_exiting || e.CloseReason == CloseReason.ApplicationExitCall) return;
        e.Cancel = true;
        _form?.Hide();
    }

    private void ToggleOverlay()
    {
        if (_overlay.Visible)
        {
            _overlay.Hide();
            return;
        }
        _overlay.Show();
        _overlay.ApplySettings(_settings);
        if (_form != null && !_form.IsDisposed) _form.BindCalibration(_overlay.Calibration);
    }

    private void SetCalibration(bool on)
    {
        _overlay.SetCalibration(on);
        if (_form != null && !_form.IsDisposed) _form.BindCalibration(on);
    }

    private void ReloadSettings()
    {
        _settings = OverlaySettings.Load();
        _overlay.ApplySettings(_settings);
        if (_form != null && !_form.IsDisposed)
        {
            _form.Bind(_settings);
            _form.BindCalibration(_overlay.Calibration);
        }
        Console.WriteLine("overlay.ini перечитан: " + OverlaySettings.FilePath);
    }

    private void PollConsole()
    {
        if (_keysUnavailable || _exiting || Console.IsInputRedirected) return;
        try
        {
            while (Console.KeyAvailable)
            {
                var key = Console.ReadKey(true).Key;
                switch (key)
                {
                    case ConsoleKey.C: SetCalibration(!_overlay.Calibration); break;
                    case ConsoleKey.H: ToggleOverlay(); break;
                    case ConsoleKey.R: ReloadSettings(); break;
                    case ConsoleKey.S: ShowSettings(); break;
                    case ConsoleKey.Enter: Exit(); break;
                }
            }
        }
        catch (InvalidOperationException) { _keysUnavailable = true; }
        catch (IOException) { _keysUnavailable = true; }
    }

    private void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_cleaned)
        {
            _cleaned = true;
            _keys.Stop();
            _keys.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _trayIcon.Dispose();
            if (_form != null && !_form.IsDisposed) _form.Dispose();
            _form = null;
            if (!_overlay.IsDisposed) _overlay.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Icon MakeIcon()
    {
        try
        {
            using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var disc = new SolidBrush(Color.FromArgb(255, 23, 27, 40));
                using var edge = new Pen(Color.FromArgb(255, 167, 139, 250), 2.4f);
                g.FillEllipse(disc, 2, 2, 28, 28);
                g.DrawEllipse(edge, 2.6f, 2.6f, 26.8f, 26.8f);
                using var pin = new SolidBrush(Color.FromArgb(255, 94, 227, 166));
                g.FillEllipse(pin, 12.2f, 6.8f, 7.6f, 7.6f);
                using var stem = new Pen(Color.FromArgb(255, 94, 227, 166), 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(stem, 16f, 15.5f, 16f, 23.5f);
                using var dot = new SolidBrush(Color.FromArgb(255, 255, 200, 87));
                g.FillEllipse(dot, 14.3f, 21.8f, 3.4f, 3.4f);
            }
            IntPtr handle = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(handle);
                return (Icon)temp.Clone();
            }
            finally { DestroyIcon(handle); }
        }
        catch
        {
            return (Icon)SystemIcons.Application.Clone();
        }
    }
}

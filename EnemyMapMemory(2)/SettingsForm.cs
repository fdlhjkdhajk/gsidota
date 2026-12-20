using System;
using System.Drawing;
using System.Windows.Forms;

public sealed class SettingsForm : Form
{
    private static readonly Color Bg = Color.FromArgb(18, 21, 30);
    private static readonly Color Ink = Color.FromArgb(238, 240, 247);
    private static readonly Color Muted = Color.FromArgb(152, 162, 184);
    private static readonly Color Accent = Color.FromArgb(139, 92, 246);

    private readonly TableLayoutPanel _root = new();
    private readonly NumericUpDown _size = new() { Minimum = 120, Maximum = 1600, Increment = 10, Value = 300 };
    private readonly NumericUpDown _side = new() { Minimum = 0, Maximum = 4000, Increment = 5, Value = 24 };
    private readonly NumericUpDown _bottom = new() { Minimum = 0, Maximum = 4000, Increment = 5, Value = 24 };
    private readonly NumericUpDown _extent = new() { Minimum = 1000, Maximum = 50000, Increment = 256, Value = 8192 };
    private readonly NumericUpDown _iconPercent = new() { Minimum = 50, Maximum = 200, Increment = 5, Value = 100 };
    private readonly ComboBox _corner = new();
    private readonly ComboBox _mode = new();
    private readonly CheckBox _topMost = new() { AutoSize = true };
    private readonly CheckBox _calibration = new() { Text = "Показывать рамку калибровки поверх игры", AutoSize = true };
    private readonly Label _status = new();
    private int _row;
    private bool _binding;

    public event Action<OverlaySettings>? Applied;
    public event Action<bool>? CalibrationChanged;

    public SettingsForm(OverlaySettings initial)
    {
        Text = "Настройки EnemyMapMemory";
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Bg;
        ForeColor = Ink;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = true;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 700);
        AutoScroll = true;
        ShowInTaskbar = true;

        _corner.Items.AddRange(new object[] { "Слева внизу", "Справа внизу" });
        _mode.Items.AddRange(new object[] { "Все записи", "Только пропавшие с карты" });
        foreach (var combo in new[] { _corner, _mode })
        {
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.FlatStyle = FlatStyle.Flat;
            combo.BackColor = Color.FromArgb(11, 14, 21);
            combo.ForeColor = Ink;
            combo.Font = new Font("Segoe UI", 9.5f);
        }
        foreach (var num in new[] { _size, _side, _bottom, _extent, _iconPercent })
        {
            num.BorderStyle = BorderStyle.FixedSingle;
            num.BackColor = Color.FromArgb(11, 14, 21);
            num.ForeColor = Ink;
            num.Font = new Font("Segoe UI", 9.5f);
        }
        foreach (var check in new[] { _topMost, _calibration })
        {
            check.BackColor = Bg;
            check.ForeColor = Ink;
            check.FlatStyle = FlatStyle.Flat;
            check.Font = new Font("Segoe UI", 9.5f);
        }

        _root.Dock = DockStyle.Top;
        _root.AutoSize = true;
        _root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _root.ColumnCount = 2;
        _root.Padding = new Padding(22, 18, 22, 18);
        _root.BackColor = Bg;
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        Controls.Add(_root);

        AddSection("Позиция и размер");
        AddField("Размер виджета, пиксели", _size, 0);
        AddField("Сторона экрана", _corner, 1);
        AddField("Отступ сбоку, пиксели", _side, 0);
        AddField("Отступ снизу, пиксели", _bottom, 1);

        AddSection("Иконки и данные");
        AddField("Предел координат, ±", _extent, 0);
        AddField("Иконки Dota, % — Minimap Hero Size", _iconPercent, 1);
        AddField("Что показывать", _mode, 0);
        AddField("Поверх всех окон", _topMost, 1);
        AddWide(_calibration);
        AddWide(Note("50–200% — это параметр «Minimap Hero Size» из Dota 2: Настройки → Игра → Миникарта. Он меняет размер иконок героев, а не размер самой карты. Поставьте в игре столько же процентов и подберите «Размер виджета» под вашу миникарту."));
        AddWide(Note("Рамка калибровки повторяет границы виджета. Совместите её с игровой картой, затем выключите."));
        AddWide(_status);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            BackColor = Bg,
            WrapContents = false,
            Margin = new Padding(0, 10, 0, 0)
        };
        var close = MakeButton("Закрыть", false);
        var save = MakeButton("Сохранить", true);
        var defaults = MakeButton("По умолчанию", false);
        close.Click += (_, _) => Close();
        save.Click += (_, _) => SaveSettings();
        defaults.Click += (_, _) =>
        {
            Bind(new OverlaySettings());
            _status.Text = "Значения по умолчанию. Нажмите «Сохранить», чтобы применить.";
        };
        buttons.Controls.Add(close);
        buttons.Controls.Add(save);
        buttons.Controls.Add(defaults);
        AddWide(buttons);

        _topMost.Text = "Держать поверх других окон";
        _calibration.CheckedChanged += (_, _) => { if (!_binding) CalibrationChanged?.Invoke(_calibration.Checked); };
        _status.AutoSize = true;
        _status.ForeColor = Muted;
        _status.BackColor = Bg;
        _status.Margin = new Padding(0, 8, 0, 0);
        Bind(initial);
        BindCalibration(false);
    }

    public void Bind(OverlaySettings s)
    {
        _binding = true;
        _size.Value = Math.Clamp(s.Size, (int)_size.Minimum, (int)_size.Maximum);
        _side.Value = Math.Clamp(s.Side, (int)_side.Minimum, (int)_side.Maximum);
        _bottom.Value = Math.Clamp(s.Bottom, (int)_bottom.Minimum, (int)_bottom.Maximum);
        _extent.Value = Math.Clamp(s.Extent, (int)_extent.Minimum, (int)_extent.Maximum);
        _iconPercent.Value = Math.Clamp(s.IconPercent, (int)_iconPercent.Minimum, (int)_iconPercent.Maximum);
        _corner.SelectedIndex = s.Corner == "right" ? 1 : 0;
        _mode.SelectedIndex = s.Mode == "missing" ? 1 : 0;
        _topMost.Checked = s.TopMost;
        _status.Text = "Файл настроек: " + OverlaySettings.FilePath;
        _binding = false;
    }

    public void BindCalibration(bool on)
    {
        _binding = true;
        _calibration.Checked = on;
        _binding = false;
    }

    private void EnsureRow()
    {
        while (_root.RowStyles.Count <= _row) _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowCount = _row + 1;
    }

    private void AddSection(string title)
    {
        EnsureRow();
        var label = new Label
        {
            Text = title.ToUpperInvariant(),
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = Accent,
            BackColor = Bg,
            Margin = new Padding(0, 14, 0, 8)
        };
        _root.Controls.Add(label, 0, _row);
        _root.SetColumnSpan(label, 2);
        _row++;
    }

    private void AddField(string caption, Control input, int column)
    {
        EnsureRow();
        var cell = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            BackColor = Bg,
            Margin = new Padding(0, 0, column == 0 ? 10 : 0, 10)
        };
        cell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cell.Controls.Add(new Label
        {
            Text = caption,
            AutoSize = true,
            ForeColor = Muted,
            BackColor = Bg,
            Margin = new Padding(0, 0, 0, 5)
        }, 0, 0);
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(0, 0, 0, 0);
        if (input is NumericUpDown num) num.TextAlign = HorizontalAlignment.Left;
        cell.Controls.Add(input, 0, 1);
        _root.Controls.Add(cell, column, _row);
        if (column == 1) _row++;
    }

    private void AddWide(Control control)
    {
        EnsureRow();
        control.Dock = DockStyle.Top;
        _root.Controls.Add(control, 0, _row);
        _root.SetColumnSpan(control, 2);
        _row++;
    }

    private static Label Note(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(530, 0),
            ForeColor = Muted,
            BackColor = Bg,
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(0, 4, 0, 4)
        };
    }

    private static Button MakeButton(string text, bool primary)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            BackColor = primary ? Accent : Color.FromArgb(37, 43, 59),
            ForeColor = Ink,
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(8, 0, 0, 0),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(62, 71, 94);
        button.FlatAppearance.BorderSize = 1;
        return button;
    }

    private OverlaySettings CollectSettings()
    {
        var s = new OverlaySettings
        {
            Corner = _corner.SelectedIndex == 1 ? "right" : "left",
            Size = (int)_size.Value,
            Side = (int)_side.Value,
            Bottom = (int)_bottom.Value,
            Extent = (int)_extent.Value,
            Mode = _mode.SelectedIndex == 1 ? "missing" : "all",
            IconPercent = (int)_iconPercent.Value,
            TopMost = _topMost.Checked
        };
        s.Normalize();
        return s;
    }

    private void SaveSettings()
    {
        var s = CollectSettings();
        if (!s.Save())
        {
            _status.Text = "Не удалось записать overlay.ini — подробности в консоли.";
            MessageBox.Show(this, "Не удалось записать overlay.ini. Проверьте права на папку и подробности в консоли.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Applied?.Invoke(s);
        _status.Text = "Сохранено: " + OverlaySettings.FilePath;
    }
}

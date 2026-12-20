using System;
using System.Collections.Concurrent;
using System.Text;
using System.Windows.Forms;
using Dota2GSI.Nodes;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var team = Array.Exists(args, a => a.Equals("dire", StringComparison.OrdinalIgnoreCase))
            ? PlayerTeam.Dire : PlayerTeam.Radiant;
        using var tracker = new EnemyMapMemory(team, HeroIds.All);
        var lastLog = new ConcurrentDictionary<int, DateTime>();
        tracker.EnemySpotted += (id, e) =>
        {
            // В консоль пишем не чаще раза в секунду на героя, чтобы не тормозить приём пакетов.
            if (lastLog.TryGetValue(id, out var prev) && (DateTime.UtcNow - prev).TotalSeconds < 1) return;
            lastLog[id] = DateTime.UtcNow;
            Console.WriteLine($"{e.LastSeenTime:HH:mm:ss.fff} UTC | {e.Team} | {e.Name} #{id} | X={e.LastPosition.X}, Y={e.LastPosition.Y}");
        };

        try
        {
            tracker.Start();
            Console.WriteLine($"Слушаю GSI на localhost:3000. Сторона: {team}. Значок — в системном трее.");
            Console.WriteLine("Enter — выход, C — калибровка, H — скрыть/показать, R — перечитать overlay.ini, S — настройки.");
            Console.WriteLine("overlay.ini: " + OverlaySettings.FilePath);
            using var controller = new TrayController(tracker);
            Application.Run(controller);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Ошибка: " + ex.Message);
            return 1;
        }
    }
}

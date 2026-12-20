using System;
using System.Collections.Generic;
using System.Numerics;
using Dota2GSI;
using Dota2GSI.Nodes;

public sealed record EnemyMemory(
    string Name, PlayerTeam Team, Vector2 LastPosition, DateTime LastSeenTime)
{
    public bool IsStale => DateTime.UtcNow - LastSeenTime > TimeSpan.FromSeconds(30);
}

public sealed class EnemyMapMemory : IDisposable
{
    private readonly Dictionary<int, EnemyMemory> _memory = new();
    private readonly object _sync = new();
    private readonly object _lifecycle = new();
    private readonly PlayerTeam _perspective;
    private readonly IReadOnlyDictionary<string, int> _heroIds;
    private readonly int _port;
    private GameStateListener? _listener;
    private string? _match;
    private PlayerTeam? _enemy;
    public event Action<int, EnemyMemory>? EnemySpotted;

    public EnemyMapMemory(PlayerTeam perspective, IReadOnlyDictionary<string, int> heroIds,
                          int port = 3000)
    {
        if (perspective is not (PlayerTeam.Radiant or PlayerTeam.Dire))
            throw new ArgumentOutOfRangeException(nameof(perspective));
        _perspective = perspective;
        _heroIds = heroIds;
        _port = port;
    }

    public void Start()
    {
        lock (_lifecycle)
        {
            if (_listener != null) return;
            var listener = new GameStateListener(_port);
            listener.NewGameState += OnState;
            try
            {
                if (!listener.Start())
                    throw new InvalidOperationException($"Не удалось открыть порт {_port}");
                _listener = listener;
            }
            catch
            {
                listener.NewGameState -= OnState;
                throw;
            }
        }
    }

    public void Stop()
    {
        lock (_lifecycle)
        {
            if (_listener == null) return;
            _listener.NewGameState -= OnState;
            _listener.Stop();
            _listener = null;
        }
    }

    public void Dispose() => Stop();

    public Dictionary<int, EnemyMemory> Snapshot()
    {
        lock (_sync) return new Dictionary<int, EnemyMemory>(_memory);
    }

    public void Clear()
    {
        lock (_sync) _memory.Clear();
    }

    private void OnState(GameState gs)
    {
        if (gs == null) return;
        var local = gs.Player?.LocalPlayer?.Team;
        var side = local is PlayerTeam.Radiant or PlayerTeam.Dire
            ? local.Value : _perspective;
        var enemy = side == PlayerTeam.Radiant ? PlayerTeam.Dire : PlayerTeam.Radiant;
        var match = gs.Map?.MatchID.ToString();
        var updates = new Dictionary<int, EnemyMemory>();
        var now = DateTime.UtcNow;

        void Add(int id, string name, int x, int y)
        {
            // -1 также может быть реальной координатой. Пропускаем неоднозначные точки.
            if (id <= 0 || string.IsNullOrWhiteSpace(name) || x == -1 || y == -1) return;
            updates[id] = new EnemyMemory(name, enemy, new Vector2(x, y), now);
        }

        if (gs.Hero != null && gs.Hero.Teams.Count > 0)
        {
            // Наблюдатель: доступность в пакете, не видимость для команды.
            foreach (var entry in gs.Hero.GetForTeam(enemy))
            {
                var h = entry.Value;
                if (h != null && h.IsAlive)
                    Add(h.ID, h.Name, h.Location.X, h.Location.Y);
            }
        }
        else if (gs.Minimap != null && (local is PlayerTeam.Radiant or PlayerTeam.Dire))
        {
            // Игрок: только переданные маркеры. Не повторяем старые координаты из памяти.
            foreach (var entry in gs.Minimap.GetForTeam(enemy))
            {
                var m = entry.Value;
                if (m != null && !string.IsNullOrEmpty(m.UnitName) &&
                    _heroIds.TryGetValue(m.UnitName, out int id))
                    Add(id, m.UnitName, m.Location.X, m.Location.Y);
            }
        }

        lock (_sync)
        {
            if (long.TryParse(match, out var number) && number > 0 && _match != match)
            {
                _match = match;
                _memory.Clear();
            }
            if (_enemy != enemy) _memory.Clear();
            _enemy = enemy;
            foreach (var (id, memory) in updates) _memory[id] = memory;
        }
        foreach (var (id, memory) in updates) EnemySpotted?.Invoke(id, memory);
    }
}

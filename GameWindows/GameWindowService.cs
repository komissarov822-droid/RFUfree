using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RFMacroIsland;

public sealed record GameWindow(nint Handle, uint Pid, int Number)
{
    public bool IsAlive => Native.IsWindow(Handle) && Native.GetWindowThreadProcessId(Handle, out var p) != 0 && p == Pid;

    /// <summary>null — ввод можно отправить, иначе причина.</summary>
    public string? Problem()
    {
        if (!IsAlive) return "окно закрыто";
        if (Native.IsHungAppWindow(Handle)) return "игра не отвечает";
        if (!Native.PostMessage(Handle, 0, 0, 0) && Marshal.GetLastWin32Error() == 5)
            return "доступ запрещён: запустите от администратора";
        return null;
    }
}

public sealed class GameWindowService
{
    private readonly Dictionary<nint, GameWindow> _known = new();

    public IReadOnlyCollection<GameWindow> Windows => _known.Values;
    public GameWindow? ByNumber(int n) => _known.Values.FirstOrDefault(w => w.Number == n);

    // Поиск только по имени процесса: заголовок "RF Online" может быть и у вкладки браузера.
    public void Refresh(string filter)
    {
        var names = filter.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var w in _known.Values.Where(w => !w.IsAlive).ToList()) _known.Remove(w.Handle);

        var found = new List<(nint Handle, uint Pid, DateTime Started)>();
        var matched = new HashSet<nint>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId) return true;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                var name = p.ProcessName;
                if (!names.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase))) return true;
                matched.Add(h);
                if (_known.ContainsKey(h)) return true;
                var started = DateTime.MaxValue;
                try { started = p.StartTime; } catch (Win32Exception) { }
                found.Add((h, pid, started));
            }
            catch (ArgumentException) { }          // процесс уже завершён
            catch (InvalidOperationException) { }
            return true;
        }, 0);

        foreach (var h in _known.Keys.Where(h => !matched.Contains(h)).ToList()) _known.Remove(h);
        foreach (var f in found.OrderBy(f => f.Started))
        {
            var number = 1;
            while (ByNumber(number) != null) number++;
            _known[f.Handle] = new GameWindow(f.Handle, f.Pid, number);
        }
    }
}

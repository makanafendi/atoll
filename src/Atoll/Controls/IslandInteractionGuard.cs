using System.Collections.Generic;
using System.Windows.Controls.Primitives;

namespace Atoll.Controls;

public static class IslandInteractionGuard
{
    private static readonly HashSet<object> ActiveOwners = [];
    private static readonly object Gate = new();

    public static bool IsActive
    {
        get
        {
            lock (Gate) return ActiveOwners.Count > 0;
        }
    }

    public static void Begin(object owner)
    {
        lock (Gate) ActiveOwners.Add(owner);
    }

    public static void End(object owner)
    {
        lock (Gate) ActiveOwners.Remove(owner);
    }

    public static void Attach(Popup popup)
    {
        popup.Opened += (_, _) => Begin(popup);
        popup.Closed += (_, _) => End(popup);
        popup.Unloaded += (_, _) => End(popup);
    }
}

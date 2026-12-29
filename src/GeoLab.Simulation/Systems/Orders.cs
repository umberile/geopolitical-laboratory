using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

internal static class Orders
{
    public static void Issue(World w, Formation f, OrderKind kind, int target, string reason, int eventId = -1)
    {
        bool sameRoute = f.Order.Kind == kind && f.Order.Target == target;
        if (!sameRoute)
        {
            f.NextRegion = -1;
            f.ProgressMeters = 0;
        }
        f.Order.Kind = kind;
        f.Order.Target = target;
        f.Order.Reason = reason;
        f.Order.IssuedTick = w.Tick;
        f.Order.EventId = eventId;
    }
}

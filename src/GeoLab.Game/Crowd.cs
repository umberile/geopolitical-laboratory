using System.Numerics;
using GeoLab.Engine.Graphics;

namespace GeoLab.Game;

/// <summary>
/// A mark that needs room on the map: armies of one country standing close together, or fights
/// close together. Positions are in screen units, but do not change when the map is moved.
/// </summary>
internal sealed class Marker
{
    /// <summary>The country it belongs to, or -1 for a fight.</summary>
    public required int Country { get; init; }
    /// <summary>The formations or the battles it stands for.</summary>
    public required List<int> Members { get; init; }
    /// <summary>Where it would stand if it were alone.</summary>
    public required Vector2 Anchor { get; set; }
    public required float Radius { get; init; }
    /// <summary>The room it takes, with the second shield that shows behind a stack.</summary>
    public float Room => Members.Count > 1 ? Radius + 2 : Radius;
    public Vector2 At { get; set; }
    /// <summary>The places of the armies in it.</summary>
    public List<Vector2> Places { get; } = [];
}

/// <summary>
/// Keeps marks from covering each other and the names on the map. It remembers where marks stood, so
/// that they stay in place while time runs and only move when their armies do.
/// </summary>
internal sealed class Crowd
{
    private const int Rounds = 12;
    /// <summary>How much better another place must be before a mark moves there, in screen units.</summary>
    private const float Patience = 5;
    /// <summary>How far a mark may be pushed from its place, in radii. Further away it would mislead.</summary>
    private const float Leash = 1.9f;

    private readonly Dictionary<(bool Fight, int Member), (int Group, Vector2 Offset)> _before = [];

    /// <summary>Starts afresh, after a jump in time.</summary>
    public void Forget() => _before.Clear();

    /// <summary>
    /// Joins marks of one country that stand within reach of each other. Larger ones absorb smaller
    /// ones. Those that were together stay so a little longer, or they would flicker at the limit.
    /// </summary>
    public List<Marker> Join(IEnumerable<Marker> marks, float reach)
    {
        var joined = new List<Marker>();
        foreach (var mark in marks.OrderByDescending(m => m.Members.Count).ThenBy(m => m.Members[0]))
        {
            mark.Places.Add(mark.Anchor);
            Marker? near = null;
            float nearest = float.MaxValue;
            foreach (var j in joined)
            {
                if (j.Country != mark.Country) continue;
                float distance = Vector2.Distance(j.Anchor, mark.Anchor) / (Together(j, mark) ? 1.3f : 1);
                if (distance < reach && distance < nearest) (near, nearest) = (j, distance);
            }
            if (near is null)
            {
                joined.Add(mark);
                continue;
            }
            near.Anchor = Vector2.Lerp(near.Anchor, mark.Anchor, mark.Members.Count / (float)(near.Members.Count + mark.Members.Count));
            near.Members.AddRange(mark.Members);
            near.Places.AddRange(mark.Places);
        }
        return joined;
    }

    private bool Together(Marker a, Marker b) =>
        _before.TryGetValue((a.Country < 0, a.Members[0]), out var x) && _before.TryGetValue((b.Country < 0, b.Members[0]), out var y) && x.Group == y.Group;

    /// <summary>Moves marks apart and out of the reserved rooms, as little as possible.</summary>
    /// <remarks>
    /// Every mark in turn takes the best place near its own, but only if that is clearly better for all
    /// marks together than the place it has. So the search always ends, and a map on which nothing
    /// changed is left exactly as it was.
    /// </remarks>
    /// <param name="allowed">Whether a mark may stand somewhere. An army never stands on enemy land.</param>
    public void Settle(List<Marker> marks, IReadOnlyList<Rect> rooms, Func<Marker, Vector2, bool> allowed)
    {
        // Those further down are drawn over the others. The order never depends on where they were pushed.
        marks.Sort((a, b) => (a.Anchor.Y, a.Members[0]).CompareTo((b.Anchor.Y, b.Members[0])));
        var fresh = new HashSet<Marker>();
        foreach (var m in marks)
        {
            // The middle of several armies can lie across the front from all of them.
            if (!allowed(m, m.Anchor) && m.Places.Count > 0) m.Anchor = m.Places.OrderByDescending(p => allowed(m, p)).ThenBy(p => Vector2.DistanceSquared(p, m.Anchor)).First();
            m.At = m.Anchor;
            if (!_before.TryGetValue((m.Country < 0, m.Members[0]), out var known)) fresh.Add(m);
            else if (known.Offset.Length() <= m.Radius * Leash && allowed(m, m.Anchor + known.Offset)) m.At += known.Offset;
        }
        // Only what is close by can ever be in the way.
        var near = marks.ToDictionary(m => m, m => marks.Where(o => o != m && Vector2.Distance(o.Anchor, m.Anchor) < (o.Radius + m.Radius) * (Leash + 1) + 6).ToArray());
        var close = marks.ToDictionary(m => m, m => rooms.Where(r => r.Inset(-m.Radius * 4).Contains(m.Anchor)).ToArray());
        bool moved = true;
        for (int round = 0; moved && round < Rounds; round++)
        {
            moved = false;
            foreach (var m in marks)
            {
                var best = m.At;
                float least = Trouble(m, m.At, near[m], close[m]);
                // One that has just appeared has no place to keep, and simply takes the best.
                float gain = round == 0 && fresh.Contains(m) ? 0.1f : Patience;
                if (least < gain) continue;
                least -= gain;
                foreach (var at in Choices(m, near[m]))
                {
                    if (Vector2.Distance(at, m.Anchor) > m.Radius * Leash) continue;
                    float trouble = Trouble(m, at, near[m], close[m]) + Vector2.Distance(at, m.At) * 0.15f;
                    if (trouble < least && allowed(m, at)) (best, least) = (at, trouble);
                }
                moved |= best != m.At;
                m.At = best;
            }
        }

        _before.Clear();
        for (int i = 0; i < marks.Count; i++)
        {
            foreach (int member in marks[i].Members) _before[(marks[i].Country < 0, member)] = (i, marks[i].At - marks[i].Anchor);
        }
    }

    /// <summary>Its own place, rings around it, and places just beside each neighbour.</summary>
    private static IEnumerable<Vector2> Choices(Marker m, Marker[] near)
    {
        yield return m.Anchor;
        for (int ring = 1; ring <= 5; ring++)
        {
            for (int k = 0; k < 16; k++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * k / 16);
                yield return m.Anchor + new Vector2(cos, sin) * (m.Radius * Leash * ring / 5 * 0.999f);
            }
        }
        foreach (var o in near)
        {
            foreach (var side in (Vector2[])[m.At - o.At, m.Anchor - o.At])
            {
                if (side.LengthSquared() > 0.01f) yield return o.At + Vector2.Normalize(side) * (m.Room + o.Room + 1.5f);
            }
        }
    }

    /// <summary>How badly a mark would stand somewhere: over others, over names, and away from its own place.</summary>
    private static float Trouble(Marker m, Vector2 at, Marker[] near, Rect[] rooms)
    {
        float trouble = Vector2.Distance(at, m.Anchor) * (m.Country < 0 ? 0.6f : 0.25f); // Fights hardly move.
        foreach (var o in near)
        {
            // Edges that touch are of no concern, but hiding another mark is.
            float missing = m.Room + o.Room + 1 - Vector2.Distance(at, o.At);
            if (missing > 0) trouble += missing + 2 * Math.Max(0, missing - 4);
        }
        foreach (var room in rooms)
        {
            var grown = room.Inset(-m.Room);
            if (grown.Contains(at)) trouble += Math.Min(Math.Min(at.X - grown.X, grown.Right - at.X), Math.Min(at.Y - grown.Y, grown.Bottom - at.Y));
        }
        return trouble;
    }
}

namespace GeoLab.Game;

/// <summary>
/// A question that is answered by clicking the same thing again. The answer only counts once the
/// question has been visible for a moment, so that a double-click cannot agree to it unread.
/// </summary>
internal sealed class Consent(Func<long>? milliseconds = null)
{
    public const long ReadingTime = 700;
    private readonly Func<long> _now = milliseconds ?? (() => Environment.TickCount64);
    private string? _asked;
    private long _since;

    /// <summary>What the player is being asked about, or null.</summary>
    public string? Asked => _asked;

    public void Clear() => _asked = null;

    /// <summary>Returns true if the player has agreed to this. Otherwise asks, unless already asking.</summary>
    public bool Give(string what)
    {
        if (_asked == what) return _now() - _since >= ReadingTime;
        (_asked, _since) = (what, _now());
        return false;
    }
}

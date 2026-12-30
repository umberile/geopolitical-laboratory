using System.Globalization;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;

namespace GeoLab.Game;

/// <summary>A scrolling list of saved simulations, used by the main menu and the in-game menu.</summary>
internal sealed class SaveBrowser(Ui ui, Library library)
{
    private List<SaveEntry> _saves = library.Saves();
    private string? _doomed;
    public const string Loses = "This simulation could not be saved. Continuing loses the unsaved part";

    public IReadOnlyList<SaveEntry> Saves => _saves;

    public void Refresh()
    {
        _saves = library.Saves();
        _doomed = null;
    }

    /// <summary>
    /// Returns a save the player chose to open, or null. Opening <paramref name="risky"/> would lose
    /// unsaved work, and its button says so.
    /// </summary>
    public SaveEntry? Draw(Canvas c, Rect view, Action<string> report, string? risky = null)
    {
        var t = ui.Theme;
        if (_saves.Count == 0)
        {
            c.Text(t.Text, "No saved simulations yet.", new(view.X + 4, view.Y + 8), 15, t.Muted);
            return null;
        }
        SaveEntry? opened = null;
        float top = ui.BeginScroll("saves", view), y = top;
        foreach (var save in _saves)
        {
            var row = new Rect(view.X, y, view.Width - 10, 64);
            y += 68;
            if (row.Bottom < view.Y || row.Y > view.Bottom) continue;
            c.FillRect(row, t.Raised.WithAlpha(ui.Hovers(row) ? 1 : 0.55f));
            c.Text(t.Strong, t.Strong.Truncate(save.Name, 16, row.Width - 216), new(row.X + 12, row.Y + 9), 16, t.Ink);
            string detail = save.Problem.Length > 0 ? save.Problem
                : $"{save.Summary!.Scenario}, {save.Summary.Date}, {(save.Summary.Timelines == 1 ? "1 timeline" : $"{save.Summary.Timelines} timelines")}";
            c.Text(t.Text, t.Text.Truncate(detail, 13, row.Width - 24), new(row.X + 12, row.Y + 39), 13, save.Problem.Length > 0 ? CounterArt.Condition(0) : t.Muted);
            ui.Tooltip(row with { Width = row.Width - 200 }, $"Saved {save.Saved.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)}. {save.Problem}");

            bool loses = risky == save.Path;
            var open = new Rect(row.Right - (loses ? 192 : 158), row.Y + 7, loses ? 100 : 66, 26);
            if (save.Problem.Length == 0 && ui.Button(open, loses ? "Open anyway" : "Open", active: _doomed is null, tooltip: loses ? Loses : null)) opened = save;
            bool sure = _doomed == save.Path;
            if (!ui.Button(new Rect(row.Right - 86, row.Y + 7, 78, 26), sure ? "Really?" : "Delete", sure, sure ? "Click again to delete this save for good" : null)) continue;
            if (!sure)
            {
                _doomed = save.Path;
                continue;
            }
            try
            {
                File.Delete(save.Path);
                report($"Deleted {save.Name}.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                report($"Could not delete {save.Name}: {e.Message}");
            }
            Refresh();
            break; // The list has changed under us.
        }
        ui.EndScroll("saves", y - top);
        return opened;
    }
}

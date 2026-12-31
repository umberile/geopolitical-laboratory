using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using GeoLab.Engine.Core;
using GeoLab.Engine.Graphics;
using SDL;
using static SDL.SDL3;

namespace GeoLab.Engine.Platform;

/// <summary>What a game supplies to the engine.</summary>
public interface IGame
{
    /// <summary>
    /// Runs a fixed number of times per second, whatever the frame rate. A frame may contain several
    /// updates or none, so this never sees input.
    /// </summary>
    void Update(float seconds);
    /// <summary>
    /// Runs once per frame. Input is handled here, along with purely visual motion, which uses the
    /// real time since the last frame.
    /// </summary>
    void Draw(Canvas canvas, Input input, float seconds);
    /// <summary>Asked when the player wants to close the window. Returning false keeps it open.</summary>
    bool MayClose() => true;
    /// <summary>What the game is doing, for the log. Asked about once a minute.</summary>
    string Status() => "";
}

/// <summary>Owns the window and the main loop.</summary>
public sealed unsafe class GameWindow : IDisposable
{
    public const int UpdatesPerSecond = 60;
    /// <summary>Layouts can rely on at least this much space, in logical units.</summary>
    public static readonly Vector2 MinimumSize = new(1024, 640);

    private readonly SDL_Window* _window;
    private readonly SDL_Renderer* _renderer;
    private readonly FrameLog _frameLog = new();
    private readonly FixedStepClock _clock = new(1.0 / UpdatesPerSecond);
    private string? _screenshotPath;
    private Action<string>? _screenshotDone;
    private bool _open = true, _closing;

    public GameWindow(string title, int width, int height)
    {
        SystemReport.Listen();
        SystemReport.Machine();
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) throw Failure("SDL could not start");
        var (wide, high) = FitToDisplay(width, height);
        _window = SDL_CreateWindow(title, wide, high, SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY);
        if (_window == null) throw Failure("The window could not be opened");
        SDL_SetWindowMinimumSize(_window, (int)MinimumSize.X, (int)MinimumSize.Y);
        _renderer = SDL_CreateRenderer(_window, (byte*)null);
        if (_renderer == null) throw Failure("No renderer is available");
        SDL_SetRenderVSync(_renderer, 1);
        SDL_SetRenderDrawBlendMode(_renderer, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        Canvas = new Canvas(_renderer);
        MeasureWindow();
        Log.Info($"Window {Canvas.Size.X}x{Canvas.Size.Y} at scale {Canvas.Scale}");
        SystemReport.Drawing(_renderer);
    }

    public Canvas Canvas { get; }
    public Input Input { get; } = new();
    public FrameStats FrameTimes { get; } = new();
    public long Frames { get; private set; }

    /// <summary>Closes the window without asking the game.</summary>
    public void Close() => _open = false;

    /// <summary>Closes the window if the game agrees, as the title bar's close button does.</summary>
    public void RequestClose() => _closing = true;

    /// <summary>Saves the next completed frame as a PNG file.</summary>
    public void SaveScreenshot(string path, Action<string>? done = null)
    {
        _screenshotPath = path;
        _screenshotDone = done;
    }

    public void ToggleFullscreen()
    {
        bool full = (SDL_GetWindowFlags(_window) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0;
        SDL_SetWindowFullscreen(_window, !full);
    }

    public void Run(IGame game)
    {
        long last = Stopwatch.GetTimestamp();
        double work = 0;
        while (_open)
        {
            long now = Stopwatch.GetTimestamp();
            double elapsed = Stopwatch.GetElapsedTime(last, now).TotalSeconds;
            last = now;
            if (Frames == 1) Log.Info($"First picture after {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms.");
            if (Frames > 0 && _frameLog.Add(elapsed * 1000, work) is { } remark) Log.Warn(remark);
            if (_frameLog.Due) Report(game);

            Input.BeginFrame();
            PumpEvents();
            if (_closing && game.MayClose()) break;
            _closing = false;
            MeasureWindow();
            if (Input.WantsText != SDL_TextInputActive(_window))
            {
                if (Input.WantsText) SDL_StartTextInput(_window);
                else SDL_StopTextInput(_window);
            }
            int steps = _clock.Advance(elapsed);
            for (int i = 0; i < steps; i++) game.Update((float)_clock.StepSeconds);

            Canvas.Begin();
            game.Draw(Canvas, Input, (float)Math.Min(elapsed, 0.25));
            Canvas.Flush();
            FrameTimes.Add(work = Stopwatch.GetElapsedTime(now).TotalMilliseconds);
            if (_screenshotPath is not null) Capture();
            SDL_RenderPresent(_renderer);
            Frames++;
        }
        Report(game);
    }

    private void Report(IGame game)
    {
        Log.Info(_frameLog.Take());
        Log.Info($"Window {Canvas.Size.X:F0}x{Canvas.Size.Y:F0} at scale {Canvas.Scale:F2}. {Canvas.Triangles:N0} triangles in {Canvas.DrawCalls} calls. "
            + $"Memory {Environment.WorkingSet / 1_000_000:N0} MB, of which {GC.GetTotalMemory(false) / 1_000_000:N0} MB in use by the game. Power: {SystemReport.Power()}.");
        if (game.Status() is { Length: > 0 } status) Log.Info(status);
    }

    private void MeasureWindow()
    {
        int width, height;
        SDL_GetRenderOutputSize(_renderer, &width, &height);
        if (width <= 0 || height <= 0) return; // Minimized. Keep the last size.
        float scale = SDL_GetWindowDisplayScale(_window);
        // On a small window, shrink the interface a little so that the layout always fits.
        Canvas.Scale = Math.Min(scale > 0 ? scale : 1, Math.Min(width / MinimumSize.X, height / MinimumSize.Y));
        Canvas.Size = new Vector2(width, height) / Canvas.Scale;
    }

    /// <summary>
    /// Windows measures windows in physical pixels, so on a magnified display the requested size
    /// grows to match, up to what the screen can show.
    /// </summary>
    private static (int Width, int Height) FitToDisplay(int width, int height)
    {
        var display = SDL_GetPrimaryDisplay();
        float scale = Math.Max(1, SDL_GetDisplayContentScale(display));
        SDL_Rect usable;
        if (scale <= 1 || !SDL_GetDisplayUsableBounds(display, &usable)) return (width, height);
        return (Math.Max(width, Math.Min((int)(width * scale), usable.w)), Math.Max(height, Math.Min((int)(height * scale), usable.h)));
    }

    private Vector2 ToLogical(float x, float y) => new Vector2(x, y) * SDL_GetWindowPixelDensity(_window) / Canvas.Scale;

    private void PumpEvents()
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            switch (e.Type)
            {
                case SDL_EventType.SDL_EVENT_QUIT:
                    RequestClose();
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                    Input.Reset();
                    break;
                case SDL_EventType.SDL_EVENT_RENDER_DEVICE_RESET:
                    Canvas.RestoreAtlas();
                    break;
                case SDL_EventType.SDL_EVENT_RENDER_DEVICE_LOST:
                    throw new InvalidOperationException("The graphics device was lost and could not be recovered.");
                case SDL_EventType.SDL_EVENT_KEY_DOWN:
                    if (!e.key.repeat) Input.KeyDown(Translate(e.key.scancode));
                    if (e.key.scancode == SDL_Scancode.SDL_SCANCODE_BACKSPACE) Input.Type("\b");
                    break;
                case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                    Input.Type(Marshal.PtrToStringUTF8((nint)e.text.text) ?? "");
                    break;
                case SDL_EventType.SDL_EVENT_KEY_UP:
                    Input.KeyUp(Translate(e.key.scancode));
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                    Input.MoveTo(ToLogical(e.motion.x, e.motion.y));
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                    Input.MoveTo(ToLogical(e.button.x, e.button.y));
                    if (e.button.button is >= 1 and <= 3) Input.Button((MouseButton)(e.button.button - 1), e.button.down);
                    // One button change per frame, so the game sees each at its true position. The rest waits.
                    return;
                case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                    Input.Scroll(e.wheel.y);
                    break;
            }
        }
    }

    private static Key Translate(SDL_Scancode code) => code switch
    {
        SDL_Scancode.SDL_SCANCODE_SPACE => Key.Space,
        SDL_Scancode.SDL_SCANCODE_ESCAPE => Key.Escape,
        SDL_Scancode.SDL_SCANCODE_RETURN or SDL_Scancode.SDL_SCANCODE_KP_ENTER => Key.Enter,
        SDL_Scancode.SDL_SCANCODE_TAB => Key.Tab,
        SDL_Scancode.SDL_SCANCODE_LEFT => Key.Left,
        SDL_Scancode.SDL_SCANCODE_RIGHT => Key.Right,
        SDL_Scancode.SDL_SCANCODE_UP => Key.Up,
        SDL_Scancode.SDL_SCANCODE_DOWN => Key.Down,
        SDL_Scancode.SDL_SCANCODE_HOME => Key.Home,
        SDL_Scancode.SDL_SCANCODE_PAGEUP => Key.PageUp,
        SDL_Scancode.SDL_SCANCODE_PAGEDOWN => Key.PageDown,
        SDL_Scancode.SDL_SCANCODE_EQUALS or SDL_Scancode.SDL_SCANCODE_KP_PLUS => Key.Plus,
        SDL_Scancode.SDL_SCANCODE_MINUS or SDL_Scancode.SDL_SCANCODE_KP_MINUS => Key.Minus,
        SDL_Scancode.SDL_SCANCODE_A => Key.A,
        SDL_Scancode.SDL_SCANCODE_D => Key.D,
        SDL_Scancode.SDL_SCANCODE_S => Key.S,
        SDL_Scancode.SDL_SCANCODE_W => Key.W,
        SDL_Scancode.SDL_SCANCODE_R => Key.R,
        SDL_Scancode.SDL_SCANCODE_1 => Key.N1,
        SDL_Scancode.SDL_SCANCODE_2 => Key.N2,
        SDL_Scancode.SDL_SCANCODE_3 => Key.N3,
        SDL_Scancode.SDL_SCANCODE_4 => Key.N4,
        SDL_Scancode.SDL_SCANCODE_5 => Key.N5,
        SDL_Scancode.SDL_SCANCODE_F3 => Key.F3,
        SDL_Scancode.SDL_SCANCODE_F5 => Key.F5,
        SDL_Scancode.SDL_SCANCODE_F11 => Key.F11,
        SDL_Scancode.SDL_SCANCODE_F12 => Key.F12,
        _ => Key.Unknown,
    };

    private void Capture()
    {
        string path = _screenshotPath!;
        _screenshotPath = null;
        var surface = SDL_RenderReadPixels(_renderer, null);
        if (surface == null)
        {
            Report($"Screenshot failed: {SDL_GetError()}", failed: true);
            return;
        }
        var converted = SDL_ConvertSurface(surface, SDL_PixelFormat.SDL_PIXELFORMAT_RGB24);
        SDL_DestroySurface(surface);
        if (converted == null)
        {
            Report($"Screenshot failed: {SDL_GetError()}", failed: true);
            return;
        }
        int width = converted->w, height = converted->h;
        var rgb = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            new ReadOnlySpan<byte>((byte*)converted->pixels + y * converted->pitch, width * 3).CopyTo(rgb.AsSpan(y * width * 3));
        }
        SDL_DestroySurface(converted);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            PngWriter.Write(path, width, height, rgb);
            Report($"Screenshot saved to {path}", failed: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Report($"Screenshot failed: {e.Message}", failed: true);
        }
    }

    private void Report(string message, bool failed)
    {
        if (failed) Log.Warn(message);
        else Log.Info(message);
        _screenshotDone?.Invoke(message);
    }

    private static InvalidOperationException Failure(string what) => new($"{what}: {SDL_GetError()}");

    /// <summary>Tells the player about a failure when there may be no console to read.</summary>
    public static void ShowError(string title, string message) =>
        SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, title, message, null);

    public void Dispose()
    {
        Canvas.Dispose();
        SDL_DestroyRenderer(_renderer);
        SDL_DestroyWindow(_window);
        SDL_Quit();
    }
}

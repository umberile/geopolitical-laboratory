using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GeoLab.Engine.Core;
using Microsoft.Win32;
using SDL;
using static SDL.SDL3;

namespace GeoLab.Engine.Platform;

/// <summary>
/// Writes what the computer is like to the log: system, processor, memory, graphics and displays. No
/// names of people, computers or networks. Anything that cannot be found out is left out.
/// </summary>
internal static unsafe class SystemReport
{
    public static void Machine()
    {
        Try("System", () => $"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, program {RuntimeInformation.ProcessArchitecture}, {RuntimeInformation.FrameworkDescription}");
        Try("Processor", () => $"{(OperatingSystem.IsWindows() ? Processor() : "unknown model")}, {Environment.ProcessorCount} threads");
        Try("Memory", () => $"{SDL_GetSystemRAM():N0} MB");
        Try("Power", Power);
        if (OperatingSystem.IsWindows()) Try("Graphics", Graphics);
    }

    public static void Drawing(SDL_Renderer* renderer)
    {
        var properties = SDL_GetRendererProperties(renderer);
        int version = SDL_GetVersion();
        string name = SDL_GetRendererName(renderer) ?? "unknown";
        long texture = SDL_GetNumberProperty(properties, SDL_PROP_RENDERER_MAX_TEXTURE_SIZE_NUMBER, 0);
        long vsync = SDL_GetNumberProperty(properties, SDL_PROP_RENDERER_VSYNC_NUMBER, 0);
        Try("Drawing", () => $"SDL {version / 1_000_000}.{version / 1000 % 1000}.{version % 1000}, video {SDL_GetCurrentVideoDriver()}, renderer {name}, "
            + $"largest texture {texture}, waits for the display: {(vsync == 0 ? "no" : "yes")}");
        Try("Displays", Displays);
    }

    public static string Power()
    {
        int seconds, percent;
        var state = SDL_GetPowerInfo(&seconds, &percent);
        return state switch
        {
            SDL_PowerState.SDL_POWERSTATE_ON_BATTERY => $"on battery, {percent}%",
            SDL_PowerState.SDL_POWERSTATE_NO_BATTERY => "plugged in, no battery",
            SDL_PowerState.SDL_POWERSTATE_CHARGING or SDL_PowerState.SDL_POWERSTATE_CHARGED => $"plugged in, battery {percent}%",
            _ => "unknown",
        };
    }

    /// <summary>Sends SDL's own messages, such as graphics driver errors, to the log.</summary>
    public static void Listen() => SDL_SetLogOutputFunction(&Heard, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Heard(nint data, int category, SDL_LogPriority priority, byte* message)
    {
        try
        {
            Log.Warn($"SDL: {Marshal.PtrToStringUTF8((nint)message)}");
        }
        catch (Exception)
        {
            // Nothing may escape into native code.
        }
    }

    private static string Displays()
    {
        int count;
        var found = SDL_GetDisplays(&count);
        if (found == null) return "unknown";
        var texts = new List<string>();
        for (int i = 0; i < count; i++)
        {
            var mode = SDL_GetDesktopDisplayMode(found[i]);
            if (mode != null) texts.Add($"{mode->w}x{mode->h} at {mode->refresh_rate:F0} Hz, magnified {SDL_GetDisplayContentScale(found[i]) * 100:F0}%");
        }
        SDL_free(found);
        return string.Join("; ", texts);
    }

    [SupportedOSPlatform("windows")]
    private static string Processor()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown model";
    }

    /// <summary>Every graphics adapter with its driver. Laptops often have two.</summary>
    [SupportedOSPlatform("windows")]
    private static string Graphics()
    {
        using var all = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        var texts = new List<string>();
        foreach (string name in all?.GetSubKeyNames() ?? [])
        {
            if (!name.All(char.IsAsciiDigit)) continue; // The others are not adapters and may be closed to us.
            using var one = all!.OpenSubKey(name);
            if (one?.GetValue("DriverDesc") is string model) texts.Add($"{model}, driver {one.GetValue("DriverVersion")} of {one.GetValue("DriverDate")}");
        }
        return texts.Count == 0 ? "unknown" : string.Join("; ", texts);
    }

    private static void Try(string what, Func<string> find)
    {
        try
        {
            Log.Info($"{what}: {find()}");
        }
        catch (Exception e)
        {
            Log.Info($"{what}: could not be read ({e.Message})"); // A curious setup must never keep the game from starting.
        }
    }
}

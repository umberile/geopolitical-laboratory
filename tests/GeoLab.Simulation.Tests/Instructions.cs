using System.Reflection;
using System.Reflection.Emit;

namespace GeoLab.Simulation.Tests;

/// <summary>Reads compiled method bodies one instruction at a time.</summary>
internal static class Instructions
{
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    public static bool UseFloatingPoint(MethodBase method)
    {
        if (method.GetParameters().Any(p => ReproducibilityTests.IsFloating(p.ParameterType))) return true;
        if (method is MethodInfo info && ReproducibilityTests.IsFloating(info.ReturnType)) return true;
        if (method.GetMethodBody() is not { } body) return false;
        if (body.LocalVariables.Any(l => ReproducibilityTests.IsFloating(l.LocalType))) return true;

        byte[] il = body.GetILAsByteArray()!;
        for (int at = 0; at < il.Length;)
        {
            var code = il[at] == 0xFE ? Codes[(short)(0xFE00 | il[at + 1])] : Codes[il[at]];
            at += code.Size;
            // Every floating-point instruction, and no other, has "r4", "r8" or "r.un" in its name.
            if (code.Name!.Contains(".r4") || code.Name.Contains(".r8") || code.Name.Contains(".r.un")) return true;
            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
        }
        return false;
    }
}

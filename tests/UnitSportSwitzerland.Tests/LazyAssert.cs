global using Assert = UnitSport.Tests.LazyAssert;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace UnitSport.Tests;

/// <summary>xUnit's Assert, whose True and False build an interpolated message only when they fail. A simulation test
/// asserts at every step, and <c>Assert.True(ok, $"at {t:F1}: {Nearest(x, z)}")</c> of xUnit formats that text, and calls
/// Nearest, each time. Every test file gets it through the alias above: write Assert.True as ever. So a hole of the
/// message must not do anything the test needs.</summary>
public class LazyAssert : Xunit.Assert
{
    public static void True([DoesNotReturnIf(false)] bool condition,
        [InterpolatedStringHandlerArgument(nameof(condition))] ref WhenFalse message)
    {
        if (!condition) Xunit.Assert.True(condition, message.Text);
    }

    public static void False([DoesNotReturnIf(true)] bool condition,
        [InterpolatedStringHandlerArgument(nameof(condition))] ref WhenTrue message)
    {
        if (condition) Xunit.Assert.False(condition, message.Text);
    }

    [InterpolatedStringHandler]
    public ref struct WhenFalse
    {
        private Message _message;
        public WhenFalse(int literals, int holes, bool condition, out bool enabled) => _message = new Message(enabled = !condition);
        public void AppendLiteral(string s) => _message.Literal(s);
        public void AppendFormatted<T>(T value, int alignment = 0, string? format = null) => _message.Formatted(value, alignment, format);
        internal readonly string Text => _message.Text;
    }

    [InterpolatedStringHandler]
    public ref struct WhenTrue
    {
        private Message _message;
        public WhenTrue(int literals, int holes, bool condition, out bool enabled) => _message = new Message(enabled = condition);
        public void AppendLiteral(string s) => _message.Literal(s);
        public void AppendFormatted<T>(T value, int alignment = 0, string? format = null) => _message.Formatted(value, alignment, format);
        internal readonly string Text => _message.Text;
    }

    private struct Message(bool enabled)
    {
        private readonly StringBuilder? _text = enabled ? new StringBuilder() : null;
        public readonly void Literal(string s) => _text!.Append(s);
        public readonly void Formatted<T>(T value, int alignment, string? format)
        {
            string s = value is IFormattable f ? f.ToString(format, null) : value?.ToString() ?? "";
            _text!.Append(alignment < 0 ? s.PadRight(-alignment) : s.PadLeft(alignment));
        }
        public readonly string Text => _text?.ToString() ?? "";
    }
}

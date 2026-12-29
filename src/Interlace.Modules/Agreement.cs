// SPDX-License-Identifier: MPL-2.0

namespace Interlace.Modules;

public static class Agreement
{
    public static string Name(Language language) => language switch
    {
        Language.CSharp => "C#",
        Language.Cpp => "C++",
        Language.Rust => "Rust",
        _ => throw new ArgumentOutOfRangeException(nameof(language))
    };

    public static string? Disagreement(IReadOnlyList<(string Name, object Value)> values, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count < 2 || !double.IsFinite(tolerance) || tolerance < 0)
            throw new InvalidDataException("Provide at least two answers and a finite, nonnegative tolerance.");
        foreach (var item in values)
            if (item.Value is not (string or bool or double) || item.Value is double n && !double.IsFinite(n))
                throw new InvalidDataException("Expected text, a flag or a finite number.");

        // Two answers can each match the first one and still disagree with each other.
        List<string>? differences = null;
        for (int i = 0; i < values.Count; i++)
        for (int j = i + 1; j < values.Count; j++)
        {
            var a = values[i];
            var b = values[j];
            bool same = a.Value is double x && b.Value is double y
                ? Within(x, y, tolerance) : a.Value.Equals(b.Value);
            if (!same) (differences ??= []).Add($"{a.Name} vs {b.Name}");
        }
        if (differences is null) return null;
        string reason = values[0].Value is double ? "Outside tolerance" : "Different answers";
        return $"{reason} ({string.Join(", ", differences)}).";
    }

    private static bool Within(double x, double y, double tolerance)
    {
        double high = Math.Max(x, y), low = Math.Min(x, y);
        double span = high - low;
        if (span != tolerance) return span < tolerance;
        // Recover the sign of any rounding at the inclusive boundary.
        double larger = Math.Max(high, -low);
        double smaller = Math.Min(high, -low);
        return smaller <= span - larger;
    }
}

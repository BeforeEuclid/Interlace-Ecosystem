// SPDX-License-Identifier: MPL-2.0

using System.Text.Json;
using Interlace.Modules;

namespace Interlace.Cli;

internal static class Exploration
{
    internal static IReadOnlyList<VerificationCase> Expand(IReadOnlyList<VerificationCase> seeds, int budget)
    {
        if (budget is < 1 or > 512) throw new InvalidDataException("Choose a budget from 1 to 512.");
        if (seeds.Count > 2048) throw new InvalidDataException("Provide at most 2048 cases.");
        int limit = Math.Min(budget, 2048 - seeds.Count);
        if (limit == 0) return seeds;

        int remainingBytes = 256 * 1024;
        var result = seeds.ToList();
        var functions = new List<IEnumerable<VerificationCase>>();
        foreach (var group in Enumerable.Range(0, seeds.Count).GroupBy(i => seeds[i].Function.Name))
        {
            var seen = new HashSet<object[]>(new InputComparer());
            int[] indices = group.Where(i => seen.Add(seeds[i].Arguments)).ToArray();
            var parameters = seeds[indices[0]].Function.Parameters;
            double[][] columns = parameters.Select((p, column) => p.Type == ValueKind.Number
                ? indices.Select(i => (double)seeds[i].Arguments[column]).Distinct().Order().ToArray()
                : Array.Empty<double>()).ToArray();

            functions.Add(RoundRobin(indices.Select(i => Variants(i, columns, seen))));
        }
        result.AddRange(RoundRobin(functions).Take(limit));
        return result;

        IEnumerable<VerificationCase> Variants(int index, double[][] columns, HashSet<object[]> seen)
        {
            var seed = seeds[index];
            int[] sizes = seed.Arguments.Select(Size).ToArray();
            int originalSize = 32 + seed.Function.Name.Length + sizes.Sum();
            int minimumSize = originalSize - sizes.DefaultIfEmpty().Max();
            foreach (var (column, value, reason) in Changes(seed, columns))
            {
                if (remainingBytes < minimumSize) yield break;
                if (value is double number && !double.IsFinite(number)) continue;
                int size = originalSize - sizes[column] + Size(value) + reason.Length;
                if (size > remainingBytes) continue;

                var arguments = (object[])seed.Arguments.Clone();
                arguments[column] = value;
                if (!seen.Add(arguments)) continue;
                remainingBytes -= size;
                yield return new VerificationCase(seed.Function, arguments, null, index + 1, reason);
            }
        }
    }

    // Include JSON escapes, quotes and separators when budgeting the extra inputs.
    private static int Size(object value) => value switch
    {
        string text => JsonEncodedText.Encode(text).EncodedUtf8Bytes.Length + 3,
        bool => 6,
        _ => 25
    };

    private static IEnumerable<(int Column, object Value, string Reason)> Changes(VerificationCase seed, double[][] columns)
    {
        var args = seed.Arguments;
        var parameters = seed.Function.Parameters;
        for (int i = 0; i < args.Length; i++)
        {
            string name = parameters[i].Name;
            switch (args[i])
            {
                case double number:
                    for (int j = 0; j < args.Length; j++)
                        if (args[j] is double other && other != number)
                            yield return (i, other, $"{name} matches {parameters[j].Name}");

                    double[] values = columns[i];
                    if (values.Length < 2) break;
                    int position = Array.BinarySearch(values, number);
                    int left = Math.Min(position, values.Length - 2);
                    double low = values[left], high = values[left + 1];
                    double sum = low + high;
                    double midpoint = double.IsFinite(sum) ? sum / 2 : low / 2 + high / 2;
                    if (midpoint > low && midpoint < high)
                        yield return (i, midpoint, $"{name} between supplied inputs");
                    break;
                case bool flag:
                    yield return (i, !flag, $"{name} flipped");
                    break;
                case string:
                    yield return (i, "", $"{name} emptied");
                    yield return (i, "雪🦀", $"{name} uses Unicode");
                    break;
            }
        }

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is not double number) continue;
            string name = parameters[i].Name;
            yield return (i, Math.BitDecrement(number), $"{name} just below supplied input");
            yield return (i, Math.BitIncrement(number), $"{name} just above supplied input");
            yield return (i, 0.0, $"{name} at the positive sign boundary");
            yield return (i, -0.0, $"{name} at the negative sign boundary");
        }
    }

    // Share small budgets across functions, then across distinct seeds in each function.
    private static IEnumerable<VerificationCase> RoundRobin(IEnumerable<IEnumerable<VerificationCase>> sources)
    {
        var active = new Queue<IEnumerator<VerificationCase>>(sources.Select(source => source.GetEnumerator()));
        try
        {
            while (active.TryDequeue(out var next))
            {
                if (next.MoveNext())
                {
                    active.Enqueue(next);
                    yield return next.Current;
                }
                else next.Dispose();
            }
        }
        finally
        {
            foreach (var remaining in active) remaining.Dispose();
        }
    }

    // Ordinary double equality would merge both signs of zero.
    private sealed class InputComparer : IEqualityComparer<object[]>
    {
        public bool Equals(object[]? x, object[]? y)
        {
            if (x == y) return true;
            if (x is null || y is null || x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++)
            {
                if (x[i] is double a && y[i] is double b)
                {
                    if (BitConverter.DoubleToInt64Bits(a) != BitConverter.DoubleToInt64Bits(b)) return false;
                }
                else if (!x[i].Equals(y[i])) return false;
            }
            return true;
        }

        public int GetHashCode(object[] arguments)
        {
            var hash = new HashCode();
            foreach (var argument in arguments)
            {
                if (argument is double number) hash.Add(BitConverter.DoubleToInt64Bits(number));
                else hash.Add(argument);
            }
            return hash.ToHashCode();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ThreadPoolBench;

// The median of each measure over the runs of each variant, scenario and concurrency in a results file, in the order
// the variants first appear in it; the name=value columns, the socket engine's counters and the pool's state, follow the
// measures where any run carries them.
internal static class Summary {
    // columns of name=value pairs, each name summarized as a measure of its own
    private static readonly string[] pairColumnNames = ["engine", "pool"];

    private static readonly string[] columns = [
        "ops_s", "p50_us", "p99_us", "p999_us", "cpu_us_op", "user_us_op", "sys_us_op",
        "vcsw_op", "ivcsw_op", "runq_us_op", "tp_items_op", "lock_cont_op", "alloc_b_op", "neighbor_ops_s",
    ];

    public static int Print(string path) {
        var lines = File.ReadAllLines(path);
        var header = lines[0].Split('\t');
        var index = header.Select((name, i) => (name, i)).ToDictionary(p => p.name, p => p.i);
        var groups = lines.Skip(1)
            .Select(line => line.Split('\t'))
            .Where(fields => fields.Length == header.Length)
            .GroupBy(fields => (Label: fields[index["label"]], Scenario: fields[index["scenario"]], C: int.Parse(fields[index["c"]], CultureInfo.InvariantCulture)))
            .OrderBy(g => g.Key.Scenario, StringComparer.Ordinal)
            .ThenBy(g => g.Key.C);

        var pairColumns = pairColumnNames.Where(index.ContainsKey).Select(name => index[name]).ToArray();
        var pairKeys = pairColumns
            .SelectMany(i => groups.SelectMany(g => g).SelectMany(fields => Pairs(fields[i]).Keys).Distinct().Order(StringComparer.Ordinal).Select(key => (Index: i, Key: key)))
            .ToArray();

        // a file written before a column existed lacks it
        var present = columns.Where(index.ContainsKey).ToArray();
        string[] titles = ["label", "scenario", "c", "n", .. present, .. pairKeys.Select(p => p.Key)];
        var rows = new List<string[]> { titles };
        foreach (var group in groups) {
            var row = new List<string> { group.Key.Label, group.Key.Scenario, group.Key.C.ToString(CultureInfo.InvariantCulture), group.Count().ToString(CultureInfo.InvariantCulture) };
            foreach (var column in present) {
                var values = group.Select(fields => double.TryParse(fields[index[column]], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
                row.Add(Format(Median(values)));
            }
            foreach (var (i, key) in pairKeys) {
                var values = group.Select(fields => Pairs(fields[i]).GetValueOrDefault(key, double.NaN)).Where(v => !double.IsNaN(v)).ToArray();
                row.Add(values.Length == 0 ? "-" : Format(Median(values)));
            }
            rows.Add([.. row]);
        }

        var widths = Enumerable.Range(0, titles.Length).Select(i => rows.Max(r => r[i].Length)).ToArray();
        foreach (var row in rows) {
            Console.WriteLine(string.Join("  ", row.Select((cell, i) => i < 2 ? cell.PadRight(widths[i]) : cell.PadLeft(widths[i]))));
        }
        return 0;
    }

    // a name=value column's pairs; none for "none"
    private static Dictionary<string, double> Pairs(string column) {
        return column == "none"
            ? []
            : column.Split(',').Select(pair => pair.Split('=')).ToDictionary(kv => kv[0], kv => double.Parse(kv[1], CultureInfo.InvariantCulture));
    }

    private static double Median(double[] values) {
        Array.Sort(values);
        var mid = values.Length / 2;
        return values.Length % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }

    private static string Format(double value) {
        if (double.IsNaN(value)) {
            return "nan";
        }
        var magnitude = Math.Abs(value);
        var decimals = magnitude >= 1000 ? 0 : magnitude >= 10 ? 1 : magnitude >= 0.1 ? 2 : 4;
        return value.ToString("F" + decimals, CultureInfo.InvariantCulture);
    }
}

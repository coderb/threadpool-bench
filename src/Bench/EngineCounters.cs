using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;

namespace ThreadPoolBench;

// The diagnostic counters a rebuilt System.Net.Sockets may carry in its socket engine: static long fields named
// s_diag<Name>, read by reflection. An official build has none, and the set is then empty.
internal sealed class EngineCounters {
    private const string prefix = "s_diag";

    private static readonly FieldInfo[] fields =
        typeof(Socket).Assembly.GetType("System.Net.Sockets.SocketAsyncEngine")?
            .GetFields(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.Name.StartsWith(prefix, System.StringComparison.Ordinal) && f.FieldType == typeof(long))
            .OrderBy(f => f.Name, System.StringComparer.Ordinal)
            .ToArray() ?? [];

    private readonly long[] values;

    private EngineCounters(long[] values) {
        this.values = values;
    }

    public static EngineCounters Capture() {
        return new EngineCounters(fields.Select(f => (long)f.GetValue(null)).ToArray());
    }

    // each counter's change per operation, as name=value pairs joined by commas, such as "events=1.00,wakes=0.62";
    // "none" when the build carries no counters
    public static string PerOperation(EngineCounters before, EngineCounters after, double ops) {
        if (fields.Length == 0) {
            return "none";
        }
        return string.Join(',', fields.Select((f, i) => char.ToLowerInvariant(f.Name[prefix.Length]) + f.Name[(prefix.Length + 1)..] + "=" +
            ((after.values[i] - before.values[i]) / ops).ToString("F3", CultureInfo.InvariantCulture)));
    }
}

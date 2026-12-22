using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

// Stops the pool trace TPTRACE_STOP_MS after start, and writes it to TPTRACE_DIR when the process exits.
internal class StartupHook {
    public static void Initialize() {
        var dir = Environment.GetEnvironmentVariable("TPTRACE_DIR");
        var type = typeof(object).Assembly.GetType("System.Threading.PoolTrace");
        var stop = type.GetMethod("Stop", BindingFlags.NonPublic | BindingFlags.Static);
        var dump = type.GetMethod("Dump", BindingFlags.NonPublic | BindingFlags.Static);
        var ms = int.Parse(Environment.GetEnvironmentVariable("TPTRACE_STOP_MS") ?? "10500");
        new Thread(() => { Thread.Sleep(ms); stop.Invoke(null, null); }) { IsBackground = true }.Start();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => {
            stop.Invoke(null, null);
            var events = (long[])dump.Invoke(null, null);
            var args = string.Join('_', Environment.GetCommandLineArgs()[1..]).Replace('/', '-');
            using var file = File.Create(Path.Combine(dir, args + "." + Environment.ProcessId + ".trace"));
            file.Write(MemoryMarshal.AsBytes<long>(events));
        };
    }
}

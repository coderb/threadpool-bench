using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ThreadPoolBench.Server;

// The HTTP/1.1 server the client's network scenarios call: every request gets the same small JSON body, after
// busy-waiting the microseconds its d query parameter names, if any. The wait spins rather than sleeps, which is
// accurate where timers are not, and costs this process's CPU rather than the client's.
internal static class Program {
    private static void Main(string[] args) {
        var port = args.Length > 0 ? int.Parse(args[0]) : 5180;
        var body = Encoding.UTF8.GetBytes("{\"id\":184467,\"name\":\"sample item\",\"price\":12.5,\"tags\":[\"alpha\",\"beta\",\"gamma\"],\"active\":true}");

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        var app = builder.Build();
        app.Run(context => {
            if (context.Request.Query.TryGetValue("d", out var delay)) {
                var until = Stopwatch.GetTimestamp() + long.Parse(delay[0], CultureInfo.InvariantCulture) * Stopwatch.Frequency / 1_000_000;
                while (Stopwatch.GetTimestamp() < until) {
                    Thread.SpinWait(20);
                }
            }
            context.Response.ContentType = "application/json";
            context.Response.ContentLength = body.Length;
            return context.Response.Body.WriteAsync(body).AsTask();
        });
        app.Run();
    }
}

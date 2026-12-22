using System;
using System.Globalization;

namespace ThreadPoolBench;

// The command line, as name=value arguments.
internal sealed class Options {
    public string Scenario { get; private set; } = "http";

    public string Label { get; private set; } = "";

    public int Concurrency { get; private set; } = 16;

    public TimeSpan Warmup { get; private set; } = TimeSpan.FromSeconds(5);

    public TimeSpan Measure { get; private set; } = TimeSpan.FromSeconds(10);

    public Uri Url { get; private set; } = new("http://127.0.0.1:5180/");

    // microseconds the server waits before it answers
    public int DelayUs { get; private set; }

    // plain threads competing for the CPUs alongside the scenario (Burner); 0 for none
    public int BurnThreads { get; private set; }

    // the processor count the process should see, when the runner limits it to fewer CPUs than the machine has; 0
    // when it does not
    public int Cpus { get; private set; }

    // the scenario as rows name it
    public string ScenarioName {
        get {
            var name = this.Scenario;
            if (this.DelayUs > 0) {
                name += "-d" + this.DelayUs.ToString(CultureInfo.InvariantCulture);
            }
            if (this.Cpus > 0) {
                name += "-p" + this.Cpus.ToString(CultureInfo.InvariantCulture);
            }
            if (this.BurnThreads > 0) {
                name += "-n" + this.BurnThreads.ToString(CultureInfo.InvariantCulture);
            }
            return name;
        }
    }

    public const string Usage =
        "usage: tpbench [scenario=http] [c=16] [warmup=5] [measure=10] [url=http://127.0.0.1:5180/] [delay=<us>] [cpus=<n>] [burn=<threads>] [label=<name>]\n" +
        "       tpbench header\n" +
        "       tpbench summarize <results.tsv>";

    public static Options Parse(string[] args) {
        var options = new Options();
        foreach (var arg in args) {
            var eq = arg.IndexOf('=');
            if (eq <= 0) {
                throw new ArgumentException("not name=value: " + arg);
            }
            var value = arg[(eq + 1)..];
            switch (arg[..eq]) {
                case "scenario":
                    options.Scenario = value;
                    break;
                case "label":
                    options.Label = value;
                    break;
                case "c":
                    options.Concurrency = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "warmup":
                    options.Warmup = TimeSpan.FromSeconds(double.Parse(value, CultureInfo.InvariantCulture));
                    break;
                case "measure":
                    options.Measure = TimeSpan.FromSeconds(double.Parse(value, CultureInfo.InvariantCulture));
                    break;
                case "delay":
                    options.DelayUs = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "burn":
                    options.BurnThreads = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "cpus":
                    options.Cpus = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "url":
                    options.Url = new Uri(value);
                    break;
                default:
                    throw new ArgumentException("unknown argument: " + arg);
            }
        }
        return options;
    }
}

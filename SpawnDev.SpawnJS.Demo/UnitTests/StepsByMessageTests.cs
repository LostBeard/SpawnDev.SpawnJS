using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary>
    /// <see cref="SpawnJSRuntime.StepsByMessage"/>: .NET's queued work goes on by messages instead of page timers. A test page is never hidden, so the 4 ms that a browser puts between timers which follow each other stand for
    /// the second it puts there in a hidden page (Seven measured that one, 2027-01-01: .NET nearly stopped in Safari and Firefox).
    /// </summary>
    public static class StepsByMessageTests
    {
        static SpawnJSRuntime JS => SpawnJSRuntime.Instance;
        const int Steps = 200;

        static async Task<double> ChainAsync()
        {
            var clock = Stopwatch.StartNew(); int sum = 0;
            // a promise in between, as with everything that reads or writes: without it .NET does the whole chain in one step
            for (int i = 0; i < Steps; i++) { await JS.CallVoidAsync("Promise.resolve"); sum += await Task.Run(() => i); }
            if (sum != Steps * (Steps - 1) / 2) throw new Exception($"{Steps} steps made {sum}");
            return clock.Elapsed.TotalMilliseconds;
        }

        public static async Task Run(Func<string, Func<Task>, Task> test)
        {
            await test("StepsByMessage is on, and Task.Run behind a promise waits for no timer", async () =>
            {
                if (!JS.StepsByMessage) throw new Exception("off in a browser");
                try
                {
                    await ChainAsync(); double with = await ChainAsync();
                    JS.StepsByMessage = false; if (JS.StepsByMessage) throw new Exception("cannot be switched off");
                    double without = await ChainAsync();
                    Console.WriteLine($"[StepsByMessage] {Steps} steps: {with:F0} ms by message, {without:F0} ms by timer");
                    if (with * 2 > without) throw new Exception($"{Steps} steps: {with:F0} ms by message, {without:F0} ms by timer");
                }
                finally { JS.StepsByMessage = true; }
            });
            await test("StepsByMessage: many at once, switched while they wait", async () =>
            {
                try
                {
                    var many = Enumerable.Range(0, 300).Select(i => Task.Run(async () => { if (i % 50 == 0) JS.StepsByMessage = i % 100 == 0; await Task.Yield(); await Task.Run(() => { }); return i; })).ToArray();
                    if (!(await Task.WhenAll(many).WaitAsync(TimeSpan.FromSeconds(20))).SequenceEqual(Enumerable.Range(0, 300))) throw new Exception("other results");
                }
                finally { JS.StepsByMessage = true; }
            });
            await test("StepsByMessage: delays last, a stopped timer does not fire, an exception arrives", async () =>
            {
                var clock = Stopwatch.StartNew(); await Task.Delay(120); if (clock.ElapsedMilliseconds < 110) throw new Exception($"Task.Delay(120) took {clock.ElapsedMilliseconds} ms");
                int once = 0, never = 0; using var now = new Timer(_ => once++, null, 0, Timeout.Infinite); using var stopped = new Timer(_ => never++, null, 0, Timeout.Infinite); stopped.Change(Timeout.Infinite, Timeout.Infinite);
                await Task.Delay(60); if (once != 1 || never != 0) throw new Exception($"the timer fired {once} times, the stopped one {never}");
                try { await Task.Run(() => throw new InvalidOperationException("thrown in a step")); throw new Exception("no exception"); } catch (InvalidOperationException) { }
            });
        }
    }
}

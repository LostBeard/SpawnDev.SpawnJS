using Microsoft.Playwright;
using System.Diagnostics;
using System.Text.RegularExpressions;

// SpawnJS test harness.
//
//   dotnet run --project SpawnJS.TestRunner                      run everything
//   dotnet run --project SpawnJS.TestRunner -- JSToNet           run tests whose name contains "JSToNet"
//   dotnet run --project SpawnJS.TestRunner -- --headed          watch it in a real browser window
//   dotnet run --project SpawnJS.TestRunner -- --url http://...  use an already running dev server
//   dotnet run --project SpawnJS.TestRunner -- --bench [filter]   run the interop benchmark instead
//   dotnet run --project SpawnJS.TestRunner -- --twin             two runtimes in one page (TwinTests)
//   dotnet run --project SpawnJS.TestRunner -- --nocodecs         the suite with every POCO by reflection, not generated codecs
//   dotnet run --project SpawnJS.TestRunner -- --trimmed          the suite against a Release PUBLISH of the demo (trimmed)
//   dotnet run --project SpawnJS.TestRunner -- --bench <case> --profile   CPU profile of the run, self time by function
//   dotnet run --project SpawnJS.TestRunner -- --persistent       a normal (temporary) profile, OPFS on disk and not in memory; and with SharedArrayBuffer
//   dotnet run --project SpawnJS.TestRunner -- --blazor           PUBLISHED SpawnDev.SpawnJS.Blazor.Demo: ElementReference.As<T>()
//
// Exit code is the number of failed tests, so it is usable as a gate.

var filter = "";
var headed = false;
var externalUrl = "";
var verbose = false;
var bench = false;
var twin = false;
var profile = false;
var noCodecs = false;
var blazor = false;
var trimmed = false;
var persistent = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--headed": headed = true; break;
        case "--verbose": verbose = true; break;
        case "--bench": bench = true; break;
        case "--twin": twin = true; break;
        case "--persistent": persistent = true; break;
        case "--profile": profile = true; break;
        case "--nocodecs": noCodecs = true; break;
        case "--blazor": blazor = true; break;
        case "--trimmed": trimmed = true; break;
        case "--url": externalUrl = ++i < args.Length ? args[i] : ""; break;
        case "--filter": filter = ++i < args.Length ? args[i] : ""; break;
        case "-h":
        case "--help":
            Console.WriteLine("usage: [filter] [--filter <text>] [--headed] [--verbose] [--url <url>] [--bench] [--twin] [--profile] [--nocodecs] [--blazor] [--trimmed] [--persistent]");
            return 0;
        default:
            if (!args[i].StartsWith("-")) filter = args[i];
            break;
    }
}

// The app under test is SpawnDev.SpawnJS.Demo: it runs the suite on startup and writes the
// TEST:/RESULTS: lines this harness parses. (It used to be WasmBrowserDemo, which still targets the
// SpawnJS 1.0 API through TestsShared and no longer compiles.)
var repoRoot = FindRepoRoot();
// --blazor: the Blazor host layer, which the live suite (a non-Blazor app) cannot reach
if (blazor) return await RunBlazorAsync(repoRoot, headed);
var demoProject = Path.Combine(repoRoot, "SpawnDev.SpawnJS.Demo", "SpawnDev.SpawnJS.Demo.csproj");
if (!File.Exists(demoProject))
{
    Console.Error.WriteLine($"Could not find SpawnDev.SpawnJS.Demo.csproj (looked in {demoProject})");
    return 1;
}

Process? server = null;
StaticFolderServer? staticServer = null;
string? publishDir = null;
var url = externalUrl;
try
{
    // --trimmed: the library is trim safe only if the suite passes against what an app ships, a Release publish
    // (the WebAssembly SDK trims on publish); a dev server run never trims
    if (string.IsNullOrEmpty(url) && trimmed)
    {
        publishDir = Path.Combine(Path.GetTempPath(), $"spawnjs-trimmed-{Environment.ProcessId}");
        Console.WriteLine($"publishing {Path.GetFileNameWithoutExtension(demoProject)} (Release, trimmed) to {publishDir}...");
        var publish = Process.Start(new ProcessStartInfo("dotnet", $"publish \"{demoProject}\" -c Release -o \"{publishDir}\"") { UseShellExecute = false })!;
        await publish.WaitForExitAsync();
        if (publish.ExitCode != 0) { Console.Error.WriteLine($"publish exited {publish.ExitCode}"); return 1; }
        staticServer = new StaticFolderServer(Path.Combine(publishDir, "wwwroot"));
        url = staticServer.Url;
    }
    if (string.IsNullOrEmpty(url))
    {
        (server, url) = await StartServerAsync(demoProject);
        if (string.IsNullOrEmpty(url))
        {
            Console.Error.WriteLine("Dev server did not report an app url");
            return 1;
        }
    }
    // Always ask for the suite with ?tests=[filter], even when the filter is empty. The demo app the
    // suite lives in is also TJ's scratch host, and whatever sits at the top of its Program.cs may
    // return before reaching the tests. The parameter makes the suite unconditional instead of
    // dependent on that. The app runs everything when the value is empty.
    // --bench runs the interop benchmark (?bench=) instead of the suite; same TEST:/RESULTS: contract
    var target = $"{url.TrimEnd('/')}/?{(bench ? "bench" : "tests")}={Uri.EscapeDataString(filter)}";
    // --twin boots two runtimes of the app into one page and runs TwinTests in each
    if (twin) target = $"{url.TrimEnd('/')}/twin.html";
    // --nocodecs: the same suite with the generated POCO codecs switched off - both must pass
    if (noCodecs) target += (target.Contains('?') ? "&" : "?") + "nocodecs";
    return await RunAsync(target, headed, verbose, profile, persistent);
}
finally
{
    staticServer?.Dispose();
    if (publishDir != null)
    {
        try { Directory.Delete(publishDir, true); } catch { }
    }
    if (server != null && !server.HasExited)
    {
        try { server.Kill(entireProcessTree: true); } catch { }
    }
}

// --blazor: publishes SpawnDev.SpawnJS.Blazor.Demo in Release (trimmed, the way it ships) and checks the
// SpawnDev.SpawnJS.Blazor surface a real Blazor app uses. Its Home page turns a @ref ElementReference into an
// HTMLDivElement with ElementReference.As<T>() and sets its text. That threw a NullReferenceException in every
// published app until 3.0.1 and nothing covered it: the live suite is not a Blazor app, and a dev-server run
// is not what ships. The published files are served by request interception, so no port or server is needed.
static async Task<int> RunBlazorAsync(string repoRoot, bool headed)
{
    var project = Path.Combine(repoRoot, "SpawnDev.SpawnJS.Blazor.Demo", "SpawnDev.SpawnJS.Blazor.Demo.csproj");
    var outDir = Path.Combine(Path.GetTempPath(), $"spawnjs-blazor-demo-{Environment.ProcessId}");
    Console.WriteLine($"publishing {Path.GetFileNameWithoutExtension(project)} (Release) to {outDir}...");
    var publish = Process.Start(new ProcessStartInfo("dotnet", $"publish \"{project}\" -c Release -o \"{outDir}\"") { UseShellExecute = false })!;
    await publish.WaitForExitAsync();
    if (publish.ExitCode != 0) { Console.WriteLine($"FAIL  publish exited {publish.ExitCode}"); return 1; }
    var wwwroot = Path.Combine(outDir, "wwwroot");
    try
    {
        const string origin = "http://spawnjs-blazor.test";
        var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".html"] = "text/html", [".js"] = "text/javascript", [".mjs"] = "text/javascript", [".css"] = "text/css",
            [".json"] = "application/json", [".wasm"] = "application/wasm", [".ico"] = "image/x-icon", [".png"] = "image/png",
        };
        using var playwright = await Playwright.CreateAsync();
        // a fake camera for the page's MediaDevices.GetUserMedia(true, false) check; the test origin is plain http,
        // which has no navigator.mediaDevices unless it is treated as secure
        await using var browser = await LaunchAsync(playwright, headed, new[]
        {
            "--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream",
            $"--unsafely-treat-insecure-origin-as-secure={origin}",
        });
        var page = await browser.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, msg) => { if (msg.Type == "error") errors.Add(msg.Text); };
        page.PageError += (_, err) => errors.Add(err);
        await page.RouteAsync(origin + "/**", async route =>
        {
            var path = Uri.UnescapeDataString(new Uri(route.Request.Url).AbsolutePath).TrimStart('/');
            var file = Path.Combine(wwwroot, path.Replace('/', Path.DirectorySeparatorChar));
            if (path.Length == 0 || !File.Exists(file)) file = Path.Combine(wwwroot, "index.html"); // SPA fallback
            await route.FulfillAsync(new() { Status = 200, BodyBytes = await File.ReadAllBytesAsync(file), ContentType = types.GetValueOrDefault(Path.GetExtension(file), "application/octet-stream") });
        });
        Console.WriteLine($"running {origin}/");
        await page.GotoAsync(origin + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
        // the page sets "Hello world!" on its <div @ref> through As<HTMLDivElement>() in OnAfterRender
        var passed = true;
        try { await page.GetByText("Hello world!", new() { Exact = true }).WaitForAsync(new() { Timeout = 60000 }); }
        catch (TimeoutException) { passed = false; }
        // the page writes the outcome of MediaDevices.GetUserMedia(true, false) into #user-media. In a trimmed app it
        // once sent an anonymous { video, audio } object whose properties the trimmer removed, so the browser got {}
        // and rejected it ("At least one of audio and video must be requested").
        var userMedia = page.Locator("#user-media");
        var userMediaText = "";
        try
        {
            await page.WaitForFunctionAsync("() => document.getElementById('user-media')?.textContent?.length > 0", null, new() { Timeout = 60000 });
            userMediaText = await userMedia.TextContentAsync() ?? "";
        }
        catch (TimeoutException) { userMediaText = "(never written)"; }
        var userMediaPassed = userMediaText == "getUserMedia video tracks: 1";
        var errorUiVisible = await page.Locator("#blazor-error-ui").IsVisibleAsync();
        foreach (var e in errors) Console.WriteLine($"  [error] {e}");
        Console.WriteLine();
        Console.WriteLine($"  {(passed ? "PASS" : "FAIL")}  ElementReference.As<HTMLDivElement>() in a published Blazor app");
        Console.WriteLine($"  {(userMediaPassed ? "PASS" : "FAIL")}  MediaDevices.GetUserMedia(true, false) in a published Blazor app: {userMediaText}");
        if (passed && userMediaPassed && !errorUiVisible && errors.Count == 0) return 0;
        Console.WriteLine($"  FAIL  published Blazor app (error UI: {errorUiVisible}, errors: {errors.Count})");
        return 1;
    }
    finally
    {
        try { Directory.Delete(outDir, true); } catch { }
    }
}

// walks up from the assembly location to the folder holding the solution
static string FindRepoRoot()
{
    var dir = AppContext.BaseDirectory;
    while (!string.IsNullOrEmpty(dir))
    {
        if (Directory.GetFiles(dir, "*.slnx").Length > 0 || Directory.GetFiles(dir, "*.sln").Length > 0) return dir;
        dir = Path.GetDirectoryName(dir) ?? "";
    }
    return Directory.GetCurrentDirectory();
}

static async Task<(Process?, string)> StartServerAsync(string demoProject)
{
    Console.WriteLine($"building and starting {Path.GetFileNameWithoutExtension(demoProject)}...");
    var psi = new ProcessStartInfo("dotnet", $"run -c Release --project \"{demoProject}\"")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    var process = Process.Start(psi);
    if (process == null) return (null, "");

    var urlFound = new TaskCompletionSource<string>();
    // "App url:" is what a SpawnJS console-style host prints; "Now listening on:" is what the
    // WebAssembly SDK dev server prints. Accept either so the harness works with both hosts.
    var appUrl = new Regex(@"(?:App url|Now listening on):\s*(http://\S+)", RegexOptions.IgnoreCase);
    var output = new List<string>();
    void Keep(string? line)
    {
        if (line == null) return;
        lock (output) output.Add(line);
    }
    process.OutputDataReceived += (_, e) =>
    {
        Keep(e.Data);
        if (e.Data == null) return;
        var match = appUrl.Match(e.Data);
        if (match.Success) urlFound.TrySetResult(match.Groups[1].Value.TrimEnd('/'));
    };
    process.ErrorDataReceived += (_, e) => Keep(e.Data);
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();

    // a failed build ends the process: report it now, with its errors, instead of waiting for a url that cannot come
    var completed = await Task.WhenAny(urlFound.Task, process.WaitForExitAsync(), Task.Delay(TimeSpan.FromMinutes(3)));
    if (completed != urlFound.Task)
    {
        Console.Error.WriteLine(process.HasExited ? $"dotnet run exited with {process.ExitCode} before it served the demo:" : "no app url after 3 minutes; last output:");
        lock (output)
        {
            var errors = output.Where(l => l.Contains(": error ")).Distinct().ToList();
            foreach (var line in errors.Count > 0 ? errors : output.TakeLast(20)) Console.Error.WriteLine("  " + line);
        }
    }
    return (process, completed == urlFound.Task ? urlFound.Task.Result : "");
}

static async Task<int> RunAsync(string url, bool headed, bool verbose, bool profile, bool persistent)
{
    if (!persistent) return await RunInAsync(url, headed, verbose, profile, "");
    var profileDir = Directory.CreateTempSubdirectory("spawnjs-tests-").FullName;
    try { return await RunInAsync(url, headed, verbose, profile, profileDir); }
    finally
    {
        // Chrome lets go of its files a moment after it closed
        for (var tries = 0; Directory.Exists(profileDir); tries++)
        {
            try { Directory.Delete(profileDir, true); }
            catch when (tries < 20) { await Task.Delay(250); }
            catch (Exception ex) { Console.Error.WriteLine($"could not delete {profileDir}: {ex.Message}"); break; }
        }
    }
}

// profileDir "": Playwright's default page, off the record: its OPFS lives in memory. Otherwise a normal profile in that directory.
static async Task<int> RunInAsync(string url, bool headed, bool verbose, bool profile, string profileDir)
{
    using var playwright = await Playwright.CreateAsync();
    await using var context = profileDir == "" ? null
        : await playwright.Chromium.LaunchPersistentContextAsync(profileDir, new BrowserTypeLaunchPersistentContextOptions
        {
            Headless = !headed, Channel = "chrome",
            Args = new[] { "--enable-features=SharedArrayBuffer" }, // the demo page is not cross-origin isolated
        });
    await using var browser = context == null ? await LaunchAsync(playwright, headed) : null;
    var page = context != null ? await context.NewPageAsync() : await browser!.NewPageAsync();
    // A CDP virtual authenticator, so the WebAuthn cases run real create() / get() ceremonies without a person:
    // a platform (internal) CTAP2 device with resident keys and user verification that always passes.
    var webAuthn = await page.Context.NewCDPSessionAsync(page);
    await webAuthn.SendAsync("WebAuthn.enable");
    await webAuthn.SendAsync("WebAuthn.addVirtualAuthenticator", new Dictionary<string, object>
    {
        ["options"] = new Dictionary<string, object>
        {
            ["protocol"] = "ctap2",
            ["transport"] = "internal",
            ["hasResidentKey"] = true,
            ["hasUserVerification"] = true,
            ["isUserVerified"] = true,
            ["automaticPresenceSimulation"] = true,
        },
    });
    await page.AddInitScriptAsync("self.__virtualAuthenticator = true");     // the test asks for it
    // --profile: Chrome's sampling CPU profiler over CDP for the whole run. Interpreted .Net runs inside wasm
    // functions, so the split between those and the named Javascript functions is the first thing it shows.
    ICDPSession? cdp = null;
    if (profile)
    {
        cdp = await page.Context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Profiler.enable");
        await cdp.SendAsync("Profiler.setSamplingInterval", new Dictionary<string, object> { ["interval"] = 50 });
        await cdp.SendAsync("Profiler.start");
    }

    var finished = new TaskCompletionSource<string>();
    var results = new List<string>();
    page.Console += (_, msg) =>
    {
        var text = msg.Text;
        if (text.StartsWith("TEST: "))
        {
            results.Add(text.Substring(6));
        }
        else if (text.StartsWith("RESULTS: "))
        {
            finished.TrySetResult(text.Substring(9));
        }
        else if (verbose || msg.Type == "error")
        {
            Console.WriteLine($"  [{msg.Type}] {text}");
        }
    };
    page.PageError += (_, err) => Console.WriteLine($"  [pageerror] {err}");
    // a console "Failed to load resource" line does not say WHICH resource
    page.Response += (_, response) => { if (verbose && response.Status >= 400) Console.WriteLine($"  [http {response.Status}] {response.Url}"); };

    Console.WriteLine($"running {url}");
    // Navigate only until the document is parsed - NOT network-idle. A test that holds a long-lived
    // connection (a SharedWorker, an open stream) never lets the network go idle, so a network-idle wait
    // would time out here even though the suite runs fine. The real completion signal is the page's own
    // "RESULTS:" console line, awaited via finished.Task below.
    await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
    var completed = await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromMinutes(5)));

    Console.WriteLine();
    var failed = 0;
    foreach (var line in results)
    {
        // Name|Result|DurationMs|Detail
        var parts = line.Split('|', 4);
        if (parts.Length < 3) { Console.WriteLine(line); continue; }
        var mark = parts[1] switch { "Success" => "PASS", "Skipped" => "SKIP", _ => "FAIL" };
        if (mark == "FAIL") failed++;
        Console.WriteLine($"  {mark}  {parts[0]} ({parts[2]}ms)");
        if (parts.Length > 3 && !string.IsNullOrWhiteSpace(parts[3])) Console.WriteLine($"        {parts[3]}");
    }
    if (cdp != null) PrintProfile(await cdp.SendAsync("Profiler.stop"));
    Console.WriteLine();
    if (completed != finished.Task)
    {
        Console.WriteLine("TIMED OUT - the suite never reported a summary");
        return Math.Max(1, failed);
    }
    Console.WriteLine(finished.Task.Result);
    return failed;
}

// Self time by function, heaviest first. A wasm function is reported by its name when the module carries a name
// section and by its index otherwise; all wasm is also totalled, since that is where interpreted .Net runs.
static void PrintProfile(System.Text.Json.JsonElement? result)
{
    if (result == null) return;
    var profileJson = result.Value.GetProperty("profile");
    var nodes = profileJson.GetProperty("nodes").EnumerateArray().ToList();
    var samples = profileJson.GetProperty("samples").EnumerateArray().Select(s => s.GetInt32()).ToList();
    var byId = nodes.ToDictionary(n => n.GetProperty("id").GetInt32());
    var self = new Dictionary<string, int>();
    var wasm = 0;
    foreach (var id in samples)
    {
        var frame = byId[id].GetProperty("callFrame");
        var fn = frame.GetProperty("functionName").GetString();
        var scriptUrl = frame.GetProperty("url").GetString() ?? "";
        var isWasm = scriptUrl.StartsWith("wasm://") || scriptUrl.EndsWith(".wasm");
        if (isWasm) wasm++;
        var key = $"{(string.IsNullOrEmpty(fn) ? "(anonymous)" : fn)}  [{(isWasm ? "wasm" : Path.GetFileName(scriptUrl.Split('?')[0]))}]";
        self[key] = self.GetValueOrDefault(key) + 1;
    }
    var total = samples.Count;
    Console.WriteLine();
    Console.WriteLine($"PROFILE: {total} samples, wasm {100.0 * wasm / total:F1}%");
    foreach (var (key, count) in self.OrderByDescending(kv => kv.Value).Take(40))
        Console.WriteLine($"  {100.0 * count / total,5:F1}%  {key}");
}

static async Task<IBrowser> LaunchAsync(IPlaywright playwright, bool headed, IEnumerable<string>? args = null)
{
    var options = new BrowserTypeLaunchOptions { Headless = !headed, Args = args };
    try
    {
        // prefer installed Chrome - the bundled chromium build often lags the package version
        return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = !headed, Channel = "chrome", Args = args });
    }
    catch
    {
        return await playwright.Chromium.LaunchAsync(options);
    }
}

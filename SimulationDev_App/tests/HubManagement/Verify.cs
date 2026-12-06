#:property PublishAot=false
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;

// External browser smoke test. Only the browser profile is temporary.
var page = args.FirstOrDefault() ?? new Uri(@"F:\AgentHub_ViewPlatform\index.html").AbsoluteUri;
var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    "Microsoft/Edge/Application/msedge.exe");
var profile = Directory.CreateTempSubdirectory("hub-management-test-");
var start = new ProcessStartInfo(edge) { UseShellExecute = false, CreateNoWindow = true };
foreach (var arg in new[] { "--headless=new", "--disable-extensions", "--disable-sync", "--no-first-run",
    "--remote-debugging-port=0", "--user-data-dir=" + profile.FullName, "about:blank" }) start.ArgumentList.Add(arg);
using var browser = Process.Start(start)!;
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
var stop = deadline.Token;
using var socket = new ClientWebSocket();
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
int requestId = 0;
try
{
    var portFile = Path.Combine(profile.FullName, "DevToolsActivePort");
    while (!File.Exists(portFile)) await Task.Delay(100, stop);
    string port = (await File.ReadAllLinesAsync(portFile, stop))[0];
    using var tabs = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/list", stop));
    var tab = tabs.RootElement.EnumerateArray().First(t => t.GetProperty("type").GetString() == "page");
    await socket.ConnectAsync(new Uri(tab.GetProperty("webSocketDebuggerUrl").GetString()!), stop);
    await Command("Page.addScriptToEvaluateOnNewDocument", new { source =
        "window.testErrors=[]; addEventListener('error',event=>window.testErrors.push(event.message));" });
    await Command("Page.navigate", new { url = page });
    await Until("Office navigation", "document.readyState === 'complete' && document.querySelector('#office-tab')?.getAttribute('aria-pressed') === 'true'");
    await Eval("document.querySelector('#management-tab').click()");
    await Until("Management navigation", "!document.querySelector('#management-view').hidden && document.querySelector('#office-view').hidden");
    await Until("assignment chart and token totals", "document.querySelector('#workload-table tbody tr') && document.querySelector('#token-total').textContent.trim().length > 0");
    var script = await File.ReadAllTextAsync(Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string
        ?? Path.GetDirectoryName(Path.GetFullPath("tests/HubManagement/Verify.cs"))!, "Check.js"), stop);
    var first = await Eval(script);
    Console.WriteLine(first.GetString());
    var stamp = await Eval("window.officeSnapshot.updated");
    await Until("a newer watcher snapshot and refreshed management DOM",
        $"window.officeSnapshot.updated !== {JsonSerializer.Serialize(stamp.GetString())} && !window.initialManagementCard.isConnected");
    Console.WriteLine((await Eval(script)).GetString());
    Console.WriteLine("PASS  Office to Management, rendered charts and live refresh at " + page);
}
finally
{
    if (!browser.HasExited) browser.Kill(true);
    await browser.WaitForExitAsync();
    try { profile.Delete(true); } catch (IOException) { }
}

async Task Until(string label, string predicate)
{
    var timer = Stopwatch.StartNew();
    while (timer.Elapsed.TotalSeconds < 30)
    {
        if ((await Eval("Boolean(" + predicate + ")")).ValueKind == JsonValueKind.True) return;
        await Task.Delay(250, stop);
    }
    var diagnostic = await Eval("JSON.stringify({page:location.href,title:document.title,errors:window.testErrors,stamp:window.officeSnapshot?.updated,metrics:document.querySelector('#metrics')?.textContent})");
    throw new InvalidOperationException("Timed out waiting for " + label + ". " + diagnostic.GetString());
}

async Task<JsonElement> Eval(string expression)
{
    var response = await Command("Runtime.evaluate", new { expression, returnByValue = true });
    if (response.TryGetProperty("exceptionDetails", out var details)) throw new Exception(details.ToString());
    return response.GetProperty("result").TryGetProperty("value", out var value) ? value : default;
}

async Task<JsonElement> Command(string method, object parameters)
{
    int id = ++requestId;
    byte[] request = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
    await socket.SendAsync(request.AsMemory(), WebSocketMessageType.Text, true, stop);
    byte[] buffer = new byte[16384];
    while (true)
    {
        using var message = new MemoryStream();
        ValueWebSocketReceiveResult part;
        do
        {
            part = await socket.ReceiveAsync(buffer.AsMemory(), stop);
            if (part.MessageType == WebSocketMessageType.Close) throw new IOException("Browser closed");
            message.Write(buffer, 0, part.Count);
        } while (!part.EndOfMessage);
        using var document = JsonDocument.Parse(message.ToArray());
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var received) || received.GetInt32() != id) continue;
        if (root.TryGetProperty("error", out var error)) throw new IOException(error.ToString());
        return root.GetProperty("result").Clone();
    }
}

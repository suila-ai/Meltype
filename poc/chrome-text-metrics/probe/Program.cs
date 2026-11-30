// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

// Chrome の AXMode (chrome://accessibility のフラグ) を DevTools のプロトコルで読み、UI Automation の問い合わせを 1 つずつ出す検証用のツール。
//   modes <port>                         chrome://accessibility のフラグと、つながっている UIA のクライアント
//   query <pid> <automationId> <propId>... Chrome の窓から AutomationId の要素を探し、プロパティを順に問い合わせる
//                                        (探すときに AutomationId を問い合わせるので、web・ext はこれだけでオンになる)
//   focus <ime|keyboard>                 このブランチの FocusInspector で、前面の窓のフォーカスを調べ、入力欄の文字とキャレットの位置を読む
//   run <port> <urlPart> <js> <seconds>  ページで js を実行して待つ。終わったか・タブが落ちたか・時間切れかを出す
//   front pid:<pid> | hwnd:<hex>         窓を前面に出す (前に前面だった窓を was で出す)
//   close <port>                         Chrome を終了する
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Meltype.Composition;
using Meltype.Diagnostics;

var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
switch (args[0])
{
    case "modes": Console.WriteLine(await Modes(int.Parse(args[1]))); break;
    case "query": Query(int.Parse(args[1]), args[2], args[3..].Select(int.Parse).ToArray()); break;
    case "focus": Focus(args[1]); break;
    case "run": Console.WriteLine(await Run(await PageWs(int.Parse(args[1]), args[2]), args[3], int.Parse(args[4]))); break;
    case "front": Front(args[1]); break;
    case "close": await Send(await BrowserWs(int.Parse(args[1])), "Browser.close", new { }); break;
}

async Task<string> BrowserWs(int port) =>
    JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/version")).RootElement.GetProperty("webSocketDebuggerUrl").GetString()!;

async Task<string> PageWs(int port, string urlPart)
{
    var list = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/list")).RootElement;
    foreach (var target in list.EnumerateArray())
    {
        if (target.GetProperty("type").GetString() == "page" && target.GetProperty("url").GetString()!.Contains(urlPart)) return target.GetProperty("webSocketDebuggerUrl").GetString()!;
    }
    throw new InvalidOperationException($"ページがありません: {urlPart}");
}

// timeoutMs は応答を待つ上限。Modes で chrome://accessibility を読むときは、UIA のクライアントの一覧が出るまで最大 4 秒待つ
async Task<JsonElement> Send(string ws, string method, object parameters, int timeoutMs = 8000)
{
    using var socket = new ClientWebSocket();
    using var cancel = new CancellationTokenSource(timeoutMs);
    await socket.ConnectAsync(new Uri(ws), cancel.Token);
    await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { id = 1, method, @params = parameters })), WebSocketMessageType.Text, true, cancel.Token);
    while (true)
    {
        var message = await Receive(socket, cancel.Token);
        if (message.TryGetProperty("id", out var id) && id.GetInt32() == 1) return message;
    }
}

static async Task<JsonElement> Receive(ClientWebSocket socket, CancellationToken token)
{
    var buffer = new byte[1 << 20];
    using var stream = new MemoryStream();
    WebSocketReceiveResult result;
    do
    {
        result = await socket.ReceiveAsync(buffer, token);
        // Chrome が終了した・タブが閉じた
        if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException("接続が閉じた");
        stream.Write(buffer, 0, result.Count);
    } while (!result.EndOfMessage);
    return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
}

async Task<string> Eval(string ws, string js)
{
    var response = await Send(ws, "Runtime.evaluate", new { expression = js, awaitPromise = true, returnByValue = true });
    // ページが入れ替わった (Execution context was destroyed)・閉じたときは、result の代わりに error が返る
    if (response.TryGetProperty("error", out var error)) return $"error: {error}";
    var result = response.GetProperty("result");
    return result.GetProperty("result").TryGetProperty("value", out var value) ? value.ToString() : result.ToString();
}

async Task<string> Modes(int port)
{
    // 読むためのタブは開いたままにして、2 回目からは読み直す (タブを閉じると、前面の窓が別のアプリに移ることがあった)
    string ws;
    try
    {
        ws = await PageWs(port, "chrome://accessibility");
        await Eval(ws, "location.reload(); 1");
    }
    catch (InvalidOperationException)
    {
        await Send(await BrowserWs(port), "Target.createTarget", new { url = "chrome://accessibility", background = true });
        await Task.Delay(500);
        ws = await PageWs(port, "chrome://accessibility");
    }
    await Task.Delay(500);
    // チェックボックスの id: native (Native accessibility API support)・web (Web accessibility)・text (Text metrics)・extendedProperties。
    // (locked) は、UIA のクライアントなど Chrome の外からオンにされたもの
    const string read = """
        new Promise(resolve => { const start = Date.now(); (function poll() {
          const clients = document.querySelectorAll('#uia_clients_list li');
          if (clients.length || Date.now() - start > 4000) {
            const flag = id => { const e = document.getElementById(id); return e ? (e.checked ? 1 : 0) + (e.disabled ? '(locked)' : '') : '?'; };
            resolve(`native=${flag('native')} web=${flag('web')} text=${flag('text')} ext=${flag('extendedProperties')} | UIA clients=[${[...clients].map(c => c.textContent).join(', ')}]`);
          } else setTimeout(poll, 100); })(); })
        """;
    // 読み込み直している途中に読むと、ページが入れ替わって失敗するので、読めるまで何回かやり直す
    var modes = await Eval(ws, read);
    for (var i = 0; i < 4 && !modes.StartsWith("native=", StringComparison.Ordinal); i++)
    {
        await Task.Delay(500);
        modes = await Eval(ws, read);
    }
    return modes;
}

// js を実行して待つ。レンダラーが落ちたら Inspector.targetCrashed が届く
async Task<string> Run(string ws, string js, int seconds)
{
    using var socket = new ClientWebSocket();
    using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
    await socket.ConnectAsync(new Uri(ws), CancellationToken.None);
    await socket.SendAsync(Encoding.UTF8.GetBytes("""{"id":1,"method":"Inspector.enable"}"""), WebSocketMessageType.Text, true, CancellationToken.None);
    var eval = JsonSerializer.Serialize(new { id = 2, method = "Runtime.evaluate", @params = new { expression = js, awaitPromise = true, returnByValue = true } });
    await socket.SendAsync(Encoding.UTF8.GetBytes(eval), WebSocketMessageType.Text, true, CancellationToken.None);
    try
    {
        while (true)
        {
            var message = await Receive(socket, cancel.Token);
            if (message.TryGetProperty("method", out var method) && method.GetString() == "Inspector.targetCrashed") return "CRASHED (タブが落ちた)";
            if (message.TryGetProperty("id", out var id) && id.GetInt32() == 2) return $"completed ({message.GetProperty("result")})";
        }
    }
    catch (OperationCanceledException) { return $"timeout ({seconds} 秒で終わらない)"; }
    catch (WebSocketException ex) { return $"socket closed ({ex.Message})"; }
}

static void Focus(string mode)
{
    // ime は Meltype IME のときの調べ方 (InspectsTextInput が false)、keyboard は Meltype キーボードのときの調べ方
    using var inspector = new FocusInspector { InspectsTextInput = () => mode != "ime" };
    inspector.Invalidate();
    var deadline = Environment.TickCount64 + 5000;
    while (!inspector.Resolved && Environment.TickCount64 < deadline) Thread.Sleep(20);
    var info = inspector.Current;
    Console.WriteLine($"focus ({mode}): IsTextInput={info.IsTextInput} IsPassword={info.IsPassword} Name=\"{info.Name}\" ClassName=\"{info.ClassName}\" ({(inspector.Resolved ? info.Description : "調べ終わらない")})");
    // Meltype IME のモードでも、設定が変わったときなどに Meltype キーボードが読む入力欄の文字と、入力モードの表示が使うキャレットの位置
    var (before, _, _) = inspector.ReadField(2000);
    var caret = inspector.CaretBounds(2000);
    Console.WriteLine($"ReadField: {(before is null ? "null" : $"\"{before}\"")}  CaretBounds: {(caret is { } bounds ? bounds.ToString() : "null")}");
    // Log はファイルに書かない設定のまま (SetFileOutput を呼ばない) なので、メモリにだけ残る
    foreach (var line in Log.Snapshot()) Console.WriteLine($"log: {line}");
}

static void Query(int browserPid, string automationId, int[] properties)
{
    var thread = new Thread(() =>
    {
        var automation = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("E22AD333-B25F-460C-83D0-0581107395C9"), true)!)!;
        var window = TopWindow(browserPid);
        if (window == IntPtr.Zero)
        {
            Console.WriteLine("Chrome の窓がありません");
            return;
        }
        Marshal.ThrowExceptionForHR(automation.ElementFromHandle(window, out var root));
        Marshal.ThrowExceptionForHR(automation.CreatePropertyCondition(30011 /* AutomationId */, automationId, out var condition));
        IUIAutomationElement? element = null;
        // ページを読み込んだ直後は、まだ要素が無いことがある
        for (var i = 0; i < 20 && element is null; i++)
        {
            root!.FindFirst(4 /* TreeScope_Descendants */, condition!, out element);
            if (element is null) Thread.Sleep(250);
        }
        if (element is null)
        {
            Console.WriteLine($"要素がありません: {automationId}");
            return;
        }
        foreach (var property in properties)
        {
            var hr = element.GetCurrentPropertyValue(property, out var value);
            Console.WriteLine($"property {property}: hr=0x{hr:X} value={(value is double[] numbers ? string.Join(",", numbers) : value)}");
        }
    });
    thread.SetApartmentState(ApartmentState.MTA);
    thread.Start();
    thread.Join();
}

static void Front(string target)
{
    var window = target.StartsWith("pid:", StringComparison.Ordinal) ? TopWindow(int.Parse(target[4..])) : new IntPtr(Convert.ToInt64(target[5..], 16));
    var foreground = GetForegroundWindow();
    // 前面の窓のスレッドに入力をつなぐと、SetForegroundWindow で前面に出せる
    var foregroundThread = GetWindowThreadProcessId(foreground, out _);
    var current = GetCurrentThreadId();
    AttachThreadInput(current, foregroundThread, true);
    var ok = SetForegroundWindow(window);
    BringWindowToTop(window);
    AttachThreadInput(current, foregroundThread, false);
    Console.WriteLine($"front 0x{window:X} ok={ok} (was 0x{foreground:X})");
}

static IntPtr TopWindow(int pid)
{
    var found = IntPtr.Zero;
    EnumWindows((window, _) =>
    {
        GetWindowThreadProcessId(window, out var owner);
        var className = new StringBuilder(256);
        GetClassName(window, className, className.Capacity);
        if (owner != pid || !IsWindowVisible(window) || className.ToString() != "Chrome_WidgetWin_1" || GetWindowTextLength(window) == 0) return true;
        found = window;
        return false;
    }, IntPtr.Zero);
    return found;
}

[DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
[DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
[DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr window);
[DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
[DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
[DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
[DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

internal delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

// UI Automation の COM の関数表 (使うものより前の関数は、順番を合わせるためだけに並べる)
[ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomation
{
    [PreserveSig] int CompareElements();
    [PreserveSig] int CompareRuntimeIds();
    [PreserveSig] int GetRootElement();
    [PreserveSig] int ElementFromHandle(IntPtr window, out IUIAutomationElement? element);
    [PreserveSig] int ElementFromPoint();
    [PreserveSig] int GetFocusedElement();
    [PreserveSig] int GetRootElementBuildCache();
    [PreserveSig] int ElementFromHandleBuildCache();
    [PreserveSig] int ElementFromPointBuildCache();
    [PreserveSig] int GetFocusedElementBuildCache();
    [PreserveSig] int CreateTreeWalker();
    [PreserveSig] int get_ControlViewWalker();
    [PreserveSig] int get_ContentViewWalker();
    [PreserveSig] int get_RawViewWalker();
    [PreserveSig] int get_RawViewCondition();
    [PreserveSig] int get_ControlViewCondition();
    [PreserveSig] int get_ContentViewCondition();
    [PreserveSig] int CreateCacheRequest();
    [PreserveSig] int CreateTrueCondition();
    [PreserveSig] int CreateFalseCondition();
    [PreserveSig] int CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value, out IUIAutomationCondition? condition);
}

[ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationCondition { }

[ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationElement
{
    [PreserveSig] int SetFocus();
    [PreserveSig] int GetRuntimeId();
    [PreserveSig] int FindFirst(int scope, IUIAutomationCondition condition, out IUIAutomationElement? element);
    [PreserveSig] int FindAll();
    [PreserveSig] int FindFirstBuildCache();
    [PreserveSig] int FindAllBuildCache();
    [PreserveSig] int BuildUpdatedCache();
    [PreserveSig] int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
}

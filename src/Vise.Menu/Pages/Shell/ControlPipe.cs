using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ViseMenu.Framework;

namespace ViseMenu.Pages.Shell;

// Local named pipe for Stream Deck style tools. The pipe thread only moves text; commands run on the tick.
internal sealed partial class ShellArea
{
    private const int MaxRequestBytes = 4096;
    internal string PipeName { get; set; } = "VISE-Menu-Control";
    private readonly ConcurrentQueue<(string Line, TaskCompletionSource<string> Reply)> _requests = new();
    private Thread? _pipeThread;
    private CancellationTokenSource? _pipeStop;
    private volatile string _pipeError = "";

    private void SyncPipe()
    {
        if (_pipeEnabled && _pipeThread == null)
        {
            _pipeError = "";
            var stop = _pipeStop = new();
            string name = PipeName;
            _pipeThread = new(() => Serve(name, stop.Token)) { IsBackground = true, Name = "vise-menu-pipe" };
            _pipeThread.Start();
        }
        else if (!_pipeEnabled && _pipeThread != null) StopPipe();
        while (_requests.TryDequeue(out var request)) request.Reply.TrySetResult(Handle(request.Line));
    }

    private void StopPipe()
    {
        if (_pipeThread == null) return;
        _pipeStop!.Cancel();
        if (_pipeThread.Join(2000)) _pipeStop.Dispose();
        else Context.Log("The control pipe thread did not stop in time.", Vise.LogLevel.Warn);
        _pipeThread = null;
        _requests.Clear();
    }

    private void Serve(string name, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.WaitForConnectionAsync(stop).GetAwaiter().GetResult();
                var line = new List<byte>();
                var buffer = new byte[512];
                while (true)
                {
                    // A silent client is dropped so that it cannot hold the only instance.
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    idle.CancelAfter(10_000);
                    int read = pipe.ReadAsync(buffer, idle.Token).AsTask().GetAwaiter().GetResult();
                    if (read == 0) break;
                    foreach (byte b in buffer.AsSpan(0, read))
                    {
                        if (b != '\n')
                        {
                            line.Add(b);
                            if (line.Count > MaxRequestBytes) throw new IOException("request_too_large");
                            continue;
                        }
                        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                        _requests.Enqueue((Encoding.UTF8.GetString([.. line]), reply));
                        line.Clear();
                        string text = reply.Task.Wait(2000, stop) ? reply.Task.Result : Error("timeout");
                        pipe.WriteAsync(Encoding.UTF8.GetBytes(text + "\n"), idle.Token).AsTask().GetAwaiter().GetResult();
                    }
                }
            }
            catch (OperationCanceledException) { }
            // An exception that leaves this thread ends the game process.
            catch (Exception ex)
            {
                if (ex.Message != "request_too_large") _pipeError = "Local Control Pipe error: " + ex.Message;
                stop.WaitHandle.WaitOne(1000);
            }
        }
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string Error(string error, string cmd = "", string row = "") => Json(w =>
    {
        w.WriteBoolean("ok", false);
        if (cmd.Length > 0) w.WriteString("cmd", cmd);
        w.WriteString("error", error);
        if (row.Length > 0) w.WriteString("row_id", row);
    });

    private static string KindName(RowKind kind) => kind switch
    {
        RowKind.Action => "action",
        RowKind.Submenu => "submenu",
        RowKind.Toggle => "toggle",
        RowKind.Slider => "float_slider",
        RowKind.Choice => "choice",
        RowKind.Text => "text_input",
        _ => "unknown",
    };

    private void WriteRow(Utf8JsonWriter w, string id, string page, Row row)
    {
        w.WriteString("id", id);
        w.WriteString("page", page);
        w.WriteString("label", row.Label);
        w.WriteString("kind", KindName(row.Kind));
        w.WriteBoolean("bindable", Bindable(row.Kind));
        if (row.Kind == RowKind.Toggle) w.WriteBoolean("value", row.Value!() == "ON");
        else if (row.Kind == RowKind.Slider) w.WriteString("value", row.Value!());
        else if (row.Kind == RowKind.Choice) w.WriteString("choice_label", row.Value!());
        if (row.Target != null) w.WriteString("target_menu", row.Target);
        if (_bindings.FirstOrDefault(b => b.Row == id) is { } binding) w.WriteString("hotkey", binding.Chord);
    }

    private string Handle(string line)
    {
        JsonElement request;
        try
        {
            using var document = JsonDocument.Parse(line, new() { MaxDepth = 16 });
            request = document.RootElement.Clone();
        }
        catch (JsonException) { return Error(line.Trim().Length == 0 ? "empty_request" : "malformed_json"); }
        if (request.ValueKind != JsonValueKind.Object) return Error("malformed_json");

        string Text(string name) => request.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()! : "";
        string cmd = Text("cmd").ToLowerInvariant(), id = Text("row_id");
        switch (cmd)
        {
            case "ping":
                return Json(w =>
                {
                    Head(w);
                    w.WriteString("plugin", "vise-menu");
                });
            case "status":
                return Status(id);
            case "list_binds":
                return Json(w =>
                {
                    w.WriteBoolean("ok", true);
                    w.WriteString("cmd", cmd);
                    w.WriteBoolean("enabled", _bindingsEnabled);
                    w.WriteStartArray("binds");
                    foreach (var b in _bindings)
                    {
                        w.WriteStartObject();
                        w.WriteString("row_id", b.Row);
                        w.WriteString("key", b.Chord);
                        w.WriteString("when", Conditions[b.Condition]);
                        w.WriteString("label", b.Label);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                });
            case "list_rows":
                return ListRows(request, Text("page"));
            case "invoke" or "toggle":
                if (_capture != null) return Error("busy_key_capture", cmd, id);
                bool? wanted = request.TryGetProperty("value", out var v) &&
                    v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
                if (cmd == "toggle" && id.Length == 0) return ToggleMenu(wanted);
                if (id.Length == 0) return Error("missing_row_id", cmd);
                return cmd == "invoke" ? Invoke(id) : Toggle(id, wanted);
            case "":
                return Error("missing_cmd");
            default:
                return Error("unknown_command");
        }

        void Head(Utf8JsonWriter w)
        {
            w.WriteBoolean("ok", true);
            w.WriteString("cmd", cmd);
            w.WriteNumber("protocol_version", 1);
        }
    }

    private string Status(string id)
    {
        Row? queried = null;
        if (id.Length > 0 && (queried = _menu.FindRow(id)) == null) return Error("not_found", "status", id);
        var ped = _menu.Player();
        return Json(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("cmd", "status");
            w.WriteNumber("protocol_version", 1);
            w.WriteString("pipe", "\\\\.\\pipe\\" + PipeName);
            w.WriteBoolean("pipe_enabled", _pipeEnabled);
            w.WriteBoolean("menu_open", _menu.Open);
            w.WriteString("current_page", _menu.CurrentPage);
            w.WriteBoolean("natives_ready", ped.IsValid);
            w.WriteBoolean("binds_enabled", _bindingsEnabled);
            w.WriteNumber("bind_count", _bindings.Count);
            w.WriteBoolean("god_mode", IsOn("self/god_mode"));
            w.WriteBoolean("never_wanted", _menu.Settings.NeverWanted);
            w.WriteNumber("wanted_level",
                ped.IsValid ? Math.Clamp(Context.Call(Data.Natives.GET_PLAYER_WANTED_LEVEL, ped).Int32, 0, 6) : 0);
            w.WriteBoolean("in_vehicle", ped.IsValid && _menu.Entities.Vehicle(ped).IsValid);
            w.WriteBoolean("noclip", IsOn("self/noclip"));
            w.WriteBoolean("freecam", IsOn("camera/freecam"));
            if (queried == null) return;
            w.WriteStartObject("row");
            WriteRow(w, id, id[..id.LastIndexOf('/')], queried);
            w.WriteEndObject();
        });
    }

    private string ListRows(JsonElement request, string page)
    {
        int Number(string name, int fallback) => request.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? Math.Clamp(n, 0, 100_000) : fallback;
        int limit = Math.Min(Number("limit", 200), 1000), offset = Number("offset", 0);
        bool bindableOnly = request.TryGetProperty("bindable_only", out var only) && only.ValueKind == JsonValueKind.True;
        bool walk = page == "all", single = page.Length > 0 && !walk;
        if (single && !_menu.HasPage(page)) return Error("page_not_found", "list_rows");
        var pages = single ? [page] : new List<string>
        {
            "main", "self", "wanted", "vehicle", "weapon", "teleport", "camera", "world", "misc",
            "luau_scripts", "extensions", "settings", "settings_key_bindings",
        };
        var rows = new List<(string Id, string Page, Row Row)>();
        var seen = pages.ToHashSet();
        for (int i = 0; i < pages.Count; i++)
        {
            if (_menu.Build(pages[i]) is not { } built) continue;
            foreach (var (id, row) in Menu.Identified(built))
            {
                if (walk && row.Target != null && pages.Count < 200 && seen.Add(row.Target)) pages.Add(row.Target);
                if (!bindableOnly || Bindable(row.Kind)) rows.Add((id, pages[i], row));
            }
        }
        return Json(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("cmd", "list_rows");
            w.WriteNumber("total", rows.Count);
            w.WriteNumber("offset", offset);
            w.WriteBoolean("truncated", rows.Count > offset + limit);
            w.WriteStartArray("rows");
            foreach (var (id, on, row) in rows.Skip(offset).Take(limit))
            {
                w.WriteStartObject();
                WriteRow(w, id, on, row);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        });
    }

    private string Invoke(string id)
    {
        if (_menu.FindRow(id) is not { } found) return Error("not_found", "invoke", id);
        if (!Bindable(found.Kind)) return Error("not_bindable", "invoke", id);
        var row = RunRow(id)!;
        if (!found.Confirm) _menu.Toast(row.Kind is RowKind.Toggle or RowKind.Choice ? $"{row.Label}: {row.Value!()}" : row.Label);
        return Json(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("cmd", "invoke");
            w.WriteString("row_id", id);
            w.WriteString("kind", KindName(row.Kind));
            w.WriteString("label", row.Label);
            if (row.Kind == RowKind.Toggle) w.WriteBoolean("value", row.Value!() == "ON");
            if (row.Kind == RowKind.Choice) w.WriteString("choice_label", row.Value!());
        });
    }

    private string Toggle(string id, bool? wanted)
    {
        if (_menu.FindRow(id) is not { } row) return Error("not_found", "toggle", id);
        if (row.Kind != RowKind.Toggle) return Error("not_a_toggle", "toggle", id);
        bool before = row.Value!() == "ON", changed = wanted != before;
        if (changed) row = RunRow(id)!;
        bool value = row.Value!() == "ON";
        if (value != before) _menu.Toast($"{row.Label}: {(value ? "ON" : "OFF")}");
        return Json(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("cmd", "toggle");
            w.WriteString("row_id", id);
            w.WriteString("label", row.Label);
            w.WriteBoolean("value", value);
            w.WriteBoolean("changed", value != before);
        });
    }

    private string ToggleMenu(bool? wanted)
    {
        bool before = _menu.Open;
        if ((wanted ?? !before) != before) _menu.Key(new(_menu.Settings.ToggleVk), false);
        return Json(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("cmd", "toggle");
            w.WriteBoolean("menu_open", _menu.Open);
            w.WriteBoolean("changed", _menu.Open != before);
        });
    }
}

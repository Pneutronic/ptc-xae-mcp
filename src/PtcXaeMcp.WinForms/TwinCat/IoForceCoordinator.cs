using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Forces on I/O channels for a guided I/O check, owned by the host (one instance for MCP tools and window).
/// <para>
/// A client proposes a channel list (<see cref="Request"/>); only a human opens the release window for exactly this list
/// and target (<see cref="Approve"/>, no MCP binding, independent of the confirm mode). Inside it <see cref="Set"/> forces
/// one channel after proving again what the channel is, writes the journal BEFORE the force and reads the force back in the
/// XAE and over ADS. A force ends by <see cref="Release"/>, by its hold time, with the window, by the operator's stop or
/// with the host. Every release is read back; one that fails stays listed and blocks new forces.
/// </para>
/// Lock order: <c>_ioGate</c> (every force and release in the XAE) before <c>_gate</c> (state). No event is raised and no
/// COM call is made under <c>_gate</c>.
/// </summary>
internal sealed class IoForceCoordinator : IDisposable
{
    public const int MaxChannels = 200;
    public const int DefaultHoldSeconds = 30;
    public const int MaxHoldSeconds = 60;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RequestTtl = TimeSpan.FromMinutes(10);
    public const int DefaultWaitSeconds = 60;
    public const int MaxWaitSeconds = 120;
    private const int AnswerPollMs = 200;

    private const int TickMs = 250;
    private static readonly TimeSpan ReleaseRetry = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReadBackFor = TimeSpan.FromSeconds(1);
    private const int MaxScanChannels = 3000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ITwinCatSession _session;
    private readonly IoForceJournal _journal;
    private readonly Func<DateTime> _clock;
    private readonly Action<int> _sleep;
    private readonly object _ioGate = new();
    private readonly object _gate = new();
    private readonly List<IoForceEntry> _active = [];
    private readonly System.Threading.Timer? _timer;
    private IoForceRequest? _pending;
    private IoForceRequest? _window;
    private (string Id, IoForceRequestState State)? _answered;
    private string? _journalError;
    private DateTime _nextRetryUtc;
    private long _epoch;
    private bool _disposed;

    /// <summary>A request waits for a human; the window opens its popup. Without a subscriber nothing can be released.</summary>
    public event Action<IoForceRequest>? RequestRaised;

    /// <summary>Any state change, raised on whatever thread caused it.</summary>
    public event Action? StateChanged;

    /// <summary>One line per action, for the host log and the window.</summary>
    public event Action<string>? Audited;

    public IoForceCoordinator(ITwinCatSession session, IoForceJournal journal, bool enableTimers,
        Func<DateTime>? clock = null, Action<int>? sleep = null)
    {
        _session = session;
        _journal = journal;
        _clock = clock ?? (() => DateTime.UtcNow);
        _sleep = sleep ?? Thread.Sleep;
        _active.AddRange(journal.Load(out _journalError).Select(e => e with { Leftover = true }));
        if (enableTimers) _timer = new System.Threading.Timer(_ => TimerTick(), null, TickMs, Timeout.Infinite);
    }

    // ---- state for the window and the gate ----

    public IReadOnlyList<IoForceEntry> ActiveSnapshot() { lock (_gate) return _active.ToArray(); }

    public IoForceRequest? PendingRequest { get { lock (_gate) return LivePending(); } }

    public IoForceRequest? OpenWindow { get { lock (_gate) return LiveWindow(); } }

    /// <summary>Why the journal of the last run cannot be trusted, or null.</summary>
    public string? JournalError { get { lock (_gate) return _journalError; } }

    /// <summary>Why a tool that changes the project or the target must wait: a force of this run is active and its release needs the XAE.</summary>
    public string? BlocksOtherWork()
    {
        lock (_gate)
            return _active.Any(e => !e.Leftover)
                ? "[Error] An I/O force is active, and releasing it needs the XAE. Release it first (twincat_io_force_release), then repeat this call."
                : null;
    }

    // ---- request ----

    /// <summary>Checks every channel and raises the request. Sets nothing.</summary>
    public string Request(IReadOnlyList<IoForceRequestItem>? items, string? purpose, int maxOutputs)
    {
        if (items is null || items.Count == 0) return "[Error] channels is required: at least one channel path.";
        if (items.Count > MaxChannels) return $"[Error] At most {MaxChannels} channels per request (got {items.Count}).";
        if (string.IsNullOrWhiteSpace(purpose)) return "[Error] purpose is required: the human who releases the list reads it.";
        if (maxOutputs < 1) return "[Error] maxOutputs must be at least 1.";
        if (RequestRaised is null) return "[Error] No host window is open, so nobody can release a force. Forcing needs the ptc-xae-mcp window.";
        if (items.GroupBy(i => (i.Path ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"[Error] '{twice.Key}' is listed twice.";
        if (Blocked() is { } blocked) return blocked;

        string? target = _session.ProjectTargetNetId();
        if (string.IsNullOrWhiteSpace(target)) return "[Error] The target system of the open project is unknown; nothing can be forced.";

        string mapping = _session.GetMappingInfo();
        var boxes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var channels = new List<IoForceChannel>();
        var refused = new List<string>();
        foreach (var item in items)
        {
            var (channel, why, _) = Check(item, mapping, boxes);
            if (channel is null) refused.Add($"  {item.Path}: {why}");
            else channels.Add(channel);
        }
        if (refused.Count > 0)
            return $"[Error] {refused.Count} of {items.Count} channel(s) cannot be forced; no request was raised:\n" + string.Join("\n", refused);

        DateTime now = _clock();
        var request = new IoForceRequest(Guid.NewGuid().ToString("N")[..8], purpose.Trim(), target, maxOutputs, channels,
            IoForceRequestState.Pending, now, now + RequestTtl);
        lock (_gate) _pending = request;
        Audit($"request {request.Id}: {request.OutputCount} output(s), {request.InputCount} input(s) on {target}, max. {maxOutputs} output(s) at once; {request.Purpose}");
        StateChanged?.Invoke();
        RequestRaised?.Invoke(request);
        return Json(new
        {
            requestId = request.Id,
            status = "pending",
            target,
            outputs = request.OutputCount,
            inputs = request.InputCount,
            maxOutputs,
            channels = channels.Select(c => new { c.Path, box = c.Article, direction = Direction(c.IsOutput), c.LinkedTo, c.InterlockGroup }),
            next = "A human releases the list in the ptc-xae-mcp window. twincat_io_force_list with waitSeconds waits for the answer.",
        });
    }

    /// <summary>
    /// The human's answer to a request: approved, denied, expired, superseded (a newer request replaced it), ended (the window
    /// it opened is over) or pending.
    /// </summary>
    public string AnswerOf(string requestId)
    {
        lock (_gate)
        {
            if (LiveWindow()?.Id == requestId) return "approved";
            if (_pending?.Id == requestId) return LivePending() is null ? "expired" : "pending";
            if (_answered is not { } last || last.Id != requestId) return "superseded";
            return last.State == IoForceRequestState.Approved ? "ended" : last.State.ToString().ToLowerInvariant();
        }
    }

    /// <summary>Waits until a human answered the request. Runs without the dispatcher lock, so other calls go on.</summary>
    public string WaitForAnswer(string requestId, int waitSeconds, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        string answer;
        while ((answer = AnswerOf(requestId)) == "pending" && clock.Elapsed.TotalSeconds < waitSeconds && !cancellationToken.IsCancellationRequested)
            _sleep(AnswerPollMs);
        return answer;
    }

    /// <summary>The answer to a request just raised, put into the JSON that <see cref="Request"/> returned.</summary>
    public string WithAnswer(string requestJson, int waitSeconds, CancellationToken cancellationToken)
    {
        if (waitSeconds <= 0 || requestJson.StartsWith("[Error]", StringComparison.Ordinal)) return requestJson;
        var json = System.Text.Json.Nodes.JsonNode.Parse(requestJson)!;
        string answer = WaitForAnswer((string)json["requestId"]!, waitSeconds, cancellationToken);
        if (answer == "pending") return requestJson;
        json["status"] = answer;
        json["next"] = answer == "approved"
            ? "The list is released: call twincat_io_force_set."
            : "Nothing can be forced. Ask the human before you send a new request.";
        if (OpenWindow is { } window && answer == "approved") json["remainingSeconds"] = Seconds(window.ExpiresUtc - _clock());
        return json.ToJsonString(JsonOpts);
    }

    // ---- host-only: the human's answers (no MCP binding) ----

    /// <summary>HOST-ONLY: opens the window for exactly the list the human saw.</summary>
    public bool Approve(string requestId)
    {
        lock (_gate)
        {
            if (LivePending() is not { } p || p.Id != requestId || HasUnreleased()) return false;
            // A force of the previous window would lose its list: it has to be released first.
            if (_active.Count > 0) return false;
            _window = p with { State = IoForceRequestState.Approved, ExpiresUtc = _clock() + Window };
            _pending = null;
            _answered = (requestId, IoForceRequestState.Approved);
            _epoch++;
        }
        Audit($"request {requestId} released by the operator for {Window.TotalMinutes:0} min");
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>HOST-ONLY.</summary>
    public bool Deny(string requestId)
    {
        lock (_gate)
        {
            if (_pending?.Id != requestId) return false;
            _pending = null;
            _answered = (requestId, IoForceRequestState.Denied);
        }
        Audit($"request {requestId} denied by the operator");
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>HOST-ONLY: the open window ends <see cref="Window"/> from now.</summary>
    public bool Extend()
    {
        lock (_gate)
        {
            if (LiveWindow() is not { } w) return false;
            _window = w with { ExpiresUtc = _clock() + Window };
        }
        Audit("window extended by the operator");
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>HOST-ONLY: the operator checked the leftovers of an earlier run in the XAE; forget them.</summary>
    public bool AcknowledgeLeftovers()
    {
        lock (_ioGate)
        {
            lock (_gate)
            {
                if (_journalError is null && !_active.Any(e => e.Leftover)) return false;
                var keep = _active.Where(e => !e.Leftover).ToArray();
                try { _journal.Save(keep); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
                _active.RemoveAll(e => e.Leftover);
                _journalError = null;
            }
        }
        Audit("leftover forces of an earlier run marked as checked by the operator");
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>The operator's stop and the host's shutdown: closes the window and releases everything.</summary>
    public string Lock(string reason)
    {
        CloseWindow(reason);
        return Release(null);
    }

    // ---- set ----

    public string Set(string? path, string? value, int? holdSeconds)
    {
        string wanted = (value ?? string.Empty).Trim().ToLowerInvariant() switch { "1" or "true" => "1", "0" or "false" => "0", _ => string.Empty };
        if (wanted.Length == 0) return $"[Error] value must be 1/true or 0/false (got '{value}').";
        int hold = holdSeconds ?? DefaultHoldSeconds;
        if (hold is < 1 or > MaxHoldSeconds) return $"[Error] holdSeconds must be 1 to {MaxHoldSeconds} (got {hold}).";
        string channelPath = (path ?? string.Empty).Trim();

        long epoch;
        IoForceRequest window;
        IoForceChannel channel;
        lock (_gate)
        {
            if (Allowed(channelPath, out string? refusal, out var w, out var c) is false) return refusal!;
            (window, channel, epoch) = (w!, c!, _epoch);
        }

        // Prove again that this is the released channel on the released target: the project may have changed since.
        string? target = _session.ProjectTargetNetId();
        if (!string.Equals(target, window.Target, StringComparison.OrdinalIgnoreCase))
        {
            CloseWindow("target changed");
            return $"[Error] The list was released for {window.Target}, but the project now targets {target ?? "an unknown system"}. The window was closed; request again.";
        }
        var (now, why, force) = Check(new IoForceRequestItem(channel.Path, channel.Expect, channel.InterlockGroup), _session.GetMappingInfo(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        if (now is null) return $"[Error] '{channel.Path}' can no longer be forced: {why}. Nothing was set.";
        if (now.Address != channel.Address || now.IsOutput != channel.IsOutput || now.Article != channel.Article || !now.LinkedTo.SequenceEqual(channel.LinkedTo))
        {
            CloseWindow("project changed");
            return $"[Error] '{channel.Path}' is not the channel the operator released (box, address or links changed). The window was closed; request again.";
        }
        if (force is not null)
            return $"[Error] '{channel.Path}' is already forced to {force} by somebody else. It is not touched; release it in the XAE.";

        // The release needs the value from before, and a channel that cannot be read could not be proven either.
        IoImageReading before;
        using (var image = _session.OpenIoImage(channel.Address.Port)) before = image.Read(channel.Address);
        if (before.Error is not null)
            return $"[Error] The process image of '{channel.Path}' cannot be read on the target ({before.Error}). Nothing was set.";

        string answer;
        lock (_ioGate)
        {
            IoForceEntry entry;
            lock (_gate)
            {
                if (_epoch != epoch) return "[Error] The window was closed or changed while the force was being prepared. Nothing was set.";
                if (Allowed(channelPath, out string? refusal, out _, out _) is false) return refusal!;
                DateTime set = _clock();
                DateTime until = set.AddSeconds(hold);
                if (until > _window!.ExpiresUtc) until = _window.ExpiresUtc;
                entry = new IoForceEntry(channel.Path, window.Target, wanted, channel.IsOutput, channel.InterlockGroup, set, until,
                    Address: channel.Address, Before: before.Value, LinkedTo: channel.LinkedTo);
                // On disk first: if the host dies after this line, the next start knows about the force.
                try { _journal.Save([.. _active, entry]); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return $"[Error] The force could not be recorded in {_journal.FilePath} ({ex.Message}), so it was not set.";
                }
                _active.Add(entry);
            }

            string? failed = Apply(entry, channel.Address);
            if (failed is null)
            {
                answer = Json(new
                {
                    forced = true,
                    path = entry.Path,
                    value = entry.Value,
                    direction = Direction(entry.IsOutput),
                    expect = channel.Expect,
                    readBack = "XAE and ADS",
                    releasesAtUtc = entry.ReleaseAtUtc,
                });
                Audit($"forced {entry.Path} = {entry.Value} until {entry.ReleaseAtUtc:HH:mm:ss} UTC");
            }
            else
            {
                string? left = ReleaseOne(entry, out _);
                answer = $"[Error] The force on '{entry.Path}' did not take effect: {failed}. " +
                         (left is null ? "It was released and the release read back." : $"RELEASING IT FAILED TOO: {left}. Release it in the XAE.");
                Audit($"force on {entry.Path} failed: {failed}{(left is null ? "; released" : $"; release failed: {left}")}");
            }
        }
        StateChanged?.Invoke();
        return answer;
    }

    /// <summary>Caller holds <see cref="_gate"/>.</summary>
    private bool Allowed(string path, out string? refusal, out IoForceRequest? window, out IoForceChannel? channel)
    {
        channel = null;
        window = LiveWindow();
        refusal = BlockedText();
        if (refusal is not null) return false;
        if (window is null)
        {
            refusal = "[Error] No released channel list. twincat_io_force_request proposes one; a human releases it in the ptc-xae-mcp window. No tool opens or extends the window.";
            return false;
        }
        channel = window.Channels.FirstOrDefault(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase));
        if (channel is null)
        {
            refusal = $"[Error] '{path}' is not on the released list (request {window.Id}). Nothing was set.";
            return false;
        }
        var wanted = channel;
        if (_active.Any(e => string.Equals(e.Path, wanted.Path, StringComparison.OrdinalIgnoreCase)))
            refusal = $"[Error] '{path}' is already forced. Release it first.";
        else if (wanted.IsOutput && _active.Count(e => e.IsOutput) >= window.MaxOutputs)
            refusal = $"[Error] The release allows {window.MaxOutputs} forced output(s) at the same time; release one first: " +
                      string.Join(", ", _active.Where(e => e.IsOutput).Select(e => $"'{e.Path}'")) + ".";
        else if (wanted.IsOutput && wanted.InterlockGroup is { } group
                 && _active.FirstOrDefault(e => e.IsOutput && string.Equals(e.InterlockGroup, group, StringComparison.OrdinalIgnoreCase)) is { } other)
            refusal = $"[Error] '{other.Path}' of the same interlock group '{group}' is forced; both are never forced together.";
        return refusal is null;
    }

    /// <summary>Sets the force and proves it in the XAE and in the process image. Null when proven, else the reason. Never throws.</summary>
    private string? Apply(IoForceEntry entry, IoImageAddress address)
    {
        try
        {
            _session.ConsumeTreeItemXml(entry.Path, IoForceRules.ForceXml(entry.Value));
            string? shown = IoForceRules.ForceValue(_session.ProduceTreeItemXml(entry.Path));
            if (!SameValue(shown, entry.Value)) return $"the XAE shows the force value '{shown ?? "none"}'";
            using var image = _session.OpenIoImage(address.Port);
            var waited = Stopwatch.StartNew();
            string last;
            do
            {
                var read = image.Read(address);
                last = read.Error ?? (read.Value ? "1" : "0");
                if (read.Error is null && last == entry.Value) return null;
                _sleep(20);
            }
            while (waited.Elapsed < ReadBackFor);
            return $"the process image on the target reads '{last}' instead of {entry.Value}; the open project may not match the active configuration";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static bool SameValue(string? shown, string wanted) => shown?.Trim().ToLowerInvariant() switch
    {
        "1" or "true" or "#x1" or "#x01" => wanted == "1",
        "0" or "false" or "#x0" or "#x00" => wanted == "0",
        _ => false,
    };

    // ---- release ----

    /// <summary>Releases one channel, or every force of this host with null. Always allowed; foreign forces are never touched.</summary>
    public string Release(string? path)
    {
        string? wanted = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        var released = new List<string>();
        var failed = new List<string>();
        var notes = new List<string>();
        // A force being prepared must not land after a stop: Set compares the epoch under _ioGate.
        if (wanted is null) lock (_gate) _epoch++;
        lock (_ioGate)
        {
            IoForceEntry[] entries;
            lock (_gate)
                entries = _active.Where(e => wanted is null || string.Equals(e.Path, wanted, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (entries.Length == 0 && wanted is not null)
                return $"[Error] '{wanted}' is not forced by this server. Forces set elsewhere are never released here; release them in the XAE.";
            foreach (var entry in entries)
            {
                if (ReleaseOne(entry, out string? note) is { } why) failed.Add($"'{entry.Path}': {why}");
                else released.Add(entry.Path);
                if (note is not null) notes.Add($"'{entry.Path}': {note}");
            }
        }
        if (released.Count > 0) Audit($"released {string.Join(", ", released)}{(notes.Count > 0 ? $" ({string.Join("; ", notes)})" : string.Empty)}");
        if (failed.Count > 0) Audit($"RELEASE FAILED {string.Join("; ", failed)}");
        if (released.Count + failed.Count > 0) StateChanged?.Invoke();
        if (failed.Count > 0)
            return $"[Error] {failed.Count} force(s) could NOT be released, the channel(s) may still be forced: {string.Join("; ", failed)}. " +
                   "The server keeps trying; new forces are blocked. Release them in the XAE if this persists." +
                   (released.Count > 0 ? $" Released: {string.Join(", ", released)}." : string.Empty);
        return Json(new
        {
            released,
            readBack = released.Count > 0 ? "XAE and ADS" : null,
            note = released.Count == 0 ? "No force of this server was active."
                : notes.Count > 0 ? string.Join("; ", notes) + "." : "The channel now follows the PLC again.",
        });
    }

    /// <summary>Releases and reads back; the entry leaves the list only then. Caller holds <see cref="_ioGate"/>. Null on success.</summary>
    private string? ReleaseOne(IoForceEntry entry, out string? note)
    {
        string? why = null;
        note = null;
        try
        {
            string? target = _session.ProjectTargetNetId();
            if (!string.Equals(target, entry.Target, StringComparison.OrdinalIgnoreCase))
                why = $"it was set on {entry.Target}, but the open project targets {target ?? "no known system"}";
            else
            {
                why = ClearInXae(entry.Path);
                if (why is null && entry.Address is not null) why = ProveOnTarget(entry, entry.Address, out note);
            }
        }
        catch (Exception ex)
        {
            why = ex.Message;
        }

        lock (_gate)
        {
            int index = _active.FindIndex(e => e.Path == entry.Path && e.Target == entry.Target);
            if (index < 0) return why;
            if (why is null) _active.RemoveAt(index);
            else _active[index] = _active[index] with { ReleaseError = why };
            // A journal that still lists a released force only reports too much at the next start.
            try { _journal.Save(_active.ToArray()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* see above */ }
            if (why is not null) _nextRetryUtc = _clock() + ReleaseRetry;
        }
        return why;
    }

    private string? ClearInXae(string path)
    {
        _session.ConsumeTreeItemXml(path, IoForceRules.ForceXml(null));
        if (IoForceRules.ParseChannel(_session.ProduceTreeItemXml(path), out string? parse) is not { } after) return $"the read-back failed: {parse}";
        return after.ForceValue is null ? null : $"the XAE still shows the force value {after.ForceValue}";
    }

    /// <summary>
    /// The XAE's word is not enough. Measured on hardware: with a stopped PLC a released output keeps the forced value, because
    /// nothing writes the image. Null when the target no longer holds the force; <paramref name="note"/> says what was special.
    /// </summary>
    private string? ProveOnTarget(IoForceEntry entry, IoImageAddress address, out string? note)
    {
        note = null;
        using var image = _session.OpenIoImage(address.Port);
        bool forced = entry.Value == "1";
        var read = WaitFor(image, address, !forced);
        if (read.Unreachable) return $"the target does not answer ({read.Error}), so the channel may still be forced there";
        if (read.Error is not null)
        {
            note = $"the target has no process image at the moment ({read.Error}), so nothing is forced there";
            return null;
        }
        if (read.Value != forced || entry.Before is not { } before || before == forced) return null;

        // The channel still reads the forced value. After a first release that is fine for an input (it is really on) and for
        // an output a running PLC writes. After a failed one the target may have missed it: force the old value, then release.
        bool retry = entry.ReleaseError is not null || entry.Leftover;
        bool plcRuns = entry.IsOutput && PlcRuns(entry.LinkedTo);
        if (!retry && (!entry.IsOutput || plcRuns))
        {
            note = entry.IsOutput ? $"the PLC itself drives it to {entry.Value}" : null;
            return null;
        }
        _session.ConsumeTreeItemXml(entry.Path, IoForceRules.ForceXml(before ? "1" : "0"));
        read = WaitFor(image, address, before);
        if (ClearInXae(entry.Path) is { } still) return still;
        if (read.Error is not null || read.Value != before)
            return $"the target still reads {read.Error ?? entry.Value} and could not be set back to {(before ? 1 : 0)}";
        if (!entry.IsOutput || plcRuns) return null;
        note = $"no running PLC writes this output, so it was set back to {(before ? 1 : 0)}, its value before the force";
        return null;
    }

    private IoImageReading WaitFor(IIoImageReader image, IoImageAddress address, bool wanted)
    {
        var waited = Stopwatch.StartNew();
        IoImageReading read;
        while ((read = image.Read(address)).Error is null && read.Value != wanted && waited.Elapsed < ReadBackFor) _sleep(20);
        return read;
    }

    /// <summary>True only when a PLC the channel is linked to is proven to run.</summary>
    private bool PlcRuns(IReadOnlyList<string>? linkedTo)
    {
        foreach (string project in (linkedTo ?? []).Select(l => string.Join('^', l.Split('^').Take(2))).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (PlcInstanceSettingsXml.ParseAdsPort(_session.ProduceTreeItemXml(project)) is { } port && _session.ReadTargetAdsState(port).IsRun) return true;
            }
            catch (Exception ex) when (ComCall.NotBusy(ex)) { /* not proven */ }
        }
        return false;
    }

    // ---- time ----

    /// <summary>Hold times, the end of the window and the retry of failed releases. Internal so tests drive it without a timer.</summary>
    internal void Tick()
    {
        DateTime now = _clock();
        bool windowEnded = false;
        IoForceEntry[] due;
        lock (_gate)
        {
            if (_pending is not null && now >= _pending.ExpiresUtc) { _answered = (_pending.Id, IoForceRequestState.Expired); _pending = null; windowEnded = true; }
            if (_window is not null && now >= _window.ExpiresUtc) { _window = null; _epoch++; windowEnded = true; }
            // Leftovers wait for a decision: the open project may not be the one they were set with.
            due = _active.Where(e => !e.Leftover && (e.ReleaseError is null
                                         ? _window is null || now >= e.ReleaseAtUtc
                                         : now >= _nextRetryUtc)).ToArray();
        }
        if (windowEnded) StateChanged?.Invoke();
        foreach (var entry in due)
        {
            string? why, note;
            lock (_ioGate)
            {
                lock (_gate) if (!_active.Any(e => e.Path == entry.Path && e.SetUtc == entry.SetUtc)) continue;
                why = ReleaseOne(entry, out note);
            }
            Audit(why is null ? $"released {entry.Path} (time over){(note is null ? string.Empty : $": {note}")}" : $"RELEASE FAILED '{entry.Path}': {why}");
            StateChanged?.Invoke();
        }
    }

    private void TimerTick()
    {
        try { Tick(); }
        catch (Exception ex) { Audit($"timer: {ex.Message}"); }
        finally
        {
            // One-shot, re-armed after the tick: a slow release never overlaps with the next one.
            lock (_gate) if (!_disposed) _timer?.Change(TickMs, Timeout.Infinite);
        }
    }

    // ---- list and watch (read-only) ----

    /// <summary>Forces of this server, the window, and forces set elsewhere on the released list or below <paramref name="scanPath"/>.</summary>
    public string List(string? scanPath)
    {
        IoForceEntry[] mine;
        IoForceRequest? window, pending;
        string? journalError, lastId;
        lock (_gate)
            (mine, window, pending, journalError, lastId) =
                (_active.ToArray(), LiveWindow(), LivePending(), _journalError, _pending?.Id ?? _answered?.Id);

        var foreign = new List<object>();
        var unread = new List<string>();
        bool complete = true;
        var paths = new List<string>();
        if (!string.IsNullOrWhiteSpace(scanPath))
        {
            if (!scanPath.Trim().StartsWith("TIID^", StringComparison.OrdinalIgnoreCase)) return "[Error] scanPath must lie below TIID.";
            complete = CollectChannels(scanPath.Trim(), paths, unread);
        }
        else if (window is not null) paths.AddRange(window.Channels.Select(c => c.Path));

        foreach (string path in paths)
        {
            try
            {
                string? force = IoForceRules.ForceValue(_session.ProduceTreeItemXml(path));
                if (force is not null && !mine.Any(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)))
                    foreign.Add(new { path, value = force, origin = "foreign" });
            }
            catch (Exception ex) when (ComCall.NotBusy(ex)) { unread.Add($"{path}: {ex.Message}"); }
        }

        DateTime now = _clock();
        string json = Json(new
        {
            window = window is null ? null : new
            {
                requestId = window.Id, window.Target, window.Purpose, window.MaxOutputs,
                remainingSeconds = Seconds(window.ExpiresUtc - now), channels = window.Channels.Count,
            },
            pendingRequest = pending is null ? null : new { requestId = pending.Id, remainingSeconds = Seconds(pending.ExpiresUtc - now) },
            lastRequest = lastId is null ? null : new { requestId = lastId, status = AnswerOf(lastId) },
            forces = mine.Select(e => new
            {
                e.Path, e.Value, direction = Direction(e.IsOutput), origin = e.Leftover ? "leftover of an earlier run" : "this server",
                e.Target, setUtc = e.SetUtc, remainingSeconds = e.Leftover ? (int?)null : Seconds(e.ReleaseAtUtc - now), e.ReleaseError,
            }),
            foreignForces = foreign,
            foreignScan = new { channelsRead = paths.Count - unread.Count, complete = complete && unread.Count == 0 && (paths.Count > 0 || string.IsNullOrWhiteSpace(scanPath)), unread = unread.Count == 0 ? null : unread },
            journalError,
        });
        return Warning(mine, journalError) is { } warning ? $"{warning}\n{json}" : json;
    }

    private bool CollectChannels(string root, List<string> channels, List<string> unread)
    {
        // The boxes come from the topology: the tree lists every box directly below the device, the paths are nested.
        var boxes = new List<string> { root };
        void Add(FieldbusNode node)
        {
            if (node.Path.StartsWith(root + "^", StringComparison.OrdinalIgnoreCase)) boxes.Add(node.Path);
            foreach (var child in node.Children) Add(child);
        }
        foreach (var device in _session.GetFieldbusTopology().Devices) Add(device);
        foreach (string path in boxes)
        {
            if (channels.Count > MaxScanChannels) return false;
            try
            {
                string xml = _session.ProduceTreeItemXml(path);
                if (IoForceRules.ParseChannel(xml, out _) is not null) { channels.Add(path); continue; }
                channels.AddRange(IoForceRules.ProcessDataPaths(xml).Select(p => $"{path}^{p}"));
            }
            catch (Exception ex) when (ComCall.NotBusy(ex)) { unread.Add($"{path}: {ex.Message}"); }
        }
        return true;
    }

    /// <summary>Digital channels to watch with their address; the reads themselves then run without the XAE.</summary>
    public IReadOnlyList<(string Path, IoImageAddress Address)> ResolveWatch(IReadOnlyList<string>? paths, out string? error)
    {
        error = null;
        string[] wanted;
        lock (_gate)
            wanted = paths is { Count: > 0 }
                ? paths.Select(p => (p ?? string.Empty).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                : LiveWindow()?.Channels.Where(c => !c.IsOutput).Select(c => c.Path).ToArray() ?? [];
        if (wanted.Length == 0) { error = "[Error] paths is required: no released list with inputs is open."; return []; }
        if (wanted.Length > MaxChannels) { error = $"[Error] At most {MaxChannels} channels (got {wanted.Length})."; return []; }
        var result = new List<(string, IoImageAddress)>();
        foreach (string path in wanted)
        {
            if (!path.StartsWith("TIID^", StringComparison.OrdinalIgnoreCase)) { error = $"[Error] '{path}' does not lie below TIID."; return []; }
            var channel = IoForceRules.ParseChannel(_session.ProduceTreeItemXml(path), out string? why);
            if (channel is null) { error = $"[Error] '{path}': {why}."; return []; }
            if (channel.BitSize != 1 || channel.Address is null) { error = $"[Error] '{path}' is no digital channel with an ADS address."; return []; }
            result.Add((path, channel.Address));
        }
        return result;
    }

    /// <summary>
    /// Reads the channels until one changes (then for <paramref name="settleMs"/> more, so a swapped or bridged channel shows
    /// up as well) or the time is over. Every change of every channel is reported.
    /// </summary>
    public string Watch(IReadOnlyList<(string Path, IoImageAddress Address)> channels, int timeoutMs, int settleMs, CancellationToken cancellationToken)
    {
        var images = new Dictionary<int, IIoImageReader>();
        try
        {
            var last = new bool[channels.Count];
            var changes = new List<object>();
            var clock = Stopwatch.StartNew();
            long firstChange = -1;
            int rounds = 0;
            while (true)
            {
                for (int i = 0; i < channels.Count; i++)
                {
                    var address = channels[i].Address;
                    if (!images.TryGetValue(address.Port, out var image)) images[address.Port] = image = _session.OpenIoImage(address.Port);
                    var read = image.Read(address);
                    if (read.Error is not null) return $"[Error] Reading '{channels[i].Path}' over ADS failed: {read.Error}.";
                    if (rounds > 0 && read.Value != last[i])
                    {
                        if (firstChange < 0) firstChange = clock.ElapsedMilliseconds;
                        changes.Add(new { path = channels[i].Path, from = last[i] ? 1 : 0, to = read.Value ? 1 : 0, atMs = clock.ElapsedMilliseconds });
                    }
                    last[i] = read.Value;
                }
                rounds++;
                if (firstChange >= 0 && clock.ElapsedMilliseconds >= firstChange + settleMs) break;
                if (firstChange < 0 && clock.ElapsedMilliseconds >= timeoutMs) break;
                if (cancellationToken.IsCancellationRequested) return "[Error] The watch was cancelled.";
                _sleep(5);
            }
            return Json(new
            {
                changed = changes.Count > 0,
                timedOut = changes.Count == 0,
                changes,
                values = channels.Select((c, i) => new { path = c.Path, value = last[i] ? 1 : 0 }),
                elapsedMs = clock.ElapsedMilliseconds,
                averageRoundMs = Math.Round(clock.Elapsed.TotalMilliseconds / rounds, 1),
                note = "Polled: a pulse shorter than one round can be missed.",
            });
        }
        finally
        {
            foreach (var image in images.Values) image.Dispose();
        }
    }

    // ---- helpers ----

    /// <summary>Reads the channel and its box; <c>Force</c> is a force value the XAE already shows on it.</summary>
    private (IoForceChannel? Channel, string? Why, string? Force) Check(IoForceRequestItem item, string mapping, Dictionary<string, string> boxes)
    {
        string path = (item.Path ?? string.Empty).Trim();
        if (!path.StartsWith("TIID^", StringComparison.OrdinalIgnoreCase)) return (null, "it does not lie below TIID", null);
        try
        {
            var xml = IoForceRules.ParseChannel(_session.ProduceTreeItemXml(path), out string? why);
            if (xml is null) return (null, why, null);
            if (FindBox(path, boxes) is not { } box) return (null, "it lies in no EtherCAT box", xml.ForceValue);
            if (IoForceRules.RefuseBox(box.Xml, xml, out string article) is { } refusedBox) return (null, refusedBox, xml.ForceValue);
            if (IoForceRules.RefuseLinks(mapping, path, out var linkedTo) is { } refusedLink) return (null, refusedLink, xml.ForceValue);
            return (new IoForceChannel(path, box.Path, article, xml.DataType, xml.IsOutput, linkedTo, xml.Address!,
                Text(item.Expect), Text(item.InterlockGroup)), null, xml.ForceValue);
        }
        catch (Exception ex) when (ComCall.NotBusy(ex))
        {
            return (null, ex.Message, null);
        }
    }

    private (string Path, string Xml)? FindBox(string channelPath, Dictionary<string, string> boxes)
    {
        string path = channelPath;
        while (path.LastIndexOf('^') is var cut && cut > "TIID".Length)
        {
            path = path[..cut];
            if (!boxes.TryGetValue(path, out string? xml)) boxes[path] = xml = _session.ProduceTreeItemXml(path);
            if (IoForceRules.IsEtherCatSlave(xml)) return (path, xml);
        }
        return null;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private IoForceRequest? LivePending() => _pending is { } p && _clock() < p.ExpiresUtc ? p : null;

    private IoForceRequest? LiveWindow() => _window is { } w && _clock() < w.ExpiresUtc ? w : null;

    private bool HasUnreleased() => _journalError is not null || _active.Any(e => e.Leftover || e.ReleaseError is not null);

    private string? Blocked() { lock (_gate) return BlockedText(); }

    private string? BlockedText()
    {
        if (!HasUnreleased()) return null;
        string what = Warning(_active, _journalError)!;
        return "[Error] " + what[(what.IndexOf(']') + 2)..] + " New forces are blocked until this is resolved.";
    }

    private string? Warning(IReadOnlyCollection<IoForceEntry> entries, string? journalError)
    {
        var parts = new List<string>();
        if (entries.Where(e => e.ReleaseError is not null).ToArray() is { Length: > 0 } failed)
            parts.Add("Release FAILED, may still be forced: " + string.Join("; ", failed.Select(e => $"'{e.Path}' ({e.ReleaseError})")) + ".");
        if (entries.Where(e => e.Leftover && e.ReleaseError is null).ToArray() is { Length: > 0 } left)
            parts.Add("An earlier run ended with these channels forced: " + string.Join(", ", left.Select(e => $"'{e.Path}' = {e.Value} on {e.Target}")) +
                      ". Open that project and call twincat_io_force_release, or a human checks them in the XAE and confirms it in the window.");
        if (journalError is not null)
            parts.Add($"The force journal {_journal.FilePath} cannot be read ({journalError}): channels may still be forced. A human checks the I/O in the XAE and confirms it in the window.");
        return parts.Count == 0 ? null : "[Warn] " + string.Join(" ", parts);
    }

    private void CloseWindow(string reason)
    {
        lock (_gate)
        {
            if (_window is null && _pending is null) return;
            if (_pending is not null) _answered = (_pending.Id, IoForceRequestState.Denied);
            _window = null;
            _pending = null;
            _epoch++;
        }
        Audit($"window closed: {reason}");
        StateChanged?.Invoke();
    }

    private void Audit(string line) => Audited?.Invoke("I/O force: " + line);

    private static string Direction(bool isOutput) => isOutput ? "output" : "input";

    private static int Seconds(TimeSpan span) => Math.Max(0, (int)Math.Ceiling(span.TotalSeconds));

    private static string Json(object value) => JsonSerializer.Serialize(value, JsonOpts);

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _timer?.Dispose();
    }
}

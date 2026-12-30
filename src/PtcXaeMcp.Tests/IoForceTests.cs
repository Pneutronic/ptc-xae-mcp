using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Linq;
using PtcXaeMcp.Tests.Fakes;
using PtcXaeMcp.WinForms;
using PtcXaeMcp.WinForms.Mcp;
using PtcXaeMcp.WinForms.TwinCat;
using PtcXaeMcp.WinForms.Views;

namespace PtcXaeMcp.Tests;

/// <summary>Forcing I/O channels: who may be forced, the human's window, journal, read-back and release.</summary>
public sealed class IoForceTests : IDisposable
{
    private const string Net = "TIID^Device 1 (EtherCAT)";
    private const string Coupler = Net + "^Term 1 (EK1100)";
    private const string OutBox = Coupler + "^Term 3 (EL2024)";
    private const string InBox = Coupler + "^Term 2 (EL1008)";
    private const string Out1 = OutBox + "^Channel 1^Output";
    private const string Out2 = OutBox + "^Channel 2^Output";
    private const string In1 = InBox + "^Channel 1^Input";
    private const string Target = "5.1.2.3.1.1";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "io-force-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTwinCatSession _session = new();
    private readonly List<string> _audit = [];
    private DateTime _now = new(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);

    private string JournalPath => Path.Combine(_dir, "journal.json");

    public IoForceTests()
    {
        _session.ProjectTarget = Target;
        _session.TreeItemXml[Net] = "<TreeItem><ItemType>2</ItemType></TreeItem>";
        _session.TreeItemXml[Coupler] = Box("EK1100-0000-0018");
        _session.TreeItemXml[OutBox] = Box("EL2024-0000-0020", output: true, offsets: [1, 2]);
        _session.TreeItemXml[InBox] = Box("EL1008-0000-0018", output: false, offsets: [11]);
        foreach (string pdo in new[] { OutBox + "^Channel 1", OutBox + "^Channel 2", InBox + "^Channel 1" })
            _session.TreeItemXml[pdo] = "<TreeItem><ItemType>6</ItemType></TreeItem>";
        _session.TreeItemXml[Out1] = Channel(output: true, 1);
        _session.TreeItemXml[Out2] = Channel(output: true, 2);
        _session.TreeItemXml[In1] = Channel(output: false, 11);
        _session.IoImage[1] = _session.IoImage[2] = _session.IoImage[11] = false;
        _session.ConsumeXmlApplier = ApplyForce;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // The XAE's behavior: ForceValue is in the XML only while forced, and the image follows it.
    private string ApplyForce(string path, string current, string payload)
    {
        var doc = XElement.Parse(current);
        var def = doc.Element("VarDef")!;
        def.Element("ForceValue")?.Remove();
        string value = (string?)XElement.Parse(payload).Element("VarDef")!.Element("ForceValue") ?? string.Empty;
        if (value.Length > 0) def.Add(new XElement("ForceValue", value));
        _session.IoImage[unchecked((uint)(long)def.Element("AdsInfo")!.Element("IndexOffset")!)] = value == "1";
        return doc.ToString();
    }

    private static string Ads(int offset) =>
        $"<AdsInfo><AmsAddress><AmsPort>11</AmsPort></AmsAddress><IndexGroup>50593808</IndexGroup><IndexOffset>{offset}</IndexOffset><Length>1</Length></AdsInfo>";

    private static string Channel(bool output, int offset, string type = "BIT", int bits = 1) =>
        $"<TreeItem><ItemType>7</ItemType><VarDef><VarType>{type}</VarType><VarBitSize>{bits}</VarBitSize>" +
        $"<VarInOut>{(output ? 1 : 0)}</VarInOut>{Ads(offset)}</VarDef></TreeItem>";

    private static string Box(string article, bool output = true, int[]? offsets = null, int vendor = 2, string typeName = "", string extra = "", string pdoName = "Channel")
    {
        string pdo = output ? "RxPdo" : "TxPdo";
        string entries = string.Concat((offsets ?? []).Select(o => $"<{pdo} Sm=\"0\"><Name>{pdoName}</Name><Entry><Name>Output</Name>{Ads(o)}</Entry></{pdo}>"));
        return $"<TreeItem><ItemType>5</ItemType><ItemSubTypeName>{typeName}</ItemSubTypeName><Disabled>false</Disabled><EtherCAT><Slave><Info>" +
               $"<VendorId>{vendor}</VendorId><ProductRevision>{article}</ProductRevision></Info><ProcessData>{entries}</ProcessData>{extra}</Slave></EtherCAT></TreeItem>";
    }

    private IoForceCoordinator Create(bool withWindow = true)
    {
        var c = new IoForceCoordinator(_session, new IoForceJournal(JournalPath), enableTimers: false, () => _now, _ => Thread.Sleep(20));
        if (withWindow) c.RequestRaised += _ => { };
        c.Audited += _audit.Add;
        return c;
    }

    private static IoForceRequestItem Item(string path, string? group = null) => new(path, "lamp", group);

    private static IoForceCoordinator Released(IoForceCoordinator c, int maxOutputs = 1, params IoForceRequestItem[] items)
    {
        c.Request(items, "I/O check", maxOutputs).Should().Contain("\"pending\"");
        c.Approve(c.PendingRequest!.Id).Should().BeTrue();
        return c;
    }

    private bool IsForced(string path) => IoForceRules.ForceValue(_session.TreeItemXml[path]) is not null;

    // ── who may be forced ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("ED1809-0000-0016", false)]
    [InlineData("ED2809-0000-0016", true)]
    [InlineData("EL2024-0000-0020", true)]
    [InlineData("EP2008-0001-0018", true)]
    public void Digital_boxes_of_every_series_are_allowed(string article, bool output)
    {
        string path = output ? Out1 : In1;
        _session.TreeItemXml[output ? OutBox : InBox] = Box(article, output, offsets: [output ? 1 : 11]);
        using var c = Create();

        c.Request([Item(path)], "check", 1).Should().Contain("\"pending\"").And.Contain(article);
    }

    [Theory]
    [InlineData("EL2904-0000-0018", 2, "", "TwinSAFE")]
    [InlineData("EL1904-0000-0018", 2, "", "TwinSAFE")]
    [InlineData("ED1904-0000-0016", 2, "", "TwinSAFE")]
    [InlineData("ED2904-0000-0016", 2, "", "TwinSAFE")]
    [InlineData("ED2504-0000-0016", 2, "", "pulse train")]
    [InlineData("ED4072-0000-0016", 2, "", "drives, analog")]
    [InlineData("ED2809-0000-0016", 2, "<TwinSAFELogic/>", "TwinSAFE")]
    [InlineData("EL7211-9014-0030", 2, "", "drives")]
    [InlineData("EL4004-0000-0020", 2, "", "drives, analog")]
    [InlineData("EL2521-0000-1020", 2, "", "pulse train")]
    [InlineData("EK1100-0000-0018", 2, "", "no digital I/O box")]
    [InlineData("", 2, "", "cannot be determined")]
    [InlineData("EL2024-0000-0020", 99, "", "cannot be determined")]
    [InlineData("EL2024-0000-0020", 2, "<TwinSAFELogic/>", "TwinSAFE")]
    [InlineData("EL2024-0000-0020", 2, "<Module><Name>Module 1 (FSOE)</Name></Module>", "TwinSAFE")]
    public void Locked_boxes_are_refused_by_type_not_by_name(string article, int vendor, string extra, string reason)
    {
        // The node keeps its harmless name "Term 3 (EL2024)".
        _session.TreeItemXml[OutBox] = Box(article, offsets: [1], vendor: vendor, extra: extra);
        using var c = Create();

        c.Request([Item(Out1)], "check", 1).Should().StartWith("[Error]").And.Contain(reason);
        c.PendingRequest.Should().BeNull();
    }

    [Fact]
    public void One_locked_channel_refuses_the_whole_list()
    {
        _session.TreeItemXml[InBox] = Box("EL1904-0000-0018", output: false, offsets: [11]);
        using var c = Create();

        c.Request([Item(Out1), Item(In1)], "check", 1).Should().StartWith("[Error] 1 of 2").And.Contain(In1);
        c.PendingRequest.Should().BeNull();
    }

    [Theory]
    [InlineData("TISC^Safety^Inputs", true)]
    [InlineData("TINC^NC-Task 1 SAF^Axis 1", true)]
    [InlineData("TIID^Device 1 (EtherCAT)^Term 9", true)]
    [InlineData("TIPC^PLC^PLC Instance", false)]
    public void Only_links_to_a_plc_are_allowed_in_either_direction(string owner, bool refused)
    {
        string a = $"<VarLinks><OwnerA Name=\"{owner}\"><OwnerB Name=\"{Net}\"><Link VarA=\"x^y\" VarB=\"{Out1[(Net.Length + 1)..]}\"/></OwnerB></OwnerA></VarLinks>";
        string b = $"<VarLinks><OwnerA Name=\"{Net}\"><OwnerB Name=\"{owner}\"><Link VarA=\"{Out1[(Net.Length + 1)..]}\" VarB=\"x^y\"/></OwnerB></OwnerA></VarLinks>";
        foreach (string xml in new[] { a, b })
        {
            (IoForceRules.RefuseLinks(xml, Out1, out var linked) is not null).Should().Be(refused);
            linked.Should().Equal(owner + "^x^y");
        }
    }

    [Fact]
    public void A_link_on_the_channel_above_counts_and_an_unknown_mapping_locks()
    {
        string above = $"<VarLinks><OwnerA Name=\"{Net}\"><OwnerB Name=\"TISC^S\"><Link VarA=\"Term 1 (EK1100)^Term 3 (EL2024)^Channel 1\" VarB=\"v\"/></OwnerB></OwnerA></VarLinks>";
        IoForceRules.RefuseLinks(above, Out1, out _).Should().Contain("TISC^S^v");
        IoForceRules.RefuseLinks(above, Out2, out _).Should().BeNull();
        IoForceRules.RefuseLinks("", Out1, out _).Should().NotBeNull();
        IoForceRules.RefuseLinks("<VarLinks><Link VarA=\"a\" VarB=\"b\"/></VarLinks>", Out1, out _).Should().Contain("unknown format");
    }

    [Fact]
    public void Status_data_and_wide_channels_are_refused()
    {
        _session.TreeItemXml[Out1] = Channel(output: true, 777);
        _session.TreeItemXml[Out2] = Channel(output: true, 2, "INT", 16);
        using var c = Create();

        c.Request([Item(Out1)], "check", 1).Should().Contain("no process data entry");
        c.Request([Item(Out2)], "check", 1).Should().Contain("only digital channels");
    }

    [Fact]
    public void Address_offsets_are_read_as_signed_numbers()
    {
        IoForceRules.ParseChannel(Channel(true, -1056963648), out _)!.Address!.IndexOffset.Should().Be(0xC10003C0);
    }

    // ── window ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Nothing_is_set_without_a_released_list()
    {
        using var c = Create();
        c.Set(Out1, "1", null).Should().StartWith("[Error] No released channel list");
        c.Request([Item(Out1)], "check", 1);
        c.Set(Out1, "1", null).Should().StartWith("[Error] No released channel list");
        c.Deny(c.PendingRequest!.Id).Should().BeTrue();
        c.Set(Out1, "1", null).Should().StartWith("[Error]");
        _session.ConsumedXml.Should().BeEmpty();
    }

    [Fact]
    public void Without_a_window_no_request_is_raised()
    {
        using var c = Create(withWindow: false);
        c.Request([Item(Out1)], "check", 1).Should().StartWith("[Error] No host window");
    }

    [Fact]
    public void Set_is_bound_to_the_list_and_reads_back()
    {
        using var c = Released(Create(), 1, Item(Out1));

        c.Set(Out2, "1", null).Should().Contain("not on the released list");
        c.Set(Out1, "1", null).Should().Contain("\"forced\":true");
        IsForced(Out1).Should().BeTrue();
        c.Release(Out1).Should().Contain("released");
        IsForced(Out1).Should().BeFalse();
        c.ActiveSnapshot().Should().BeEmpty();
    }

    [Fact]
    public void A_changed_target_closes_the_window()
    {
        using var c = Released(Create(), 1, Item(Out1));
        _session.ProjectTarget = "9.9.9.9.1.1";

        c.Set(Out1, "1", null).Should().StartWith("[Error] The list was released for " + Target);
        c.OpenWindow.Should().BeNull();
        _session.ConsumedXml.Should().BeEmpty();
    }

    [Fact]
    public void A_changed_link_or_address_closes_the_window()
    {
        using var c = Released(Create(), 1, Item(Out1));
        _session.MappingInfoXml = $"<VarLinks><OwnerA Name=\"TIPC^P\"><OwnerB Name=\"{Net}\"><Link VarA=\"x\" VarB=\"{Out1[(Net.Length + 1)..]}\"/></OwnerB></OwnerA></VarLinks>";

        c.Set(Out1, "1", null).Should().Contain("not the channel the operator released");
        c.OpenWindow.Should().BeNull();
    }

    [Fact]
    public void Output_limit_and_interlock_group_hold()
    {
        using (var one = Released(Create(), 1, Item(Out1), Item(Out2), Item(In1)))
        {
            one.Set(Out1, "1", null).Should().Contain("\"forced\":true");
            one.Set(Out2, "1", null).Should().Contain("allows 1 forced output(s)");
            one.Set(In1, "1", null).Should().Contain("\"forced\":true", "inputs do not count");
            one.Lock("test");
        }
        using var two = Released(Create(), 2, Item(Out1, "Y1"), Item(Out2, "y1"));
        two.Set(Out1, "1", null).Should().Contain("\"forced\":true");
        two.Set(Out2, "0", null).Should().Contain("interlock group");
    }

    [Theory]
    [InlineData("2", 30)]
    [InlineData("1", 61)]
    [InlineData("1", 0)]
    public void Bad_value_or_hold_time_is_refused(string value, int hold)
    {
        using var c = Released(Create(), 1, Item(Out1));
        c.Set(Out1, value, hold).Should().StartWith("[Error]");
        _session.ConsumedXml.Should().BeEmpty();
    }

    // ── time ────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_force_ends_after_its_hold_time_and_with_the_window()
    {
        using var c = Released(Create(), 1, Item(Out1));
        c.Set(Out1, "1", 10);
        _now = _now.AddSeconds(9);
        c.Tick();
        IsForced(Out1).Should().BeTrue();
        _now = _now.AddSeconds(1);
        c.Tick();
        IsForced(Out1).Should().BeFalse();

        _now = c.OpenWindow!.ExpiresUtc.AddSeconds(-5);
        c.Set(Out1, "1", 60);
        _now = _now.AddSeconds(5);
        c.OpenWindow.Should().BeNull();
        c.Tick();
        IsForced(Out1).Should().BeFalse("the window ended before the hold time");
    }

    [Fact]
    public void Extend_needs_an_open_window()
    {
        using var c = Released(Create(), 1, Item(Out1));
        _now = _now.AddMinutes(9);
        c.Extend().Should().BeTrue();
        c.OpenWindow!.ExpiresUtc.Should().Be(_now + IoForceCoordinator.Window);
        _now = _now.AddMinutes(11);
        c.Extend().Should().BeFalse();
    }

    // ── proof, journal and failure ──────────────────────────────────────────────

    [Fact]
    public void The_journal_is_on_disk_before_the_force_and_empty_after_the_release()
    {
        using var c = Released(Create(), 1, Item(Out1));
        IReadOnlyList<IoForceEntry>? atSet = null;
        _session.ConsumeXmlApplier = (p, cur, xml) =>
        {
            atSet ??= new IoForceJournal(JournalPath).Load(out _);
            return ApplyForce(p, cur, xml);
        };

        c.Set(Out1, "1", null);
        atSet.Should().ContainSingle().Which.Path.Should().Be(Out1);
        c.Release(null);
        new IoForceJournal(JournalPath).Load(out string? error).Should().BeEmpty();
        error.Should().BeNull();
    }

    [Fact]
    public void A_journal_that_cannot_be_written_prevents_the_force()
    {
        using var c = Released(Create(), 1, Item(Out1));
        Directory.CreateDirectory(JournalPath); // a folder in its place

        c.Set(Out1, "1", null).Should().StartWith("[Error] The force could not be recorded");
        _session.ConsumedXml.Should().BeEmpty();
        c.ActiveSnapshot().Should().BeEmpty();
    }

    [Fact]
    public void A_force_without_effect_is_an_error_and_released()
    {
        using var c = Released(Create(), 1, Item(Out1));
        _session.IoImageRead = _ => (false, null); // the XAE shows the force, the target does not follow

        c.Set(Out1, "1", null).Should().StartWith("[Error]").And.Contain("process image").And.Contain("It was released");
        IsForced(Out1).Should().BeFalse();
        c.ActiveSnapshot().Should().BeEmpty();
    }

    [Fact]
    public void A_failed_release_stays_listed_blocks_new_forces_and_is_retried()
    {
        using var c = Released(Create(), 2, Item(Out1), Item(Out2));
        c.Set(Out1, "1", null);
        _session.ConsumeTreeItemXmlThrows = new InvalidOperationException("XAE gone");

        c.Release(null).Should().StartWith("[Error]").And.Contain("XAE gone");
        c.Set(Out2, "1", null).Should().StartWith("[Error]").And.Contain("blocked");
        c.List(null).Should().StartWith("[Warn] Release FAILED");
        IoForceText.State(c.OpenWindow, c.ActiveSnapshot(), c.JournalError, _now)!.Value.Error.Should().BeTrue();

        _session.ConsumeTreeItemXmlThrows = null;
        _now = _now.AddMinutes(1);
        c.Tick();
        c.ActiveSnapshot().Should().BeEmpty();
        IsForced(Out1).Should().BeFalse();
    }

    [Fact]
    public void A_stop_during_the_preparation_wins()
    {
        using var c = Released(Create(), 1, Item(Out1));
        bool stopped = false;
        _session.OnGetMappingInfo = () => { if (!stopped) { stopped = true; c.Release(null); } };

        c.Set(Out1, "1", null).Should().StartWith("[Error] The window was closed or changed");
        IsForced(Out1).Should().BeFalse();
    }

    [Fact]
    public void Foreign_forces_are_shown_and_never_touched()
    {
        using var c = Released(Create(), 1, Item(Out1));
        _session.TreeItemXml[Out1] = ApplyForce(Out1, _session.TreeItemXml[Out1], IoForceRules.ForceXml("1"));

        c.List(null).Should().Contain("\"foreign\"");
        c.Set(Out1, "0", null).Should().Contain("somebody else");
        c.Release(Out1).Should().StartWith("[Error]");
        c.Lock("stop");
        IsForced(Out1).Should().BeTrue();
        _session.ConsumedXml.Should().BeEmpty();
    }

    [Fact]
    public void A_scan_finds_foreign_forces_below_a_terminal_and_never_claims_an_empty_result_as_complete()
    {
        using var c = Create();
        _session.FieldbusTopology = new FieldbusTopology(1, [new(Net, "D", 2, 111, FieldbusKind.Device, null,
            [new(Coupler, "C", 5, 9099, FieldbusKind.Box, null, [new(OutBox, "O", 5, 9099, FieldbusKind.Channel, null, [])])])]);
        _session.TreeItemXml[OutBox] = Box("EL2024-0000-0020", offsets: [1], pdoName: "Channel 1");
        _session.TreeItemXml[Out1] = ApplyForce(Out1, _session.TreeItemXml[Out1], IoForceRules.ForceXml("1"));

        c.List(OutBox).Should().Contain("\"foreign\"").And.Contain("\"complete\":true");
        c.List(Net).Should().Contain("\"foreign\"");
        c.List(InBox).Should().Contain("\"complete\":false", "nothing was readable below it");
        c.List("TIPC^x").Should().StartWith("[Error]");
        const string pdo = "<TxPdo Sm=\"3\"><Name>TxPDO</Name><Entry><Name>FSOE__CMD</Name><AdsInfo/></Entry><Entry><Name>FSOE__CRC</Name><AdsInfo/></Entry></TxPdo>";
        IoForceRules.ProcessDataPaths(Box("EL1904", extra: $"<Slot><Module><Name>Module 1 (FSOES)</Name>{pdo}</Module></Slot>{pdo.Replace(" Sm=\"3\"", "")}"))
            .Should().Equal("Module 1 (FSOES)^TxPDO^FSOE");
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("denied")]
    [InlineData("expired")]
    [InlineData("superseded")]
    public async Task The_request_waits_for_the_human_and_reports_the_answer(string answer)
    {
        using var c = Create();
        string asked = c.Request([Item(Out1)], "check", 1);
        string id = c.PendingRequest!.Id;
        var waiting = Task.Run(() => c.WithAnswer(asked, 30, CancellationToken.None));
        await Task.Delay(100);
        waiting.IsCompleted.Should().BeFalse("nobody answered yet");

        if (answer == "approved") c.Approve(id).Should().BeTrue();
        if (answer == "denied") c.Deny(id).Should().BeTrue();
        if (answer == "expired") { _now = _now.AddMinutes(11); c.Tick(); }
        if (answer == "superseded") c.Request([Item(Out2)], "again", 1);

        (await waiting.WaitAsync(TimeSpan.FromSeconds(10))).Should().Contain($"\"status\":\"{answer}\"");
        c.AnswerOf(id).Should().Be(answer);
    }

    [Fact]
    public void Without_an_answer_in_time_the_request_stays_pending_and_the_list_names_the_last_answer()
    {
        using var c = Create();
        string asked = c.Request([Item(Out1)], "check", 1);
        c.WithAnswer(asked, 1, CancellationToken.None).Should().Be(asked).And.Contain("\"pending\"");
        c.WithAnswer("[Error] x", 30, CancellationToken.None).Should().Be("[Error] x");
        string id = c.PendingRequest!.Id;
        c.Approve(id).Should().BeTrue();
        c.List(null).Should().Contain($"\"lastRequest\":{{\"requestId\":\"{id}\",\"status\":\"approved\"}}");
        _now = _now.AddMinutes(11);
        c.List(null).Should().Contain("\"status\":\"ended\"");
    }

    // ── the release is proven on the target ─────────────────────────────────────

    // With a stopped PLC nothing writes the image: it keeps the last forced value (measured on a CX with an EL2024).
    private void ImageKeepsForcedValue() => _session.ConsumeXmlApplier = (path, current, payload) =>
    {
        var held = _session.IoImage.ToDictionary();
        string after = ApplyForce(path, current, payload);
        if (IoForceRules.ForceValue(after) is null) foreach (var (k, v) in held) _session.IoImage[k] = v;
        return after;
    };

    private void LinkOut1(string plcState)
    {
        _session.MappingInfoXml = $"<VarLinks><OwnerA Name=\"TIPC^P\"><OwnerB Name=\"{Net}\"><Link VarA=\"x\" VarB=\"{Out1[(Net.Length + 1)..]}\"/></OwnerB></OwnerA></VarLinks>";
        _session.TreeItemXml["TIPC^P"] = "<TreeItem><PlcProjectDef><AdsPort>851</AdsPort></PlcProjectDef></TreeItem>";
        _session.TargetAdsStates[851] = plcState;
    }

    [Fact]
    public void An_output_that_a_stopped_plc_does_not_write_goes_back_to_its_value_before()
    {
        LinkOut1("Stop");
        using var c = Released(Create(), 1, Item(Out1));
        ImageKeepsForcedValue();
        c.Set(Out1, "1", null).Should().Contain("\"forced\":true");

        c.Release(null).Should().Contain("\"released\"").And.Contain("no running PLC writes this output");
        _session.IoImage[1].Should().BeFalse();
        IsForced(Out1).Should().BeFalse();
    }

    [Fact]
    public void An_output_the_running_plc_drives_is_not_switched_by_the_release()
    {
        LinkOut1("Run");
        using var c = Released(Create(), 1, Item(Out1));
        ImageKeepsForcedValue();
        c.Set(Out1, "1", null);
        int before = _session.ConsumedXml.Count;

        c.Release(null).Should().Contain("the PLC itself drives it to 1");
        _session.IoImage[1].Should().BeTrue();
        _session.ConsumedXml.Count.Should().Be(before + 1, "only the release was written");
    }

    [Fact]
    public void A_silent_target_keeps_the_force_listed_until_it_answers()
    {
        LinkOut1("Run");
        using var c = Released(Create(), 1, Item(Out1));
        c.Set(Out1, "1", null);
        ImageKeepsForcedValue(); // the XAE drops the force, the target missed it
        _session.TargetSilent = true;

        c.Release(null).Should().StartWith("[Error]").And.Contain("does not answer");
        new IoForceJournal(JournalPath).Load(out _).Should().ContainSingle();
        c.Set(Out1, "1", null).Should().StartWith("[Error]");

        _session.TargetSilent = false;
        _now = _now.AddSeconds(5);
        c.Tick();
        c.ActiveSnapshot().Should().BeEmpty();
        _session.IoImage[1].Should().BeFalse("the old value was forced once more before the release");
    }

    [Fact]
    public void Nothing_is_set_when_the_target_is_silent()
    {
        using var c = Released(Create(), 1, Item(Out1));
        _session.TargetSilent = true;
        c.Set(Out1, "1", null).Should().StartWith("[Error] The process image").And.Contain("Nothing was set");
        _session.ConsumedXml.Should().BeEmpty();
    }

    [Theory]
    [InlineData(6u, true)]
    [InlineData(1821u, true)]
    [InlineData(7u, false)]
    [InlineData(1861u, false)]
    public void Only_an_answer_of_the_target_counts_as_one(uint adsError, bool answered) =>
        RawIoImageReader.AnsweredByTarget(adsError).Should().Be(answered);

    // ── leftovers ───────────────────────────────────────────────────────────────

    [Fact]
    public void Leftovers_of_a_dead_host_are_reported_block_and_can_be_released()
    {
        Released(Create(), 1, Item(Out1)).Set(Out1, "1", null); // no Lock: the host died

        using var next = Create();
        next.ActiveSnapshot().Should().ContainSingle().Which.Leftover.Should().BeTrue();
        next.Request([Item(Out2)], "check", 1).Should().StartWith("[Error] An earlier run");
        next.Tick();
        IsForced(Out1).Should().BeTrue("a leftover waits for a decision");
        next.BlocksOtherWork().Should().BeNull("the project may have to be opened first");

        _session.ProjectTarget = "9.9.9.9.1.1";
        next.Release(null).Should().StartWith("[Error]").And.Contain(Target);
        _session.ProjectTarget = Target;
        next.Release(null).Should().Contain(Out1);
        IsForced(Out1).Should().BeFalse();
    }

    [Fact]
    public void An_unreadable_journal_blocks_until_a_human_confirms()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(JournalPath, "{broken");
        using var c = Create();

        c.Request([Item(Out1)], "check", 1).Should().StartWith("[Error] The force journal");
        c.AcknowledgeLeftovers().Should().BeTrue();
        c.Request([Item(Out1)], "check", 1).Should().Contain("pending");
    }

    // ── watch ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Watch_reports_every_channel_that_changes()
    {
        using var c = Released(Create(), 1, Item(Out1), Item(In1));
        var channels = c.ResolveWatch(null, out string? error);
        error.Should().BeNull();
        channels.Should().ContainSingle().Which.Path.Should().Be(In1);

        int reads = 0;
        _session.IoImageRead = _ => (++reads > 2, null);
        c.Watch(channels, 5000, 0, CancellationToken.None).Should().Contain("\"changed\":true").And.Contain("\"to\":1");
        _session.IoImageRead = _ => (false, null);
        c.Watch(channels, 100, 0, CancellationToken.None).Should().Contain("\"timedOut\":true");
        _session.IoImageRead = _ => (false, "ADS error 6");
        c.Watch(channels, 100, 0, CancellationToken.None).Should().StartWith("[Error]");
    }

    // ── surface ─────────────────────────────────────────────────────────────────

    [Fact]
    public void No_tool_opens_or_extends_the_window_and_only_the_popup_approves()
    {
        string root = SourceRoot();
        foreach (string f in Directory.EnumerateFiles(Path.Combine(root, "Mcp"), "*.cs"))
            Regex.IsMatch(File.ReadAllText(f), @"IoForce\.(Approve|Extend|Deny|AcknowledgeLeftovers)\(").Should().BeFalse(f);

        var approvals = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("IoForce.Approve(", StringComparison.Ordinal)).ToList();
        approvals.Should().ContainSingle().Which.Should().EndWith("ApprovalsView.IoForce.cs");
        string text = File.ReadAllText(approvals[0]);
        text[..text.IndexOf("IoForce.Approve(", StringComparison.Ordinal)].Should().Contain("if (answer == DialogResult.OK)");
    }

    [Fact]
    public void The_release_tool_is_always_allowed_and_not_dispatched()
    {
        ToolCatalog.Find("twincat_io_force_release")!.AlwaysAllowed.Should().BeTrue();
        ToolCatalog.Find("twincat_io_force_set")!.Level.Should().Be(AccessLevel.Runtime);
        string source = File.ReadAllText(Path.Combine(SourceRoot(), "Mcp", "TwinCatMcpTools.IoForce.cs"));
        source.Should().Contain("bridge.IoForce.Release(path), cancellationToken, bypassGate: true");
    }

    [Theory]
    [InlineData("twincat_activate_config", true)]
    [InlineData("twincat_close_project", true)]
    [InlineData("twincat_link_variables", true)]
    [InlineData("twincat_io_force_set", false)]
    [InlineData("twincat_io_force_release", false)]
    [InlineData("twincat_xae_dialog_answer", false)]
    [InlineData("twincat_read_ads_variable", false)]
    [InlineData("twincat_stop", false)]
    public void An_active_force_refuses_changing_tools(string tool, bool blocked) =>
        McpBridge.IoForceBlocks(ToolCatalog.Find(tool)).Should().Be(blocked);

    [Fact]
    public void The_popup_releases_only_after_both_statements()
    {
        using var c = Create();
        c.Request([Item(Out1, "Y1"), Item(In1)], "line one\r\nTarget system: fake", 1);
        using var dialog = new IoForceConfirmDialog(c.PendingRequest!, () => true);

        T Find<T>(string name) where T : Control => (T)dialog.Controls.Find(name, true).Single();
        dialog.AcceptButton.Should().BeNull();
        dialog.TopMost.Should().BeTrue();
        dialog.ActiveControl.Should().BeSameAs(Find<Button>("_btnIoForceCancel"));
        var approve = Find<Button>("_btnIoForceApprove");
        approve.Enabled.Should().BeFalse();
        Find<CheckBox>("_chkIoForceClear").Checked = true;
        approve.Enabled.Should().BeFalse();
        Find<CheckBox>("_chkIoForceMoves").Checked = true;
        approve.Enabled.Should().BeTrue();

        string details = Find<TextBox>("_txtIoForceDetails").Text;
        details.Should().Contain(Out1).And.Contain(Target).And.Contain("EL2024-0000-0020").And.Contain("Y1");
        details.Split(Environment.NewLine).Count(l => l.StartsWith("Target system", StringComparison.Ordinal)).Should().Be(1, "a client's text stays on its line");
    }

    [Fact]
    public void Closing_the_host_releases_the_forces()
    {
        var host = new ServerHost(_session, enableTimers: false, new IoForceJournal(JournalPath));
        host.IoForce.RequestRaised += _ => { };
        Released(host.IoForce, 1, Item(Out1)).Set(Out1, "1", null).Should().Contain("\"forced\":true");
        host.Dispose();
        IsForced(Out1).Should().BeFalse();
    }

    private static string SourceRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "src", "PtcXaeMcp.WinForms");
            if (Directory.Exists(p)) return p;
        }
        throw new DirectoryNotFoundException("src/PtcXaeMcp.WinForms not found");
    }
}

using EquipmentSimulator.Core;

namespace EquipmentSimulator.Protocols.Secs;

/// <summary>
/// A simplified GEM (SEMI E30 style) message handler: maps incoming primary
/// messages to replies. This is not a certified or complete GEM
/// implementation: there is no spooling, no equipment constants, no alarm
/// management, no dynamic report definition (S2F33/S2F35) and no
/// control-state model (online/offline, local/remote). See docs/protocols.md.
/// </summary>
public sealed class GemEquipmentHandler
{
    public const string ModelName = "PRK-WHR-SIM";
    public const string SoftwareRevision = "1.0.0";

    /// <summary>Status variable IDs answerable through S1F3.</summary>
    public const uint SvidState = 1, SvidWaferPresent = 2, SvidWaferId = 3, SvidWafersCompleted = 4, SvidSensorBase = 100;

    /// <summary>Report ID used in every S6F11 event report.</summary>
    public const uint StateReportId = 1;

    private readonly EquipmentCommandGateway _gateway;
    private int _dataId;

    public GemEquipmentHandler(EquipmentCommandGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    /// <summary>
    /// Returns the secondary reply for a primary data message, or null when no
    /// reply is due (the W-bit was off and the message is not unknown).
    /// </summary>
    public HsmsMessage? Handle(HsmsMessage primary)
    {
        ArgumentNullException.ThrowIfNull(primary);
        SecsItem? body;
        switch ((primary.Stream, primary.Function))
        {
            case (1, 1): // Are You There
                body = SecsItem.L(SecsItem.A(ModelName), SecsItem.A(SoftwareRevision));
                break;
            case (1, 13): // Establish Communications
                body = SecsItem.L(SecsItem.B(0), SecsItem.L(SecsItem.A(ModelName), SecsItem.A(SoftwareRevision)));
                break;
            case (1, 3): // Selected Equipment Status
                body = StatusReply(primary.Body);
                break;
            case (2, 41): // Host Command Send
                body = HostCommand(primary.Body);
                break;
            case (6, 12): // Event report acknowledge from host: no reply
                return null;
            default:
                // S9F3 unrecognised stream / S9F5 unrecognised function, carrying the 10-byte header (MHEAD).
                var known = primary.Stream is 1 or 2 or 6;
                var header = primary.Encode().AsSpan(4, 10).ToArray();
                return HsmsMessage.Data(9, (byte)(known ? 5 : 3), false, primary.SystemBytes, SecsItem.B(header), primary.SessionId);
        }

        return primary.ReplyExpected
            ? HsmsMessage.Data(primary.Stream, (byte)(primary.Function + 1), false, primary.SystemBytes, body, primary.SessionId)
            : null;
    }

    /// <summary>Builds the S6F11 event report for an equipment event: DATAID, CEID, one report with state, wafer id and counts.</summary>
    public HsmsMessage BuildEventReport(EquipmentEvent e, uint systemBytes)
    {
        ArgumentNullException.ThrowIfNull(e);
        var body = SecsItem.L(
            SecsItem.U4((uint)Interlocked.Increment(ref _dataId)),
            SecsItem.U4(e.CollectionEventId),
            SecsItem.L(SecsItem.L(
                SecsItem.U4(StateReportId),
                SecsItem.L(SecsItem.A(e.FromState.ToString()), SecsItem.A(e.ToState.ToString()), SecsItem.A(e.WaferId ?? string.Empty), SecsItem.A(e.TimestampUtc.ToString("O"))))));
        return HsmsMessage.Data(6, 11, true, systemBytes, body);
    }

    private SecsItem StatusReply(SecsItem? request)
    {
        var snapshot = _gateway.Snapshot();
        var svids = request is { Format: SecsFormat.List } ? request.Items : Array.Empty<SecsItem>();
        var values = new List<SecsItem>();
        foreach (var item in svids)
        {
            uint svid;
            try
            {
                svid = item.GetU4();
            }
            catch (InvalidDataException)
            {
                values.Add(SecsItem.L()); // unknown/invalid SVID -> zero-length item, as E5 allows
                continue;
            }

            values.Add(svid switch
            {
                SvidState => SecsItem.A(snapshot.State.ToString()),
                SvidWaferPresent => SecsItem.Bool(snapshot.WaferPresent),
                SvidWaferId => SecsItem.A(snapshot.WaferId ?? string.Empty),
                SvidWafersCompleted => SecsItem.U4((uint)snapshot.WafersCompleted),
                >= SvidSensorBase when svid - SvidSensorBase < snapshot.Sensors.Count => SecsItem.F8(snapshot.Sensors[(int)(svid - SvidSensorBase)].Value),
                _ => SecsItem.L()
            });
        }

        return SecsItem.L(values.ToArray());
    }

    private SecsItem HostCommand(SecsItem? request)
    {
        // <L[2] <A RCMD> <L[n] <L[2] <A CPNAME> <A CPVAL>>>>
        if (request is not { Format: SecsFormat.List, Items.Count: 2 } || request.Items[0].Format != SecsFormat.Ascii || request.Items[1].Format != SecsFormat.List)
        {
            return SecsItem.L(SecsItem.B(3), SecsItem.L());
        }

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cp in request.Items[1].Items)
        {
            if (cp is { Format: SecsFormat.List, Items.Count: 2 } && cp.Items[0].Format == SecsFormat.Ascii && cp.Items[1].Format == SecsFormat.Ascii)
            {
                parameters[cp.Items[0].GetString()] = cp.Items[1].GetString();
            }
            else
            {
                return SecsItem.L(SecsItem.B(3), SecsItem.L());
            }
        }

        var result = _gateway.Execute(request.Items[0].GetString(), parameters);
        // HCACK: 0 ok, 1 invalid command, 2 cannot perform now, 3 parameter error (SEMI E5 S2F42).
        return SecsItem.L(SecsItem.B((byte)result.Ack), SecsItem.L());
    }
}

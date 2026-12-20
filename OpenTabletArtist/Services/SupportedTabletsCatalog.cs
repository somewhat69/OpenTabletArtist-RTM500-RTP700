using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using OpenTabletDriver.Configurations;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletArtist.Services;

/// <summary>One tablet in OTD's built-in catalog (#155), reduced to the fields the Supported Tablets
/// dialog shows. <see cref="Name"/> matches the name OTD reports for a detected tablet, so the dialog
/// can highlight the connected one. The <c>*Value</c> fields are numeric sort keys behind the formatted
/// display strings; <see cref="Brand"/> (the name's first word) backs the brand filter. <see cref="Status"/>
/// / <see cref="Notes"/> come from OTD's TABLETS.md; <see cref="StatusRank"/> orders best→worst for sorting.</summary>
public sealed record SupportedTablet(
    string Name, string Brand,
    string ActiveArea, string Pressure, string Buttons,
    string Status, string Notes,
    double AreaValue, uint PressureValue, uint ButtonsValue, int StatusRank);

/// <summary>
/// The list of tablets OpenTabletDriver supports, read from the ~339 tablet configs embedded in
/// <c>OpenTabletDriver.Configurations.dll</c> (via <see cref="DeviceConfigurationProvider"/>) — in
/// process, offline, and version-matched to the bundled daemon. Loaded lazily on first use and cached,
/// so opening the dialog repeatedly is instant.
/// </summary>
public static class SupportedTabletsCatalog
{
    private static IReadOnlyList<SupportedTablet>? _cache;

    /// <summary>All supported tablets, sorted by name. Empty if the catalog can't be read.</summary>
    public static IReadOnlyList<SupportedTablet> All => _cache ??= Load();

    private static readonly Lazy<IReadOnlyDictionary<string, bool>> RotationSupport = new(() =>
        BuildPenCapabilityMap(c => c.Specifications?.Pen is { MinRotation: not null, MaxRotation: not null } pen
            && (long)pen.MaxRotation.Value - pen.MinRotation.Value + 1L > 1L));

    private static readonly Lazy<IReadOnlyDictionary<string, bool>> EraserSupport = new(() =>
        BuildPenCapabilityMap(c => ParserNamesSupportReport<IEraserReport>((c.DigitizerIdentifiers ?? [])
            .Select(id => id.ReportParser)) ?? true));

    private static readonly Lazy<IReadOnlyDictionary<string, bool>> TiltSupport = new(() =>
        BuildPenCapabilityMap(c => ParserNamesSupportReport<ITiltReport>((c.DigitizerIdentifiers ?? [])
            .Select(id => id.ReportParser)) ?? true));

    private static readonly Lazy<IReadOnlyDictionary<string, bool>> TouchStripSupport = new(() =>
        BuildPenCapabilityMap(c => (c.DigitizerIdentifiers ?? [])
            .Any(id => IsTouchStripParser(id.ReportParser))));

    /// <summary>Reports whether a built-in tablet configuration has a tail eraser (checked via its OTD report parsers).</summary>
    public static bool TryGetPenEraserSupport(string? tabletName, out bool supported)
    {
        if (string.IsNullOrWhiteSpace(tabletName))
        {
            supported = false;
            return false;
        }
        return EraserSupport.Value.TryGetValue(tabletName, out supported);
    }

    /// <summary>Reports whether a built-in tablet configuration reports pen tilt (checked via its OTD report parsers).</summary>
    public static bool TryGetPenTiltSupport(string? tabletName, out bool supported)
    {
        if (string.IsNullOrWhiteSpace(tabletName))
        {
            supported = false;
            return false;
        }
        return TiltSupport.Value.TryGetValue(tabletName, out supported);
    }

    /// <summary>Determines whether any named OTD report parser constructs an <see cref="IEraserReport"/>. Returns null if no parser resolved.</summary>
    public static bool? ParserNamesSupportEraser(IEnumerable<string?> parserNames) =>
        ParserNamesSupportReport<IEraserReport>(parserNames);

    /// <summary>Determines whether any named OTD report parser constructs a <typeparamref name="TReport"/>. Returns null if no parser resolved.</summary>
    public static bool? ParserNamesSupportReport<TReport>(IEnumerable<string?> parserNames)
    {
        bool resolvedAny = false;
        var visited = new HashSet<Type>();
        foreach (var name in parserNames)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var type = typeof(DeviceConfigurationProvider).Assembly.GetType(name)
                ?? typeof(TabletReportParser).Assembly.GetType(name);
            if (type == null) continue;
            resolvedAny = true;
            if (TypeConstructsReport(type, typeof(TReport), visited)) return true;
        }
        return resolvedAny ? false : null;
    }

    private static bool TypeConstructsReport(Type type, Type targetInterface, HashSet<Type> visited)
    {
        if (!visited.Add(type)) return false;

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (MethodConstructsReport(method, targetInterface, visited)) return true;
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (IsParserLike(field.FieldType) && TypeConstructsReport(field.FieldType, targetInterface, visited))
                return true;
        }

        return type.BaseType is { } baseType && baseType != typeof(object) && TypeConstructsReport(baseType, targetInterface, visited);
    }

    private static bool IsParserLike(Type t) =>
        t.IsClass && !t.IsAbstract && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition().Name.StartsWith("IReportParser", StringComparison.Ordinal));

    private static readonly Lazy<(OpCode[] Single, OpCode[] TwoByte)> IlOpCodes = new(() =>
    {
        var single = new OpCode[256];
        var two = new OpCode[256];
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (f.GetValue(null) is not OpCode op) continue;
            ushort v = unchecked((ushort)op.Value);
            if (v < 0x100) single[v] = op;
            else if ((v & 0xFF00) == 0xFE00) two[v & 0xFF] = op;
        }
        return (single, two);
    });

    private static bool MethodConstructsReport(MethodInfo method, Type targetInterface, HashSet<Type> visited)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il == null || il.Length == 0) return false;
        var module = method.Module;
        var (single, two) = IlOpCodes.Value;
        int i = 0;
        while (i < il.Length)
        {
            OpCode op;
            byte b = il[i++];
            if (b == 0xFE && i < il.Length)
                op = two[il[i++]];
            else
                op = single[b];

            if (op.OperandType == OperandType.InlineSwitch)
            {
                if (i + 4 > il.Length) break;
                int count = BitConverter.ToInt32(il, i);
                i += 4 + count * 4;
                continue;
            }

            int operandSize = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI
                    or OperandType.InlineMethod or OperandType.InlineSig or OperandType.InlineString
                    or OperandType.InlineTok or OperandType.InlineType or OperandType.ShortInlineR => 4,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                _ => -1,
            };
            if (operandSize < 0 || i + operandSize > il.Length) break;

            if ((op == OpCodes.Newobj || op == OpCodes.Initobj || op == OpCodes.Call || op == OpCodes.Callvirt) && operandSize == 4)
            {
                int token = BitConverter.ToInt32(il, i);
                try
                {
                    if (op == OpCodes.Initobj)
                    {
                        var t = module.ResolveType(token);
                        if (targetInterface.IsAssignableFrom(t)) return true;
                    }
                    else
                    {
                        var mb = module.ResolveMethod(token);
                        if (op == OpCodes.Newobj && mb?.DeclaringType is { } dt && targetInterface.IsAssignableFrom(dt))
                            return true;
                        if (mb is MethodInfo sub && sub.DeclaringType == method.DeclaringType && MethodConstructsReport(sub, targetInterface, visited))
                            return true;
                    }
                }
                catch { /* ignore unresolvable generic tokens */ }
            }
            i += operandSize;
        }
        return false;
    }

    private static bool IsTouchStripParser(string? parser) =>
        !string.IsNullOrEmpty(parser)
        && (parser.Contains("TouchStrip", StringComparison.OrdinalIgnoreCase)
            || parser.Contains("InspiroyReportParser", StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyDictionary<string, bool> BuildPenCapabilityMap(Func<TabletConfiguration, bool> selector)
    {
        var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var c in new DeviceConfigurationProvider().TabletConfigurations)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Name)) continue;
                map[c.Name] = selector(c);
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug("Couldn't read tablet capabilities from embedded configurations.", ex);
        }
        return map;
    }

    /// <summary>Reports whether a built-in tablet configuration declares a barrel-rotation sensor.</summary>
    public static bool TryGetPenRotationSupport(string? tabletName, out bool supported)
    {
        if (string.IsNullOrWhiteSpace(tabletName))
        {
            supported = false;
            return false;
        }
        return RotationSupport.Value.TryGetValue(tabletName, out supported);
    }

    /// <summary>Reports whether a built-in tablet configuration uses a touch strip rather than a wheel.</summary>
    public static bool TryGetUsesTouchStrip(string? tabletName, out bool usesTouchStrip)
    {
        if (string.IsNullOrWhiteSpace(tabletName))
        {
            usesTouchStrip = false;
            return false;
        }
        return TouchStripSupport.Value.TryGetValue(tabletName, out usesTouchStrip);
    }

    private static IReadOnlyList<SupportedTablet> Load()
    {
        var support = LoadSupportTable();
        try
        {
            return new DeviceConfigurationProvider().TabletConfigurations
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.Name))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Select(c => Map(c, support))
                .ToList();
        }
        catch
        {
            return Array.Empty<SupportedTablet>();
        }
    }

    private static readonly Lazy<HashSet<(int Vendor, int Product)>> DeviceIds = new(() =>
    {
        var ids = new HashSet<(int, int)>();
        try
        {
            foreach (var config in new DeviceConfigurationProvider().TabletConfigurations)
                foreach (var id in config.DigitizerIdentifiers ?? [])
                    ids.Add((id.VendorID, id.ProductID));
        }
        catch (Exception ex)
        {
            // A catalog we can't read means "we don't know", not "no tablet exists" — every caller
            // treats an empty set as no answer.
            AppLog.Debug("Couldn't read tablet device ids from the embedded configurations.", ex);
        }
        return ids;
    });

    /// <summary>
    /// True when this USB vendor/product pair is a tablet OpenTabletDriver has a configuration for.
    /// Lets OTA tell "no tablet is plugged in" apart from "a tablet is plugged in and the daemon can't
    /// open it" — on macOS the second is what a missing Input Monitoring grant looks like.
    /// </summary>
    public static bool IsSupportedDevice(int vendorId, int productId) =>
        DeviceIds.Value.Contains((vendorId, productId));

    private static SupportedTablet Map(TabletConfiguration c, IReadOnlyDictionary<string, (string Status, string Notes)> support)
    {
        var digitizer = c.Specifications?.Digitizer;
        bool hasArea = digitizer is { Width: > 0, Height: > 0 };
        string area = hasArea ? $"{digitizer!.Width:0} × {digitizer.Height:0} mm" : "—";
        double areaValue = hasArea ? digitizer!.Width * digitizer.Height : 0;

        uint maxPressure = c.Specifications?.Pen?.MaxPressure ?? 0;
        string pressure = maxPressure > 0 ? maxPressure.ToString() : "—";

        uint buttons = c.Specifications?.AuxiliaryButtons?.ButtonCount ?? 0;

        support.TryGetValue(c.Name, out var sn);
        string status = sn.Status ?? "";
        string notes = sn.Notes ?? "";

        return new SupportedTablet(c.Name, Brand(c.Name), area, pressure, buttons.ToString(),
            status, notes, areaValue, maxPressure, buttons, StatusRank(status));
    }

    // Best → worst, so a Status sort surfaces fully-supported tablets first; unknown sorts last.
    // "Questionable" is OpenTabletDriver 0.6.8's word for a config whose behaviour nobody has verified (it
    // replaced "Incomplete"); it sorts with the unknown, after Missing Features, and shows in the neutral pill.
    private static int StatusRank(string status) => status switch
    {
        "Supported" => 0,
        "Has Quirks" => 1,
        "Missing Features" => 2,
        "Questionable" => 3,
        _ => 3,
    };

    // Parse OTD's TABLETS.md (a "| Tablet | Status | Notes |" markdown table, embedded at build) into a
    // name → (status, notes) map. Best-effort: any parse trouble just yields an empty map (no status shown).
    private static IReadOnlyDictionary<string, (string Status, string Notes)> LoadSupportTable()
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var asm = typeof(SupportedTabletsCatalog).Assembly;
            using var stream = asm.GetManifestResourceStream("OpenTabletArtist.TABLETS.md");
            if (stream == null) return map;

            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!line.TrimStart().StartsWith("|")) continue;

                var cells = line.Split('|');           // [0] is empty (before the first pipe)
                if (cells.Length < 3) continue;

                var name = cells[1].Trim();
                var status = cells[2].Trim();
                if (name.Length == 0) continue;
                if (name.Equals("Tablet", StringComparison.OrdinalIgnoreCase)) continue;   // header row
                if (IsSeparator(name) || IsSeparator(status)) continue;                     // |---|:--:|---|

                // Notes can contain nothing (empty cell / no trailing pipe); join any remaining cells back.
                var notes = cells.Length > 3 ? string.Join("|", cells.Skip(3)).Trim() : "";
                map[name] = (status, notes);
            }
        }
        catch { /* leave the map empty; the dialog simply shows no status/notes */ }
        return map;
    }

    private static bool IsSeparator(string cell) =>
        cell.Length > 0 && cell.All(ch => ch is '-' or ':' or ' ');

    // Brand = the name's first word (OTD config names lead with the manufacturer: "Wacom …", "XP-Pen …",
    // "Huion …"). There's no first-class Manufacturer field on the config, and this is reliable in practice.
    private static string Brand(string name)
    {
        var first = name.Split(' ', 2, StringSplitOptions.TrimEntries)[0];
        return string.IsNullOrEmpty(first) ? name : first;
    }
}

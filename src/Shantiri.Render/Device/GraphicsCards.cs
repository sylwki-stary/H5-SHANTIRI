using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Shantiri.Core;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Device;

/// <summary>
/// Karty graficzne w komputerze. Pełną listę z pamięcią zna DXGI, a rysować można na tych, które podaje Direct3D 9, czyli na kartach z monitorem.
/// Numery metod i układ opisu karty są z dxgi.h i d3d9.h.
/// </summary>
internal static unsafe partial class GraphicsCards
{
    private const string PreferencePath = @"Software\Microsoft\DirectX\UserGpuPreferences", PreferenceName = "GpuPreference";

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid id, out nint factory);

    /// <param name="Adapter">Numer karty w Direct3D 9 albo null, gdy teraz nie da się na niej rysować.</param>
    internal sealed record Entry(GraphicsCard Card, int? Adapter);

    /// <summary>Od najmocniejszej, a za taką uznaje tę, która ma najwięcej własnej pamięci.</summary>
    public static IReadOnlyList<Entry> Find()
    {
        try
        {
            var adapters = FindAdapters();
            return [.. Read().Select(card => new Entry(new(card.Id, card.Name, card.Memory, adapters.ContainsKey(card.Luid)), adapters.TryGetValue(card.Luid, out var adapter) ? adapter : null))
                .OrderByDescending(entry => entry.Card.Memory)];
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return [];
        }
    }

    /// <summary>Numery kart w kolejności, w jakiej warto je próbować. Zero, czyli karta głównego monitora, jest zawsze.</summary>
    internal static IReadOnlyList<int> Order(IReadOnlyList<Entry> cards, string? wanted) =>
        [.. cards.OrderByDescending(entry => entry.Card.Id == wanted).Select(entry => entry.Adapter).OfType<int>().Append(0).Distinct()];

    /// <summary>Jak powiedzieć Windows o wyborze: 2 to karta najwydajniejsza, a 1 najoszczędniejsza. Null, gdy nie ma z czego wybierać.</summary>
    internal static int? FindPreference(IReadOnlyList<Entry> cards, string id) =>
        cards.Count < 2 ? null : cards[0].Card.Id == id ? 2 : cards[^1].Card.Id == id ? 1 : null;

    /// <summary>Zmienia w zapisie Windows sam wybór karty, a inne ustawienia grafiki tego programu zostawia.</summary>
    /// <returns>Null, gdy nic nie zostało.</returns>
    internal static string? ChangePreference(string? saved, int? preference)
    {
        var kept = (saved ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Where(entry => !entry.StartsWith(PreferenceName + "=", StringComparison.OrdinalIgnoreCase));
        var text = string.Concat(kept.Concat(preference is { } value ? [$"{PreferenceName}={value}"] : []).Select(entry => entry + ";"));
        return text.Length == 0 ? null : text;
    }

    /// <summary>To samo miejsce, w którym zapisują to ustawienia Windows: System, Ekran, Grafika.</summary>
    [SupportedOSPlatform("windows")]
    public static void SavePreference(string program, int? preference)
    {
        using var key = Registry.CurrentUser.CreateSubKey(PreferencePath);
        if (ChangePreference(key.GetValue(program) as string, preference) is { } text)
            key.SetValue(program, text);
        else
            key.DeleteValue(program, throwOnMissingValue: false);
    }

    private static Dictionary<long, int> FindAdapters()
    {
        var found = new Dictionary<long, int>();
        if (Direct3DCreate9Ex(SdkVersion, out var pointer) < 0)
            return found;
        using var direct3D = new ComObject(pointer);
        var count = ((delegate* unmanaged[Stdcall]<nint, uint>)direct3D.Method(4))(direct3D.Pointer);
        for (var adapter = 0; adapter < count; adapter++)
        {
            long luid;
            // Karta z kilkoma monitorami jest na liście kilka razy.
            if (((delegate* unmanaged[Stdcall]<nint, uint, long*, int>)direct3D.Method(21))(direct3D.Pointer, (uint)adapter, &luid) >= 0)
                found.TryAdd(luid, adapter);
        }
        return found;
    }

    private static List<(string Id, string Name, long Memory, long Luid)> Read()
    {
        // DXGI_ADAPTER_DESC1 w programie 64-bitowym: nazwa, cztery numery, trzy wielkości pamięci, LUID i znaczniki.
        const int size = 312, nameLength = 128, vendor = 256, device = 260, subsystem = 264, memory = 272, luid = 296, flags = 304, software = 2;
        var found = new List<(string Id, string Name, long Memory, long Luid)>();
        if (CreateDXGIFactory1(new("770aae78-f26f-4dba-a829-253c83d1b387"), out var pointer) < 0)
            return found;
        using var factory = new ComObject(pointer);
        nint item;
        var text = stackalloc byte[size];
        for (var number = 0u; ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)factory.Method(12))(factory.Pointer, number, &item) >= 0; number++)
        {
            using var adapter = new ComObject(item);
            if (((delegate* unmanaged[Stdcall]<nint, void*, int>)adapter.Method(10))(adapter.Pointer, text) < 0 || (*(int*)(text + flags) & software) != 0)
                continue;
            var name = new string(new ReadOnlySpan<char>(text, nameLength)).Split('\0')[0].Trim();
            var id = $"{*(uint*)(text + vendor):X4}:{*(uint*)(text + device):X4}:{*(uint*)(text + subsystem):X8}";
            var same = found.Count(card => card.Id.StartsWith(id, StringComparison.Ordinal));
            found.Add((same == 0 ? id : $"{id}#{same + 1}", same == 0 ? name : $"{name} ({same + 1})", *(long*)(text + memory), *(long*)(text + luid)));
        }
        return found;
    }
}

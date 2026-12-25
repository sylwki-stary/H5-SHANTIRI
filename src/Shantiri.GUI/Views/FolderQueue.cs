using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Praca na folderach projektów poza wątkiem okna, zawsze w kolejności zleceń. Kłopoty z dyskiem trafiają do komunikatów.</summary>
internal sealed class FolderQueue(CoreSession session)
{
    private Task _last = Task.CompletedTask;

    /// <returns>Null, gdy się nie udało.</returns>
    public async Task<T?> Run<T>(Func<T> work) where T : class
    {
        var task = Follow(_last, work);
        _last = task;
        var (result, problem) = await task;
        session.Messages.Report("projectfolder", problem is null ? [] : [new(MessageSeverity.Warning, $"Folder projektu nie jest aktualny. {problem}", ViewIds.MapObject)]);
        return result;
    }

    /// <summary>Czeka przed zamknięciem programu, aż pliki trafią na dysk.</summary>
    public void Wait() => _last.Wait(TimeSpan.FromSeconds(20));

    private static async Task<(T? Result, string? Problem)> Follow<T>(Task last, Func<T> work) where T : class
    {
        await last.ConfigureAwait(false); // Nie zgłasza wyjątków, bo łapie je zlecenie niżej.
        return await Task.Run<(T?, string?)>(() =>
        {
            try
            {
                return (work(), null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return (null, e.Message);
            }
        }).ConfigureAwait(false);
    }
}

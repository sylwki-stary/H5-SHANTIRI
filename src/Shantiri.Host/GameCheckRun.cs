using System.Diagnostics;
using System.IO;
using System.Text;
using Shantiri.Core;

namespace Shantiri.Host;

/// <summary>Sprawdzenie plików gry z CHECK_GAME.cmd: bez okna, z wynikiem w plikach. Postęp czyta z pliku skrypt, który program uruchomił.</summary>
internal static class GameCheckRun
{
    /// <param name="output">Folder na wynik. Pliki gry i ustawienia zostają bez zmian.</param>
    /// <param name="game">Folder gry albo null, gdy ma być ten z ustawień programu.</param>
    /// <returns>Kod wyjścia: 0, gdy sprawdzenie doszło do końca, bez względu na to, co znalazło.</returns>
    public static int Run(string output, string? game, IResourceReader reader, IModelRenderer renderer, IAnimator animator, IModelExchange exchange)
    {
        Directory.CreateDirectory(output);
        try
        {
            game ??= new SettingsStore(Path.Combine(AppContext.BaseDirectory, "Data")).Load(out _).GameFolder;
            var folder = GameFolder.Check(game ?? throw new InvalidDataException("W programie nie wskazano folderu gry. Wskaż go w ustawieniach albo podaj po nazwie polecenia."));
            if (folder.Problem is { } problem)
                throw new InvalidDataException(problem);

            var start = Stopwatch.GetTimestamp();
            var progress = new ProgressFile(Path.Combine(output, "progress.txt"));
            progress.Write("Spis plikow i powiazan...");
            var library = reader.Load(folder, default).WithLinks(default);
            var result = new GameCheck(library, renderer, animator, exchange).Run(progress);
            // Notatnik i Windows PowerShell rozpoznają polskie znaki po znaczniku na początku.
            File.WriteAllText(Path.Combine(output, "raport.txt"), GameCheckReport.CreateSummary(result, library, Stopwatch.GetElapsedTime(start)), Encoding.UTF8);
            File.WriteAllText(Path.Combine(output, "wszystko.txt"), GameCheckReport.CreateList(result), Encoding.UTF8);
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(output, "error.txt"), e is InvalidDataException ? e.Message : e.ToString(), Encoding.UTF8);
            return 1;
        }
    }

    /// <summary>Zapisuje postęp najwyżej dwa razy na sekundę.</summary>
    private sealed class ProgressFile(string path) : IProgress<GameCheckProgress>
    {
        private readonly Lock _lock = new();
        private long _written;

        public void Report(GameCheckProgress value)
        {
            if (!_lock.TryEnter())
                return;
            try
            {
                if (Stopwatch.GetElapsedTime(_written).TotalSeconds < 0.5)
                    return;
                _written = Stopwatch.GetTimestamp();
                Write($"{100L * value.Done / value.Count}%  {value.Done} z {value.Count} plikow, uwag: {value.Findings}");
            }
            finally
            {
                _lock.Exit();
            }
        }

        // Skrypt może właśnie czytać ten plik. Następny zapis i tak będzie nowszy.
        public void Write(string text)
        {
            try
            {
                File.WriteAllText(path, text);
            }
            catch (IOException)
            {
            }
        }
    }
}

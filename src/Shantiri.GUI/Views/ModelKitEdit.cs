using System.IO;
using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zmiana samej części: kawałki do usunięcia albo wydzielenia, materiał, własna tekstura. Do tego proporcje całej jednostki.</summary>
internal sealed partial class ModelKitModel
{
    private readonly Vector3 _markColor;

    // Kawałki

    private PartKey? _markedPart; // Której części dotyczy zaznaczenie.
    private HashSet<int> _marked = [];
    private PartPiece? _piece;
    private bool? _strokeAdds; // Czy trwające pociągnięcie pędzla zaznacza, czy odznacza.
    private int _marking;
    private bool _isCutting;

    /// <summary>Kliknięcie modelu zaznacza kawałek części.</summary>
    public bool IsMarking => HasPartTabs && PartTab == 4 && (IsOriginalShown || CanPlace);
    public bool ShowsPieces => IsMarking;
    public string PiecesHint => HasPartTabs && PartTab == 4 && !IsMarking ? "Załóż tę część, żeby wskazać na modelu jej kawałki." : "";

    public PieceReach Reach
    {
        get;
        private set
        {
            field = value;
            Refresh();
        }
    }

    public bool IsPieceReach { get => Reach == PieceReach.Piece; set => Choose(value, PieceReach.Piece); }
    public bool IsMaterialReach { get => Reach == PieceReach.Material; set => Choose(value, PieceReach.Material); }
    public bool IsBrushReach { get => Reach == PieceReach.Brush; set => Choose(value, PieceReach.Brush); }

    private void Choose(bool isChosen, PieceReach reach)
    {
        if (isChosen && reach != Reach)
            Reach = reach;
    }

    private string MarkHint => IsBrushing ? "Lewy przycisk zaznacza trójkąty, a zaczęty na zaznaczonych je odznacza. Prawy obraca, środkowy przesuwa, kółko zbliża."
        : "Kliknij kawałek części, żeby go zaznaczyć. Drugie kliknięcie go odznacza.";

    public string MarkText => _marked.Count == 0 ? "Nic nie zaznaczono. Kliknij na modelu to, co ma zniknąć albo stać się dodatkiem."
        : $"Zaznaczono {ResourceText.Count(_marked.Count, "trójkąt", "trójkąty", "trójkątów")}{(_piece is { } piece ? $" z {piece.Total:N0}" : "")}.";

    public string MarkWarning => _marked.Count == 0 || _piece is not { } piece ? ""
        : piece.Triangles.Count >= piece.Total ? $"To jest cała część. Żeby jej nie było, {(_slot is null ? "zdejmij ten dodatek" : "wybierz na liście „Puste”")}."
        : piece.IsJoined ? "Ten kawałek jest zrośnięty z resztą części, więc zostanie po nim dziura. Zakryj ją dodatkiem albo zaznacz mniej." : "";

    public string PiecesNote => IsOriginalShown ? CopyNote : "Część zmienia się we wszystkich wariantach, które jej używają. Usunięte kawałki można przywrócić.";

    public bool HasMarks => IsMarking && _marked.Count > 0 && !_isCutting;
    public bool CanCut => HasMarks && _piece is { } piece && piece.Triangles.Count < piece.Total;
    public bool CanRestorePieces => IsMarking && !_isCutting && ShownPart is { Removed.Length: > 0 };

    private KitMark? CreateMark() => IsMarking && _marked.Count > 0 && _markedPart == ShownKey ? new(_slot, ShownPart?.Id, _marked, _markColor) : null;

    private async void Mark(KitView view, int number, int triangle)
    {
        if (_isCutting || ShownKey is not { } key)
            return;
        var (workshop, reach, brush) = (key.Workshop, Reach, Brush);
        var kit = OpenShown(out var part);
        _markedPart = key;
        try
        {
            if (reach == PieceReach.Brush)
            {
                // Pędzel ma nadążać za myszą. Pierwszy trójkąt decyduje, czy całe pociągnięcie zaznacza, czy odznacza.
                _strokeAdds ??= !_marked.Contains(view.Pieces[number].Numbers[triangle]);
                Put(workshop.FindPiece(kit, part.Id, view, number, triangle, reach, brush), _strokeAdds.Value);
                return;
            }
            var found = await Task.Run(() => workshop.FindPiece(kit, part.Id, view, number, triangle, reach));
            if (_markedPart != key || ShownKey != key || !IsMarking)
                return;
            Put(found, !_marked.Contains(view.Pieces[number].Numbers[triangle]));
            CheckMarks();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }

        void Put(IReadOnlySet<int> triangles, bool adds)
        {
            HashSet<int> marked = [.. _marked]; // Poprzedni zbiór może jeszcze czytać podgląd.
            if (adds)
                marked.UnionWith(triangles);
            else
                marked.ExceptWith(triangles);
            if (marked.Count == _marked.Count)
                return;
            (_marked, _piece) = (marked, null);
            Player.Pause();
            ShowView();
            ShowMarks();
        }
    }

    /// <summary>Sprawdza w tle, co będzie po usunięciu zaznaczonych kawałków.</summary>
    private async void CheckMarks()
    {
        var marking = ++_marking;
        if (_marked.Count == 0 || _markedPart is not { } key || ShownKey != key)
            return;
        var (kit, marked) = (OpenShown(out var part), _marked);
        try
        {
            var piece = await Task.Run(() => key.Workshop.CheckPiece(kit, part.Id, marked));
            if (marking != _marking || _marked != marked)
                return;
            _piece = piece;
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
        ShowMarks();
    }

    /// <summary>Koniec pociągnięcia pędzla.</summary>
    private void EndMarking()
    {
        if (_strokeAdds is null)
            return;
        _strokeAdds = null;
        CheckMarks();
    }

    public void ClearMarks()
    {
        (_marked, _piece, _markedPart, _strokeAdds) = ([], null, null, null);
        ShowView();
        ShowMarks();
    }

    /// <summary>Zaznaczenie dotyczy jednej części, więc znika razem z jej wyborem.</summary>
    private void ForgetMarks()
    {
        if (_marked.Count > 0 && ShownKey is var key && key != _markedPart)
            ClearMarks();
    }

    private void ShowMarks()
    {
        foreach (var name in new[] { nameof(MarkText), nameof(MarkWarning), nameof(HasMarks), nameof(CanCut), nameof(CanRestorePieces) })
            PropertyChanged?.Invoke(this, new(name));
    }

    public void RemoveMarked()
    {
        var marked = _marked;
        Cut((workshop, kit, part) => (workshop.RemovePiece(kit, part.Id, marked), null));
    }

    /// <summary>Robi z zaznaczonych kawałków dodatek i od razu go zakłada, więc model wygląda tak samo jak przedtem.</summary>
    public void DetachMarked()
    {
        var (name, marked) = ($"{PartName}, kawałek", _marked);
        Cut((workshop, kit, part) => (workshop.DetachPiece(kit, part.Id, marked, name, out var addition), addition));
    }

    private async void Cut(Func<IModelWorkshop, ModelKit, KitPart, (ModelKit Kit, KitPart? Addition)> change)
    {
        if (CanCut)
            await Edit(change);
    }

    public async void RestorePieces()
    {
        if (CanRestorePieces)
            await Edit((workshop, kit, part) => (workshop.RestorePieces(kit, part.Id), null));
    }

    /// <summary>Zmienia siatkę zaznaczonej części jednym krokiem. Część z gry zostaje bez zmian, a zmienia się jej kopia.</summary>
    private async Task Edit(Func<IModelWorkshop, ModelKit, KitPart, (ModelKit Kit, KitPart? Addition)> change)
    {
        if (ShownKey is not { } key)
            return;
        EndStroke();
        (_isCutting, Result, HasFailed) = (true, "", false);
        var (start, slot) = (_kit!, _slot);
        var kit = OpenShown(out var part);
        Refresh();
        try
        {
            var (changed, addition) = await Task.Run(() => change(key.Workshop, kit, part));
            if (_kit != start || _workshop != key.Workshop)
                return; // W tym czasie zmieniło się coś innego.
            var before = KitWork.Read(start);
            var look = slot is null ? start.Look : start.Look.Choose(slot, part.Id);
            _looks.Add(before);
            Change(changed with { Look = addition is null ? look : look.Toggle(addition.Id) });
            ForgetPlaced(before);
            if (addition is not null)
            {
                Select(addition);
                PartTab = 0; // Nowy dodatek najpierw się nazywa i ustawia. Na zakładce kawałków łatwo byłoby go niechcący pociąć.
                Result = $"Kawałek jest teraz dodatkiem „{addition.Name}”. Nazwę zmienisz na górze, a miejsce na zakładce „Położenie”. Innej jednostce dasz go przyciskiem „Weź z innego modelu” w jej zestawie.";
            }
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
        finally
        {
            _isCutting = false;
            ShowRows();
            ShowView();
            Refresh();
        }
    }

    // Materiał

    private (PartKey Part, KitFinish Finish, IReadOnlyList<PartTexture> Textures)? _material;
    private PartKey? _askedMaterial;
    private string? _texture; // Wybrany materiał, gdy część ma ich kilka.

    /// <summary>Po zmianie tekstury suwaki zostają na miejscu, chociaż nowy materiał dopiero się czyta.</summary>
    public bool ShowsMaterial => HasPartTabs && PartTab == 3 && _material is { } known && ShownKey is { } key && known.Part.Workshop == key.Workshop && known.Part.Part == key.Part;
    public IReadOnlyList<PlaceRow> FinishRows { get; }
    public IReadOnlyList<FinishRow> Finishes => FinishRow.All;

    private KitFinish PlainFinish => _material?.Finish ?? new(0, 0, 0, false, 1);
    private KitFinish Finish => (ShownPart?.Finish ?? KitFinish.Original).Over(PlainFinish);

    public bool IsGlowing
    {
        get => Finish.IsGlowing == true;
        set
        {
            if (value != IsGlowing && ShowsMaterial)
                SetFinish(finish => finish with { IsGlowing = value == PlainFinish.IsGlowing ? null : value });
        }
    }

    public bool CanResetFinish => ShownPart is { Finish.IsOriginal: false };
    public string FinishHint => ShowsMaterial && Finish is { Opacity: < 1, Gloss: > 0 } ? "Na przezroczystych częściach gra nie rysuje połysku. Działają na nich tylko odbicia otoczenia." : "";
    private const string CopyNote = "Pierwsza zmiana doda na listę kopię tej części. Dotychczasowa część zostaje na liście bez zmian.";
    public string SharedNote => IsOriginalShown ? CopyNote
        : "Materiał i tekstura są wspólne dla wszystkich wariantów. Drugą wersję tej samej części zrobisz na kopii.";

    private PlaceRow[] CreateFinishRows()
    {
        return
        [
            Create("Połysk", 0, finish => finish.Gloss, (finish, value) => finish with { Gloss = value }),
            Create("Ostrość połysku", 0, finish => finish.Sharpness, (finish, value) => finish with { Sharpness = value }),
            Create("Odbicia otoczenia", 0, finish => finish.Mirror, (finish, value) => finish with { Mirror = value }),
            Create("Krycie", 10, finish => finish.Opacity, (finish, value) => finish with { Opacity = value }),
        ];

        PlaceRow Create(string name, double least, Func<KitFinish, float?> read, Func<KitFinish, float?, KitFinish> write) => new(name, null, "%", least, 100, 1, (least, 100),
            () => (read(Finish) ?? 0) * 100, value =>
            {
                if (!ShowsMaterial)
                    return;
                var next = (float)value / 100;
                Adjust(part => part with { Finish = write(part.Finish, next == read(PlainFinish) ? null : next) });
                _placing.Stop();
                _placing.Start();
            });
    }

    public void UseFinish(FinishRow row)
    {
        if (ShowsMaterial)
            SetFinish(_ => row.Finish);
    }

    public void ResetFinish()
    {
        if (CanResetFinish)
            SetFinish(_ => KitFinish.Original);
    }

    private void SetFinish(Func<KitFinish, KitFinish> change)
    {
        EndPlacing();
        Adjust(part => part with { Finish = change(part.Finish) });
        EndPlacing();
    }

    private void ShowFinish()
    {
        foreach (var row in FinishRows.Concat(ProportionRows))
            row.Refresh();
        foreach (var name in new[] { nameof(IsGlowing), nameof(CanResetFinish), nameof(FinishHint), nameof(CanResetProportions) })
            PropertyChanged?.Invoke(this, new(name));
    }

    /// <summary>Czyta w tle materiał i tekstury zaznaczonej części, gdy są potrzebne.</summary>
    private async void FindMaterial()
    {
        if (ShownKey is not { } key || PartTab != 3 || _askedMaterial == key)
            return;
        _askedMaterial = key;
        var kit = OpenShown(out var part);
        try
        {
            var (finish, textures) = await Task.Run(() => (key.Workshop.FindFinish(kit, part.Id), key.Workshop.FindTextures(kit, part.Id)));
            if (_askedMaterial != key)
                return;
            _material = (key, finish, textures);
            if (textures.All(texture => texture.Material != _texture))
                _texture = textures.FirstOrDefault()?.Material;
            TextureRow[] rows = [.. textures.Select(texture => new TextureRow(texture))];
            Fill(nameof(SelectedTexture), nameof(Textures), () => Textures = rows);
            Refresh();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Brak pliku zgłosi miniatura tej części.
        }
    }

    // Własna tekstura

    private (string Kit, string Part, string? Slot, string Material, string Path, DateTime Time, bool IsLoaded)? _followed; // Plik otwarty w edytorze grafiki.
    private (string? Slot, string? Part, string Text, bool HasFailed)? _note;
    private bool _isReadingTexture;

    public IReadOnlyList<TextureRow> Textures { get; private set; } = [];

    public TextureRow? SelectedTexture
    {
        get => _isFilling ? null : Textures.FirstOrDefault(row => row.Texture.Material == _texture);
        set
        {
            if (_isFilling || value is null || value.Texture.Material == _texture)
                return;
            _texture = value.Texture.Material;
            Refresh();
        }
    }

    public bool HasTextures => ShowsMaterial && Textures.Count > 1;
    public string TextureText => !ShowsMaterial ? "" : SelectedTexture is not { Texture: var texture } ? "Ta część nie ma tekstury, więc nie ma czego zapisać do pliku."
        : $"{texture.Width} × {texture.Height}, {(texture.IsOwn ? "własna" : ShownPart is { File.Length: > 0 } ? "z pliku części" : DescribeBase(_kit))}";
    public bool CanWriteTexture => ShowsMaterial && SelectedTexture is not null && !_isReadingTexture;
    public bool CanResetTexture => CanWriteTexture && SelectedTexture!.Texture.IsOwn;

    /// <summary>Co się stało z plikiem tekstury.</summary>
    public string TextureNote => IsNoted ? _note!.Value.Text : "";
    public bool HasTextureFailed => IsNoted && _note!.Value.HasFailed;
    private bool IsNoted => ShowsMaterial && _note is { } note && note.Slot == _slot && note.Part == ShownPart?.Id;
    public string? TexturePath => _followed is { } followed && IsFollowed(followed.Kit, followed.Part, followed.Slot) ? followed.Path : null;
    /// <summary>Folder, od którego zaczyna się szukanie obrazu. Pusty oznacza ostatnio używany.</summary>
    public string TextureFolder => Path.GetDirectoryName(TexturePath) is { } folder ? folder : _kit is not null && Directory.Exists(ExportFolder) ? ExportFolder : "";
    public bool HasTexturePath => ShowsMaterial && TexturePath is not null;

    /// <summary>Zapisuje teksturę taką, jaką widać na modelu, razem ze zmienionymi kolorami. Wcześniejszych plików nie zastępuje.</summary>
    public async void WriteTexture()
    {
        if (!CanWriteTexture || ShownKey is not { } key)
            return;
        var (material, folder, name) = (_texture!, ExportFolder, ModelKitStore.Clean(Textures.Count > 1 ? $"{PartName}, {_texture}" : PartName, "Tekstura"));
        var kit = OpenShown(out var part);
        await UseTexture(async () =>
        {
            var path = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                var free = Path.Combine(folder, $"{name}.png");
                for (var number = 2; File.Exists(free); number++)
                    free = Path.Combine(folder, $"{name} {number}.png");
                File.WriteAllBytes(free, key.Workshop.WriteTexture(kit, part.Id, material));
                return free;
            });
            _followed = (kit.Folder, ShownPart?.Id ?? "", _slot, material, path, File.GetLastWriteTimeUtc(path), false);
            return $"Zapisano {Path.GetFileName(path)}. Zmień ten plik w swoim programie i zapisz go w tym samym miejscu. Gdy wrócisz do tego okna, zmiana sama pojawi się na modelu.";
        });
    }

    /// <summary>Zakłada na część obraz z pliku.</summary>
    public async void ReadTexture(string path)
    {
        if (CanWriteTexture && ShownKey is { } key)
            await PutTexture(key, _texture!, path, keepsDyes: false);
    }

    public void ResetTexture()
    {
        if (!CanResetTexture)
            return;
        (_followed, _note) = (null, null);
        var material = _texture;
        Edit(part => part with { Textures = [.. part.Textures.Where(texture => texture.Material != material)] });
    }

    private void Edit(Func<KitPart, KitPart> change)
    {
        EndPlacing();
        Adjust(change);
        EndPlacing();
    }

    /// <summary>Po powrocie z edytora grafiki czyta plik jeszcze raz, jeśli się zmienił.</summary>
    private async void FollowTexture()
    {
        if (_followed is not { } followed || _isReadingTexture || !IsReady || followed.Kit != _kit!.Folder || !File.Exists(followed.Path) || File.GetLastWriteTimeUtc(followed.Path) == followed.Time)
            return;
        // Zmiana innej części niż zaznaczona byłaby niespodzianką. Tamten plik przeczyta się przy powrocie do okna, gdy będzie zaznaczona jego część.
        if (IsFollowed(followed.Kit, followed.Part, followed.Slot) && ShownKey is { } key)
            await PutTexture(key, followed.Material, followed.Path, followed.IsLoaded);
    }

    /// <summary>Plik zapisany z części z gry pasuje też do jej kopii, która mogła powstać później.</summary>
    private bool IsFollowed(string kit, string part, string? slot) =>
        kit == _kit?.Folder && slot == _slot && (part == (ShownPart?.Id ?? "") || part.Length == 0 && ShownPart is { IsPainted: true });

    /// <param name="keepsDyes">Kolory zmieniono już po wczytaniu tego pliku, więc nie ma ich w obrazie.</param>
    private async Task PutTexture(PartKey key, string material, string path, bool keepsDyes)
    {
        var kit = OpenShown(out var source);
        await UseTexture(async () =>
        {
            var time = File.GetLastWriteTimeUtc(path);
            // Obraz ma już zmienione kolory, malowanie i naklejki. Inne tekstury tej części też muszą je wtedy dostać na stałe, bo są wspólne dla całej części.
            var baked = !keepsDyes && (source.Dyes.Count > 0 || source.HasLayers);
            var contents = await Task.Run(() => (((string Material, byte[] Content)[])
            [
                (material, key.Workshop.ReadTexture(File.ReadAllBytes(path))),
                .. !baked ? [] : key.Workshop.FindTextures(kit, source.Id).Where(texture => texture.Material != material).Select(texture => (texture.Material, key.Workshop.WriteTexture(kit, source.Id, texture.Material))),
            ]));
            if (ShownKey != key)
                return "";
            KitTexture[] textures = [.. contents.Select(content => _session.Kits.AddTexture(_kit!, content.Material, content.Content))];
            Edit(part => part with { Textures = [.. part.Textures.Where(known => textures.All(texture => texture.Material != known.Material)), .. textures],
                Dyes = baked ? [] : part.Dyes, Paint = baked ? [] : part.Paint, Decals = baked ? [] : part.Decals });
            _followed = (_kit!.Folder, ShownPart!.Id, _slot, material, path, time, true);
            return $"Na modelu jest obraz z pliku {Path.GetFileName(path)}. Gdy go jeszcze zmienisz, program sam to zauważy.";
        });
    }

    /// <summary>Praca z plikiem tekstury. Druga nie zacznie się, dopóki trwa pierwsza.</summary>
    private async Task UseTexture(Func<Task<string>> work)
    {
        (_isReadingTexture, _note) = (true, null);
        Refresh();
        try
        {
            var text = await work();
            _note = (_slot, ShownPart?.Id, text, false);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            _note = (_slot, ShownPart?.Id, e.Message, true);
        }
        _isReadingTexture = false;
        Refresh();
    }

    // Proporcje

    private readonly (Func<KitRegions, bool> IsKnown, PlaceRow Row)[] _proportions;

    public IReadOnlyList<PlaceRow> ProportionRows { get; private set; } = [];
    public bool HasProportions => IsReady && ProportionRows.Count > 0;
    public bool CanResetProportions => IsReady && !_kit!.Look.Proportions.IsOriginal;

    /// <summary>Widać suwaki proporcji.</summary>
    public bool IsShaping
    {
        get => field && HasProportions;
        set
        {
            field = value;
            Refresh();
        }
    }

    private KitProportions Proportions => _kit?.Look.Proportions ?? KitProportions.Original;

    private (Func<KitRegions, bool>, PlaceRow)[] CreateProportions()
    {
        return
        [
            (regions => regions.Head, Create("Wielkość głowy", 70, 150, shape => shape.Head, (shape, value) => shape with { Head = value })),
            (regions => regions.Shoulders, Create("Szerokość barków", 80, 130, shape => shape.Shoulders, (shape, value) => shape with { Shoulders = value })),
            (regions => regions.Arms, Create("Grubość rąk", 70, 160, shape => shape.Arms, (shape, value) => shape with { Arms = value })),
            (regions => regions.Hands, Create("Wielkość dłoni", 70, 160, shape => shape.Hands, (shape, value) => shape with { Hands = value })),
            (regions => regions.Torso, Create("Grubość tułowia", 80, 140, shape => shape.Torso, (shape, value) => shape with { Torso = value })),
            (regions => regions.Legs, Create("Grubość nóg", 80, 140, shape => shape.Legs, (shape, value) => shape with { Legs = value })),
        ];

        // Zakres suwaka kończy się tam, gdzie kształt jeszcze się nie łamie, więc nie można też wpisać więcej.
        PlaceRow Create(string name, double least, double most, Func<KitProportions, float> read, Func<KitProportions, float, KitProportions> write) => new(name, null, "%", least, most, 1, (least, most),
            () => read(Proportions) * 100, value => Shape(write(Proportions, (float)value / 100)));
    }

    private PlaceRow[] ChooseProportions(KitRegions regions) => [.. _proportions.Where(row => row.IsKnown(regions)).Select(row => row.Row)];

    /// <summary>Krok zmiany, która jeszcze trwa, tak samo jak przy położeniu części.</summary>
    private void Shape(KitProportions proportions)
    {
        if (!IsReady || proportions == Proportions)
            return;
        _placeStart ??= KitWork.Read(_kit!);
        Change(_kit! with { Look = _kit.Look with { Proportions = proportions } });
        ShowView();
        ShowPlace();
        _placing.Stop();
        _placing.Start();
    }

    public void ResetProportions()
    {
        if (CanResetProportions)
            SetLook(_kit!.Look with { Proportions = KitProportions.Original });
    }
}

/// <summary>Część w stanie, w którym czytano jej kolory, materiał albo kawałki. Zmiana samego położenia go nie zmienia.</summary>
/// <param name="Part">Znacznik własnej części albo opis części z gry.</param>
internal readonly record struct PartKey(IModelWorkshop Workshop, string Part, string? File, IReadOnlyList<KitTexture> Textures, byte[] Removed);

/// <summary>Gotowy materiał.</summary>
internal sealed record FinishRow(string Name, KitFinish Finish)
{
    public static IReadOnlyList<FinishRow> All { get; } =
    [
        new("Matowy", new(0, null, 0, false, 1)),
        new("Skóra", new(0.35f, 0.3f, 0, false, 1)),
        new("Metal", new(1, 0.6f, 0.6f, false, 1)),
        new("Kryształ", new(0, null, 0.6f, false, 0.7f)),
        new("Świecący", new(0, null, 0, true, 1)),
        new("Duch", new(0, null, 0, true, 0.45f)),
    ];

    public override string ToString() => Name;
}

/// <summary>Tekstura części na liście.</summary>
internal sealed record TextureRow(PartTexture Texture)
{
    public override string ToString() => Texture.Material;
}

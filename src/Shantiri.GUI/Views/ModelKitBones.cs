using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Szkielet na podglądzie: zaznaczona kość, to, co się z nią rusza, i podpinanie do niej dodatków.</summary>
internal sealed partial class ModelKitModel
{
    private string? _bone;
    private (IModelWorkshop? Workshop, KitView? View, string? Part) _pointed;
    private IReadOnlyList<BonePoint>? _points;

    /// <summary>Widać szkielet. Wskazywanie kości dla dodatku pokazuje go samo.</summary>
    public bool ShowsBones
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            if (!value)
                _bone = null;
            Refresh();
        }
    }

    /// <summary>Model bez szkieletu, na przykład kamień, nie ma czego pokazać.</summary>
    public bool CanShowBones => IsReady && IsCompose && Bones.Count > 0;

    public IReadOnlyList<BonePoint>? BonePoints
    {
        get
        {
            if (!CanShowBones || !ShowsBones && !IsPickingBone || _workshop is not { } workshop)
                return null;
            var key = (workshop, _view, ShownPart?.Id ?? _slot);
            if (_points is null || _pointed != key)
            {
                IReadOnlySet<string> used = _view is null ? new HashSet<string>() : workshop.FindBones(_view, piece => ShownPart is { } part ? piece.Part == part.Id : _slot is not null && piece.Slot == _slot);
                (_pointed, _points) = (key, [.. workshop.Skeleton.Select((bone, number) => new BonePoint(Bones[number].Name, bone.Parent, bone.Place, bone.IsFree, used.Contains(bone.Name)))]);
            }
            return _points;
        }
    }

    public int? ChosenBone => HasBone ? Bones.Index().First(bone => bone.Item.Id == _bone).Index : null;
    public bool HasBone => IsReady && IsCompose && _bone is not null;

    public MotionBone? BoneInView
    {
        get => HasBone ? Bones.First(bone => bone.Id == _bone) : null;
        set
        {
            if (value is not null && HasBone && value.Id != _bone)
                ChooseBone(value.Id);
        }
    }

    /// <summary>Co się rusza z zaznaczoną kością.</summary>
    public string BoneText
    {
        get
        {
            if (!HasBone || _view is null || _workshop is not { } workshop || _kit is not { } kit)
                return "";
            string[] names = [.. workshop.FindPieces(_view, _bone!).Select(piece => kit.FindPart(piece.Part)?.Name ?? kit.Slots.FirstOrDefault(slot => slot.Id == piece.Slot)?.Name).OfType<string>().Distinct()];
            var bone = workshop.Skeleton[ChosenBone!.Value];
            var parent = bone.Parent < 0 ? "" : $" Sama idzie za kością: {BoneNames.Describe(workshop.Bones[bone.Parent], workshop.Bones)}.";
            return (names.Length > 0 ? $"Rusza się z nią: {string.Join(", ", names.Select(name => $"„{name}”"))}." : bone.IsFree ? "Nic się z nią teraz nie rusza. Model z gry też jej nie używa, więc to wolny zaczep." : "Nic się z nią teraz nie rusza.") + parent;
        }
    }

    private bool IsAttached => ShownPart?.Motion is { Kind: KitMotionKind.Bone } motion && motion.Bone == _bone;
    public bool CanAttach => HasBone && HasAddition && !IsAttached;
    public bool CanBring => HasBone && HasAddition;
    public string AttachText => !HasBone ? "" : !HasAddition ? "Zaznacz dodatek na modelu albo na liście, żeby go tu podpiąć. Część główna rusza się zawsze z kośćmi ciała."
        : IsAttached ? $"Dodatek „{ShownPart!.Name}” jest już podpięty do tej kości." : $"Zaznaczony dodatek: „{ShownPart!.Name}”.";

    /// <summary>Kość o nazwie, która nic nie mówi, na przykład r1, dostaje nazwę najbliższej znanej, za którą idzie.</summary>
    private static string DescribeBone(IModelWorkshop workshop, int number)
    {
        var bone = workshop.Skeleton[number];
        var name = BoneNames.Describe(bone.Name, workshop.Bones);
        for (var parent = bone.Parent; name == bone.Name && parent >= 0; parent = workshop.Skeleton[parent].Parent)
            if (BoneNames.Describe(workshop.Bones[parent], workshop.Bones) is var known && known != workshop.Bones[parent])
                return $"{name}, idzie za: {known}";
        return name;
    }

    /// <summary>Kliknięto kość na podglądzie.</summary>
    public void PickBone(int number)
    {
        if (BonePoints is null || number >= Bones.Count)
            return;
        var bone = Bones[number].Id;
        if (IsPickingBone)
        {
            IsPickingBone = false;
            SetMotion(new(KitMotionKind.Bone, bone));
            return;
        }
        ChooseBone(bone);
    }

    public void ForgetBone() => ChooseBone(null);

    private void ChooseBone(string? bone)
    {
        _bone = bone;
        Refresh();
    }

    /// <summary>Podpina zaznaczony dodatek do zaznaczonej kości i zakłada go, gdy nie jest założony. Wszystko to jedna zmiana.</summary>
    /// <param name="brings">Czy przenieść go też w miejsce kości.</param>
    public async void Attach(bool brings)
    {
        if (!CanBring || _workshop is not { } workshop || ShownPart is not { } part)
            return;
        EndPlacing();
        var (motion, kit) = (new KitMotion(KitMotionKind.Bone, _bone), _kit!);
        var attached = part with { Motion = motion };
        try
        {
            if (brings)
                attached = attached with { Place = await Task.Run(() => workshop.MoveToBone(kit.WithPart(attached), part.Id)) };
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
            return;
        }
        if (_workshop != workshop || _kit?.FindPart(part.Id) != part)
            return; // W tym czasie część się zmieniła.
        _looks.Add(KitWork.Read(_kit));
        PutWork(KitWork.Read(_kit.WithPart(attached) with { Look = _kit.Look.Additions.Contains(part.Id) ? _kit.Look : _kit.Look.Toggle(part.Id) }));
        (Result, HasFailed) = ($"„{part.Name}” rusza się teraz z kością: {Bones.First(bone => bone.Id == motion.Bone).Name}.", false);
        Refresh();
    }

    /// <summary>Dodaje część z pliku jako dodatek przy zaznaczonej kości.</summary>
    public async void AddToBone(string path)
    {
        if (!CanAddFiles || !HasBone || _workshop is not { } workshop || _kit is not { } start)
            return;
        EndPlacing();
        var motion = new KitMotion(KitMotionKind.Bone, _bone);
        (_isAdding, Result, HasFailed) = (true, "Czytam plik.", false);
        Refresh();
        try
        {
            var check = await Task.Run(() => workshop.Check(start, path, null, isPulled: false));
            if (_workshop != workshop || _kit is not { } kit)
                return;
            if (!check.CanAdd)
                throw new InvalidDataException(string.Join(' ', check.Notes.Where(note => note.IsProblem).Select(note => note.Text)));
            kit = _session.Kits.AddPart(kit, Path.GetFileNameWithoutExtension(path).Replace('_', ' '), null, check.Triangles, check.Content, out var part);
            part = part with { Motion = motion };
            Change(kit = kit.WithPart(part)); // Plik jest już w folderze, więc opis zestawu nie może zostać w tyle.
            part = part with { Place = await Task.Run(() => workshop.MoveToBone(kit, part.Id)) };
            kit = kit.WithPart(part);
            part = part with { Group = await Task.Run(() => workshop.GuessGroup(kit, part.Id)) };
            if (_workshop != workshop)
                return;
            Wear(_kit.WithPart(part), part, $"Część „{part.Name}” jest w folderze zestawu i rusza się z kością: {Bones.First(bone => bone.Id == motion.Bone).Name}.");
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"{Path.GetFileName(path)}: {e.Message}");
        }
        finally
        {
            _isAdding = false;
            Refresh();
        }
    }
}

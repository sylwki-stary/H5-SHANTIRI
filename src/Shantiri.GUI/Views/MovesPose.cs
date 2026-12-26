using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Kość na liście tych, które da się ustawić.</summary>
internal sealed record PoseBoneRow(PoseBone Bone, string Name);

/// <summary>Pozy ustawiane ręcznie: wybrana kość, uchwyty na podglądzie i pozy na osi czasu.</summary>
internal sealed partial class MovesModel
{
    private int? _bone;
    private int? _shownPose; // Poza, przy której stał podgląd, gdy ostatnio odświeżono panel.
    private (PosedBone Bone, Matrix4x4 Place, float Time)? _poseDrag; // Stan z chwili złapania uchwytu.
    private MovePose? _copiedPose;
    private IReadOnlyList<BonePoint>? _points;
    private PlaceRow? _blend;

    /// <summary>Na podglądzie widać kości i uchwyty.</summary>
    public bool IsPosing
    {
        get => field && CanPose;
        set
        {
            field = value;
            if (value)
                Player.Pause();
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public bool CanPose => HasMove && _unit!.PoseBones.Count > 0;
    public IReadOnlyList<PoseBoneRow> PoseBones { get; private set; } = [];

    public PoseBoneRow? PoseBone
    {
        get => _isFilling ? null : PoseBones.FirstOrDefault(row => row.Bone.Bone == _bone);
        set
        {
            if (value is not null && value.Bone.Bone != _bone)
                PickBone(value.Bone.Bone);
        }
    }

    public IReadOnlyList<BonePoint>? PosePoints => IsPosing ? _points : null;
    public int? ChosenBone => IsPosing ? _bone : null;
    public bool HasPoseBone => PoseBone is not null;
    public bool CanMoveBone => PoseBone is { Bone.CanMove: true };

    public bool IsMovingBone
    {
        get => field && CanMoveBone;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public bool IsTurningBone
    {
        get => !IsMovingBone;
        set
        {
            if (value)
                IsMovingBone = false;
        }
    }

    /// <summary>Uchwyty stoją przy kości tylko w zatrzymanym ruchu. Obracają wokół jej własnych osi, a przesuwają wzdłuż osi modelu.</summary>
    public PlaceTarget? PoseTarget
    {
        get
        {
            if (!IsPosing || Player.IsPlaying || PoseBone is not { Bone.Bone: var bone } || _unit!.Model.Skeleton!.Bones[bone] is not { } known || !Matrix4x4.Invert(known.InverseBind, out var place))
                return null;
            var center = place.Translation;
            place.Translation = default;
            return new(IsMovingBone ? PlaceTool.Move : PlaceTool.Turn, center, place, []) { Bone = bone, IsStraight = IsMovingBone };
        }
    }

    public IReadOnlyList<MovePose> Poses => Edit.Poses;

    /// <summary>Chwila złożonego ruchu, na której stoi podgląd.</summary>
    private float SourceTime => Timing?.ToSource(Player.Time) ?? 0;

    /// <summary>Numer pozy, na której stoi podgląd, albo null.</summary>
    public int? ChosenPose => HasMove && !Player.IsPlaying ? FindPose(Edit, SourceTime) : null;
    private MovePose? Pose => ChosenPose is { } index ? Edit.Poses[index] : null;
    public bool HasPose => Pose is not null;
    public bool CanAddPose => HasMove && !HasPose;
    public bool CanPastePose => HasMove && _copiedPose is not null;
    public bool CanResetBone => Pose is { } pose && PoseBone is not null && pose.Bones.FirstOrDefault(bone => bone.Bone == BoneName) is { IsEmpty: false };
    private string? BoneName => _bone is { } bone ? _unit?.Model.Skeleton?.Bones[bone].Name : null;

    public bool HoldsPose
    {
        get => Pose?.Holds == true;
        set => ChangePose("", pose => pose with { Holds = value });
    }

    /// <summary>Jak długo ruch przechodzi do pozy i z niej.</summary>
    public IReadOnlyList<PlaceRow> PoseRows => [_blend ??= new("Płynne przejście", null, "s", 0.05, 1, 0.05, (MovePose.ShortestBlend, 5), () => Math.Round(Pose?.Blend ?? 0, 2), value => ChangePose("Przejście", pose => pose with { Blend = (float)value })) { Digits = 2 }];

    public string PoseText
    {
        get
        {
            // Zaraz po zmianie zaznaczenia nowy ruch dopiero się czyta.
            if (Timing is null || Source is not { } source)
                return "";
            var waiting = Edit.Poses.Count(pose => pose.Time < 0 || pose.Time > source.Clip.Duration);
            return string.Join('\n', (string[])
            [
                Player.IsPlaying ? "Zatrzymaj ruch w chwili, którą chcesz zmienić."
                    : !HasPoseBone ? "Nie wybrano jeszcze kości."
                    : Pose is not { } pose ? "Tu nie ma jeszcze pozy. Doda się sama, gdy pociągniesz za uchwyt."
                    : pose.Bones.All(bone => bone.IsEmpty) ? "W tej pozie cały model jest taki jak w grze."
                    : $"Ustawione w tej pozie: {ShortenList([.. pose.Bones.Where(bone => !bone.IsEmpty).Select(bone => PoseBones.FirstOrDefault(row => _unit!.Model.Skeleton!.Bones[row.Bone.Bone].Name == bone.Bone)?.Name ?? bone.Bone)])}.",
                .. waiting == 0 ? [] : (string[])[$"Poza kawałkiem ruchu, który zostaje: {ResourceText.Count(waiting, "poza", "pozy", "póz")}. Wrócą, gdy go wydłużysz."],
            ]);
        }
    }

    /// <summary>Wczytano jednostkę, więc jej kości mogą być inne.</summary>
    private void ReadPoseBones()
    {
        (_points, PoseBones) = (null, []);
        if (_unit is not { Model.Skeleton: { } skeleton, PoseBones.Count: > 0 } unit)
        {
            _bone = null;
            return;
        }
        var bones = ModelBones.Find(skeleton, unit.Model.Parts.Select(part => part.Mesh));
        var known = unit.PoseBones.Select(bone => bone.Bone).ToHashSet();
        _points = [.. bones.Select((bone, number) => new BonePoint(ModelBones.Describe(bones, number), bone.Parent, bone.Place, !known.Contains(number), IsUsed: false))];
        PoseBones = [.. unit.PoseBones.Select(bone => new PoseBoneRow(bone, _points[bone.Bone].Name))];
        if (PoseBones.All(row => row.Bone.Bone != _bone))
            _bone = null;
    }

    /// <summary>Podgląd przeszedł do innej chwili albo zatrzymał się.</summary>
    private void FollowPlace()
    {
        var pose = ChosenPose;
        if (pose == _shownPose)
            return;
        _shownPose = pose;
        ShowPose();
    }

    private void ShowPose()
    {
        _blend?.Refresh();
        foreach (var name in new[] { nameof(ChosenPose), nameof(HasPose), nameof(CanAddPose), nameof(CanResetBone), nameof(HoldsPose), nameof(PoseText), nameof(PoseTarget) })
            PropertyChanged?.Invoke(this, new(name));
    }

    /// <summary>Kliknięto kość na podglądzie albo na liście.</summary>
    public void PickBone(int bone)
    {
        if (!IsPosing || PoseBones.All(row => row.Bone.Bone != bone))
            return;
        Player.Pause();
        _bone = bone;
        _lastEdit = null;
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Ciągnięto uchwyt. Gdy w tej chwili nie ma pozy, powstaje nowa.</summary>
    public void DragBone(PlaceDrag drag)
    {
        if (!IsPosing || PoseBone is not { } row || Player.Pose is not { } shown || row.Bone.Bone >= shown.Bones.Length)
            return;
        if (_poseDrag is not { } start)
        {
            _lastEdit = null;
            var bone = FindOrRead(Edit, SourceTime).Bones.FirstOrDefault(bone => bone.Bone == BoneName) ?? new(BoneName!);
            _poseDrag = start = (bone, shown.Bones[row.Bone.Bone], SourceTime);
        }
        var changed = drag.Tool == PlaceTool.Turn
            ? start.Bone with { Turn = Quaternion.Normalize(start.Bone.Turn * Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.TransformNormal(drag.Around, _unit!.Model.Skeleton!.Bones[row.Bone.Bone].InverseBind)), drag.Amount)) }
            : start.Bone with { Move = start.Bone.Move + Vector3.TransformNormal(drag.Move, start.Place) };
        Change($"kość {row.Bone.Bone}", edit => PutPose(edit, start.Time, FindOrRead(edit, start.Time).Set(changed)));
    }

    public void EndBoneDrag()
    {
        _poseDrag = null;
        EndEdit();
    }

    /// <summary>Dodaje pozę w tej chwili. Dopóki nikt jej nie zmieni, ruch wygląda tak samo.</summary>
    public void AddPose()
    {
        if (CanAddPose && Pause())
            Change("", edit => PutPose(edit, SourceTime, FindOrRead(edit, SourceTime)));
    }

    public void CopyPose()
    {
        _copiedPose = Pose ?? _copiedPose;
        PropertyChanged?.Invoke(this, new(nameof(CanPastePose)));
    }

    /// <summary>Wstawia skopiowaną pozę w tej chwili, także w innym ruchu. Istniejącą zastępuje.</summary>
    public void PastePose()
    {
        if (CanPastePose && Pause())
            Change("", edit => PutPose(edit, SourceTime, _copiedPose! with { Time = SourceTime }));
    }

    public void RemovePose()
    {
        if (ChosenPose is { } index)
            Change("", edit => edit.RemovePose(index));
    }

    public void ShiftPose(int index, float time)
    {
        // Dwie pozy w tej samej chwili nie dałyby się już rozdzielić.
        if (index < Edit.Poses.Count && !Edit.Poses.Where((_, other) => other != index).Any(other => Math.Abs(other.Time - time) <= MovePose.Nearest))
            Change($"poza {index}", edit => edit.SetPose(index, edit.Poses[index] with { Time = time }));
    }

    /// <summary>Zaznaczona kość wraca w tej pozie do ruchu z gry.</summary>
    public void ResetBone()
    {
        if (CanResetBone)
            ChangePose("", pose => pose.Set(new(BoneName!)));
    }

    private bool Pause()
    {
        Player.Pause();
        return true;
    }

    private void ChangePose(string field, Func<MovePose, MovePose> change)
    {
        if (ChosenPose is { } index)
            Change(field, edit => edit.SetPose(index, change(edit.Poses[index])));
    }

    private static int? FindPose(MoveEdit edit, float time)
    {
        var near = edit.Poses.Index().Where(pose => Math.Abs(pose.Item.Time - time) <= MovePose.Nearest).ToArray();
        return near.Length == 0 ? null : near.MinBy(pose => Math.Abs(pose.Item.Time - time)).Index;
    }

    private MovePose FindOrRead(MoveEdit edit, float time) =>
        FindPose(edit, time) is { } index ? edit.Poses[index] : new PoseTrack(edit.Poses, Source!.Clip.Duration, PoseTrack.IsLooped(Player.Selected!.Animation!.Name)).Read(time);

    private static MoveEdit PutPose(MoveEdit edit, float time, MovePose pose) =>
        FindPose(edit, time) is { } index ? edit.SetPose(index, pose with { Time = edit.Poses[index].Time }) : edit with { Poses = [.. edit.Poses, pose] };
}

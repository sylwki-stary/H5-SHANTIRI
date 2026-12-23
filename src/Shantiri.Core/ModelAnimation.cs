using System.Numerics;

namespace Shantiri.Core;

/// <summary>Animacja, którą da się odtworzyć na modelu obiektu.</summary>
/// <param name="Name">Nazwa, pod którą zna ją gra, na przykład idle00, albo nazwa pliku.</param>
/// <param name="Source">Skąd obiekt ją bierze, na przykład zestaw areny.</param>
/// <param name="Field">Pole, które prowadzi do obiektu BasicSkelAnim.</param>
public sealed record ModelAnimation(string Name, string Source, ResourceField Field);

/// <param name="SpeedFactor">O ile gra przyspiesza klip.</param>
/// <param name="MovementSpeed">O ile jednostek na sekundę klip przesuwa model do przodu. Zero, gdy klip gra w miejscu.</param>
/// <param name="Problems">Czego podgląd nie pokazuje tak, jak gra.</param>
public sealed record AnimationContent(ClipContent Clip, float SpeedFactor, float MovementSpeed, IReadOnlyList<string> Problems);

/// <summary>Poza modelu w jednej chwili animacji.</summary>
/// <param name="Bones">Dla każdej kości ruch względem pozy z siatki. Puste, gdy klip nie porusza modelem.</param>
/// <param name="Opacity">Krycie każdej części modelu, od 0 do 1.</param>
public sealed record ModelPose(Matrix4x4[] Bones, float[] Opacity);

/// <summary>Liczy pozy. Implementuje go moduł Animation. Można go wołać z dowolnego wątku.</summary>
public interface IAnimator
{
    /// <param name="time">Czas klipu w sekundach.</param>
    ModelPose GetPose(ModelContent model, AnimationContent animation, float time);
}

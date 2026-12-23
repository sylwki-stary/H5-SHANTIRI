using System.Globalization;
using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Wartości pól obiektu. Brakujące pole ma wartość podaną w wywołaniu, bo gra też bierze wtedy domyślną.</summary>
internal static class FieldValues
{
    extension(ResourceObject source)
    {
        public float Number(string name, float missing = 0) => ToNumber(source.Find(name), missing);

        public bool Flag(string name, bool missing = false) => source.Find(name)?.Text is { Length: > 0 } text ? IsTrue(text) : missing;

        public Vector3 Vector(string name) => source.Find(name) is not { } field ? default
            : new(ToNumber(Part(field, "x")), ToNumber(Part(field, "y")), ToNumber(Part(field, "z")));

        public Vector2 Pair(string name) => source.Find(name) is not { } field ? default
            : new(ToNumber(Part(field, "x")), ToNumber(Part(field, "y")));

        /// <summary>Brakujący obrót to brak obrotu.</summary>
        public Quaternion Rotation(string name) => source.Find(name) is not { } field ? Quaternion.Identity
            : new(ToNumber(Part(field, "x")), ToNumber(Part(field, "y")), ToNumber(Part(field, "z")), ToNumber(Part(field, "w")));

        public string Text(string name) => source.Find(name)?.Text ?? "";

        public IReadOnlyList<ResourceField> Items(string name) => source.Find(name)?.Fields ?? [];
    }

    public static bool IsTrue(string text) => text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1";

    public static float ToNumber(ResourceField? field, float missing = 0) =>
        float.TryParse(field?.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && float.IsFinite(number) ? number : missing;

    private static ResourceField? Part(ResourceField field, string name) => field.Fields.FirstOrDefault(part => part.Name == name);
}

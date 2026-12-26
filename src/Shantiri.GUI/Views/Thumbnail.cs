using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Miniatura tekstury albo materiału. Wczytuje się w tle, a pliki bez obrazu zostawia puste.</summary>
public sealed class Thumbnail : Image
{
    /// <summary>Najdłuższy bok w pikselach. Zwykle jest to gotowy, mniejszy poziom tekstury.</summary>
    private const int PixelSize = 128;

    // Najwyżej około 50 MB obrazów. Komputer z większą pamięcią trzyma ich więcej.
    private const int LeastKept = 800;

    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(
        nameof(File), typeof(object), typeof(Thumbnail), new(OnChanged));

    public static readonly DependencyProperty LibraryProperty = DependencyProperty.Register(
        nameof(Library), typeof(object), typeof(Thumbnail), new(OnChanged));

    // Wszystko poniżej jest używane tylko w wątku okna.
    private static readonly SemaphoreSlim Slots = new(Math.Max(3, Environment.ProcessorCount / 2));
    private static readonly Dictionary<ResourceFile, BitmapSource?> Images = [];
    private static readonly Queue<ResourceFile> Order = [];
    private static IResourceLibrary? _known;

    public Thumbnail() => Loaded += (_, _) => Load();

    /// <summary>Plik gry albo null.</summary>
    public object? File
    {
        get => GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    /// <summary>Spis, z którego jest plik.</summary>
    public object? Library
    {
        get => GetValue(LibraryProperty);
        set => SetValue(LibraryProperty, value);
    }

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((Thumbnail)sender).Load();

    private async void Load()
    {
        Source = null;
        if (!IsLoaded || File is not ResourceFile file || Library is not IResourceLibrary library || !CanHaveImage(file))
            return;
        // Ten sam materiał może w nowym spisie wskazywać teksturę w innej wersji.
        if (_known != library)
        {
            _known = library;
            Images.Clear();
            Order.Clear();
        }
        if (Images.TryGetValue(file, out var known))
        {
            Source = known;
            return;
        }

        await Slots.WaitAsync();
        try
        {
            // Przy szybkim przewijaniu kafelek może już pokazywać inny plik.
            if (File as ResourceFile != file || !IsLoaded || _known != library)
                return;
            if (!Images.TryGetValue(file, out var image))
            {
                image = await Task.Run(() => Read(library, file));
                if (_known != library)
                    return;
                Keep(file, image);
            }
            if (File as ResourceFile == file)
                Source = image;
        }
        finally
        {
            Slots.Release();
        }
    }

    private static bool CanHaveImage(ResourceFile file) =>
        file.Extension == ".dds" || (file.Extension == ".xdb" && file.Kind is ResourceKind.Texture or ResourceKind.Material);

    private static void Keep(ResourceFile file, BitmapSource? image)
    {
        if (!Images.TryAdd(file, image))
            return;
        Order.Enqueue(file);
        if (Order.Count > LeastKept * CacheBudget.Times)
            Images.Remove(Order.Dequeue());
    }

    /// <summary>Uszkodzony plik nie ma miniatury. Przyczynę pokazuje inspektor.</summary>
    private static BitmapSource? Read(IResourceLibrary library, ResourceFile file)
    {
        try
        {
            var texture = file.Extension == ".dds" ? file : library.FindTexture(library.ReadObject(file));
            return texture is not null && library.ReadContent(texture, PixelSize) is TextureContent content
                ? ContentPreview.CreateImage(content.Image, hasAlpha: false, PixelSize)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}

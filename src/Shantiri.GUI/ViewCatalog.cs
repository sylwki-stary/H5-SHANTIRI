using System.Windows;
using Shantiri.Core;
using Shantiri.GUI.Views;

namespace Shantiri.GUI;

/// <param name="Icon">Klucz ikony z Themes/Icons.xaml.</param>
/// <param name="NeedsGame">Bez folderu gry zamiast widoku pojawia się prośba o jego wskazanie.</param>
/// <param name="AtBottom">Pozycja na dole nawigacji.</param>
public sealed record ViewDescriptor(
    string Id, string Title, string Icon, Func<FrameworkElement> Create, bool NeedsGame = true, bool AtBottom = false);

/// <summary>Lista widoków. Nowy widok to jeden wpis tutaj, bez zmian w oknie. Widok dostaje CoreSession jako DataContext.</summary>
public static class ViewCatalog
{
    public static IReadOnlyList<ViewDescriptor> All { get; } =
    [
        new(ViewIds.Start, "Start", "IconStart", () => new StartView(), NeedsGame: false),
        new(ViewIds.Assets, "Zasoby", "IconAssets", () => new AssetsView()),
        new(ViewIds.GameObject, "Obiekt", "IconObject", () => new ObjectTabsView()),
        new(ViewIds.MapObject, "Projektant obiektów", "IconMapObject", () => new MapObjectView()),
        new(ViewIds.ModelKit, "Projektant modeli", "IconModelKit", () => new ModelKitView()),
        new(ViewIds.Moves, "Animacje", "IconAnimation", () => new MovesView()),
        new(ViewIds.Battle, "Pole bitwy", "IconBattle", () => new BattleView()),
        new(ViewIds.Library, "Biblioteka", "IconLibrary", () => new LibraryView(), NeedsGame: false),
        new(ViewIds.Designer, "Projektant efektów", "IconDesigner", () => new DesignerView()),
        new(ViewIds.Settings, "Ustawienia", "IconSettings", () => new SettingsView(), NeedsGame: false, AtBottom: true),
    ];
}

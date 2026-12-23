# Architektura

Program to wyspecjalizowane moduły połączone przez `Core`. Podział wzorowano na ARKATH.

```
Host ── GUI ── Themes
  │      │
  │      └──── Core
  └── moduły ──┘
```

## Części wspólne

| Projekt | Odpowiedzialność | Zależy od |
|---|---|---|
| `Core` | kontrakty między modułami i wspólny stan programu | niczego |
| `Themes` | kolory i style | niczego |
| `GUI` | okna i widoki (WPF) | `Core`, `Themes` |
| `Host` | `SHANTIRI.exe`: tworzy moduły i łączy je w program | wszystkich |

GUI nie zna modułów. Dostaje je przez kontrakty z `Core`.

## Moduły

Każdy moduł zależy tylko od `Core`. Teraz moduły mają tylko opis, a logika powstaje w proponowanej kolejności z tabeli. Rozdziały są w `docs/engine` w H5-Render.

| Krok | Moduł | Odpowiedzialność | Rozdziały badań |
|---|---|---|---|
| 1 | `Files` | archiwa gry, mody, strumienie | `02-files.md` |
| 2 | `Resources` | baza zasobów: XDB i pliki binarne | `03-database.md`, `04-serializer.md`, `05-ndb-classes.md` |
| 3 | `Geometry` | siatki i części modelu | `06-geometry.md`, `08-parts.md` |
| 4 | `Materials` | materiały i tekstury | `09-materials.md` |
| 5 | `Rendering` | karta graficzna i rysowanie klatki | `10-device.md`, `15-frame.md` |
| 5 | `Scene` | scena, kamera, widoczne części | `11-scene.md`, `16-camera.md` |
| 6 | `Animation` | szkielety i animacje | `07-animation.md` |
| 7 | `Lighting` | światło i cienie | `12-light.md` |
| 8 | `Effects` | efekty i cząsteczki | `13-effects.md` |
| 8 | `Terrain` | teren, skały, woda | `14-terrain.md` |

Nowy moduł to projekt `src/Shantiri.<Moduł>`, klasa implementująca `IShantiriModule`, wpis w `Host` i wiersz w tej tabeli.

## Technologia

WPF i .NET 10 przejęto z dawnego programu. Program korzysta z .NET zainstalowanego w systemie. Biblioteka graficzna nie jest wybrana: dawny program używał DirectX 11, oryginalna gra używa Direct3D 9.

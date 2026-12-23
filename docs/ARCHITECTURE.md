# Architektura

## Teraz

`Shantiri.App` (WPF, .NET 10, Windows) korzysta z `Shantiri.Engine` (.NET 10, bez okien). Zależność idzie tylko w tę stronę.

WPF i .NET 10 przejęto z założeń dawnego programu. Biblioteka graficzna nie jest wybrana: dawny program używał DirectX 11, oryginalna gra używa Direct3D 9.

## Propozycja kolejności

Każda część powstaje dopiero wtedy, gdy zaczyna się nad nią praca. Rozdziały są w `docs/engine` w H5-Render.

| Krok | Część | Rozdziały badań |
|---|---|---|
| 1 | Pliki gry: archiwa, mody, strumienie | `02-files.md` |
| 2 | Baza zasobów: XML, XDB, pliki binarne | `03-database.md`, `04-serializer.md`, `05-ndb-classes.md` |
| 3 | Geometria i części modelu | `06-geometry.md`, `08-parts.md` |
| 4 | Materiały i tekstury | `09-materials.md` |
| 5 | Karta graficzna, scena, kamera, klatka | `10-device.md`, `11-scene.md`, `15-frame.md`, `16-camera.md` |
| 6 | Szkielet i animacja | `07-animation.md` |
| 7 | Światło i cień | `12-light.md` |
| 8 | Efekty i teren | `13-effects.md`, `14-terrain.md` |

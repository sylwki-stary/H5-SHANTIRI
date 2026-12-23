# SHANTIRI

Program na Windows do przeglądania i odtwarzania zasobów Heroes V (ToE 3.1): plików gry, modeli, materiałów, animacji i efektów.

Program powstaje od nowa. Źródłem prawdy o silniku są badania w [H5-Render](https://github.com/sylwki-stary/H5-Render).

## Stan

Jest szkielet: puste okno, biblioteka silnika, testy i automatyczne budowanie. Funkcji przeglądarki jeszcze nie ma.

## Układ

| Ścieżka | Zawartość |
|---|---|
| `src/Shantiri.Engine` | logika silnika bez okien i bez zależności od Windows |
| `src/Shantiri.App` | program z oknem (WPF) |
| `tests/Shantiri.Engine.Tests` | testy silnika |
| [docs/SOURCES.md](docs/SOURCES.md) | skąd bierzemy wiedzę i jak rozstrzygać sprzeczności |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | podział programu i rozdziały badań dla każdej części |
| [AGENTS.md](AGENTS.md) | zasady pracy w repozytorium |

## Budowanie

Potrzebny jest .NET SDK 10. Program z oknem działa tylko na Windows.

```sh
dotnet build
dotnet test
dotnet run --project src/Shantiri.App
```

Na Linuksie `dotnet build` i `dotnet test` też działają, ale okna nie da się uruchomić.

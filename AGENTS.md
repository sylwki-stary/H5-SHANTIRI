# Zasady pracy

## Źródła

- Źródłem prawdy o silniku jest [H5-Render](https://github.com/sylwki-stary/H5-Render) w wersji przypiętej w [docs/SOURCES.md](docs/SOURCES.md).
- Folder SHANTIRI na Dysku Google to legacy: źródło danych i dawnych założeń. Nie kopiuj z niego kodu ani plików bez polecenia właściciela.
- Gdy legacy i badania mówią co innego, wygrywają badania.
- Gdy badania czegoś nie rozstrzygają, nie zgaduj po cichu. Opisz założenie w kodzie i w PR.

## Kod

- Kod odtwarzający silnik ma komentarz z plikiem badań i adresem funkcji, na przykład `// H5-Render: docs/pseudocode/terrain.md, VA 00B72730`.
- `Shantiri.Engine` nie zależy od WPF ani innych bibliotek okien. Okna są w `Shantiri.App`.
- Nową logikę silnika pokrywaj testem. Zgodność z grą deklaruj tylko wtedy, gdy ją porównano.
- Ostrzeżenia kompilatora są błędami.

## Repozytorium

- Nie dodawaj plików gry ani ich fragmentów (PAK, EXE, DLL, tekstury, modele). Testy używają danych utworzonych w kodzie.
- Zmiany idą przez gałąź i PR do `main`. PR scala właściciel.
- Przed PR uruchom `dotnet build` i `dotnet test`.
- Badania silnika prowadzi się w H5-Render, nie tutaj.

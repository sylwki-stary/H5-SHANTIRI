# Zasady pracy

Cel i granice programu opisuje [docs/PURPOSE.md](docs/PURPOSE.md). Nie dodawaj funkcji spoza niego bez decyzji właściciela. Kolejność prac jest w [docs/PLAN.md](docs/PLAN.md); etap zaczyna się na polecenie właściciela.

## Źródła

- Źródłem prawdy o silniku jest [H5-Render](https://github.com/sylwki-stary/H5-Render) w wersji przypiętej w [docs/SOURCES.md](docs/SOURCES.md).
- Folder SHANTIRI na Dysku Google to legacy: źródło danych i dawnych założeń. Nie kopiuj z niego kodu ani plików bez polecenia właściciela.
- Gdy legacy i badania mówią co innego, wygrywają badania.
- Gdy badania czegoś nie rozstrzygają, nie zgaduj po cichu. Opisz założenie w kodzie i w PR.

## Pliki gry

Zasada właściciela z 25 grudnia 2026:

- Oryginalnych plików gry nigdy nie zmieniamy, nie zastępujemy i nie usuwamy. Są referencją do odczytu.
- Każda zmiana trafia do moda H5U w `UserMODs`. Zmieniony plik gry ma w modzie tę samą ścieżkę co w grze. Kopia tylko dla jednego obiektu ma własną ścieżkę i powstaje, gdy użytkownik ją wybierze.
- Każdą zmianę da się cofnąć przez usunięcie jej z moda. „Oryginał” w programie to zawsze plik z gry, a nie wcześniejszy zapis z moda.

## Kod

- Kod odtwarzający silnik ma komentarz z plikiem badań i adresem funkcji, na przykład `// H5-Render: docs/pseudocode/terrain.md, VA 00B72730`.
- Program składa się z modułów opisanych w [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Moduł zależy tylko od `Core`, a łączy je `Host`. Pilnuje tego zestaw testów `Architecture`.
- Gdy moduły muszą współpracować, dodaj kontrakt w `Core`. Bezpośrednia zależność między modułami wymaga zgody właściciela.
- Nie dodawaj projektów do `src` bez zgody właściciela. Mniejsze tematy są folderami w istniejącym module.
- Okna są tylko w `GUI`, `Themes` i `Host`. Kolory i style bierz z `Themes`, nie wpisuj ich w oknach.
- Nową logikę silnika pokrywaj testem. Zgodność z grą deklaruj tylko wtedy, gdy ją porównano.
- Ostrzeżenia kompilatora są błędami.

## Budowanie i testy

- Właściciel kompiluje i testuje na lokalnym dysku przez `BRANCH.cmd`. To rozstrzygający odbiór zmiany. Budowanie na GitHubie jest tylko kontrolą pomocniczą.
- Jedyna robocza instalacja to `.build/work/app/SHANTIRI.exe`. Nie twórz drugiej. Nie ruszaj w niej `Data` ani `Logs`.
- Pliki robocze, logi i wyniki trafiają do `.build`, nie do katalogu głównego.
- Zestaw testów modułu nazywa się `tests/Shantiri.<Moduł>.Tests`. `TEST_SHANTIRI.cmd` znajduje go sam.
- Pliki `.cmd` i `.ps1` pisz bez polskich znaków i zgodnie z Windows PowerShell 5.1.
- Podpisywania i wydań na razie nie ma. Nie dodawaj ich bez polecenia.

## Repozytorium

- Nie dodawaj plików gry ani ich fragmentów (PAK, EXE, DLL, tekstury, modele). Testy używają danych utworzonych w kodzie.
- Każda zmiana ma osobną gałąź i PR do `main`. PR scala właściciel. W raporcie podaj nazwę gałęzi i link do PR.
- Przed PR uruchom budowanie i testy. Poza Windows użyj `dotnet build` i `dotnet test`, a zestaw `Startup` podaj jako niewykonany.
- Badania silnika prowadzi się w H5-Render, nie tutaj.

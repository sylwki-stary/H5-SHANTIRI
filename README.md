# SHANTIRI

Narzędzie moderskie na Windows do zasobów Heroes V (ToE 3.1). Ma je przeglądać, pokazywać w 3D i składać z nich nowe obiekty. Zakres opisuje [cel programu](docs/PURPOSE.md), a kolejność prac [plan](docs/PLAN.md).

Program powstaje od nowa. Źródłem prawdy o silniku są badania w [H5-Render](https://github.com/sylwki-stary/H5-Render).

## Stan

Jest okno z nawigacją, ustawieniami, komunikatami i paskiem stanu. Ekran startowy pokazuje stan folderu gry i to, które funkcje już działają. Widok Zasoby przegląda i wyszukuje pliki z archiwów gry, modów i map oraz pokazuje, która wersja pliku wygrywa, kto używa pliku i czego w nim brakuje. Gdy plik ma kilka wersji, można wybrać w panelu po prawej tę, którą chce się oglądać. Pliki można oglądać w kafelkach z miniaturami tekstur i materiałów. Widok Obiekt pokazuje, z jakich plików i pól składa się na przykład postać, jej tekstury oraz opis siatki, szkieletu i animacji, a model rysuje w 3D z materiałami, cieniami, odbiciami i wybranym światłem z gry. Pod modelem jest lista jego animacji z odtwarzaniem, pauzą, przewijaniem, pętlą i prędkością. Razem z animacją widać jej efekt: cząsteczki, światła, modele i smugi za bronią. Efekt, na przykład czar, można też otworzyć i odtworzyć osobno, bez postaci. Całe sceny, czyli menu główne, miasta i areny, otwiera się tak samo jak modele. Mają swoje światło, mgłę i efekty, a kamerę można prowadzić samemu albo zostawić przejazd nagrany w grze. Mapy przygody też: z terenem, wodą, skałami i ustawionymi obiektami, osobno powierzchnia i podziemia. Kliknięcie obiektu w scenie albo na mapie pokazuje jego nazwę, plik i pola. Klawisz F11 powiększa podgląd. Każdy podgląd 3D w programie ma ten sam pasek: model z teksturami, bez tekstur, sama siatka, siatka na modelu i szkielet z nazwami kości. Pojedynczy model można jednym kliknięciem obejrzeć z przodu, z boku i z góry, a także z kamery bitwy, w takiej wielkości jak w grze na pełnym ekranie. Obiekty otwierają się w kartach, a „Wstecz” i „Naprzód” działają między kartami, folderami i widokami. Program pamięta ostatnie i ulubione pliki, karty, filtry i układ okna. Ścieżki w polach obiektu można kliknąć, a pola przeszukać i skopiować. Dźwięki i muzykę z gry można odsłuchać w obu widokach, a animacja postaci gra razem ze swoim dźwiękiem. Sceny i mapy mają swoje dźwięki tła, muzykę i dźwięki obiektów, cichsze z odległością. Widok Projektant obiektów robi nowy obiekt mapy, na przykład drogowskaz albo budynek, od czystego pliku albo od obiektu z gry: podpina jego model, animacje, efekt i dźwięki, ustawia pola, właściwości i teksty i zapisuje go w modzie pod własną nazwą. Każdy obiekt to projekt w osobnej zakładce, a w widoku Zasoby można dodać do niego plik albo od razu zacząć z nim nowy projekt. Przy każdym klocku widać całą gałąź plików, do których prowadzi, aż do tekstur i danych siatki. W każdym miejscu tej gałęzi można podpiąć inny plik z gry albo własny z dysku, na przykład obraz PNG jako teksturę. Podpięte pliki mają lokalne kopie w folderze projektu, więc da się je zmieniać w innych programach. Projekty zostają po zamknięciu programu. Widok Projektant modeli tnie model jednostki z gry na części, zapisuje je do pliku dla Blendera, sprawdza nowe części i układa z nich dowolne warianty na oryginalnym szkielecie, z podglądem w ruchu. Dodatki, na przykład naramiennik, a także broń można podczepić do kości wskazanej na szkielecie i dopasować uchwytami na modelu, w jednej osi albo w płaszczyźnie. Dodatki można też odbić na drugą stronę, a częściom, własnym i z gry, zmienić kolor w całości albo po kawałku. Z części można usunąć kawałek, na przykład sakiewkę, albo zrobić z niego osobny dodatek, zmienić jej połysk, odbicia i przezroczystość oraz podmienić teksturę przez plik PNG. Po częściach można malować pędzlem, naklejać na nie obrazki, na przykład herb, i zmieniać ich kształt: wydłużać, pogrubiać, zwężać i wyginać. Animacje mogą dostać inne dźwięki, z gry albo z pliku, a model na mapę przygody program sam upraszcza. Całej jednostce można zmienić proporcje: głowę, barki, ręce, dłonie, tułów i nogi. Nowy wygląd dostaje też na mapie przygody, a z podglądu można zrobić jej ikonę. Do części można przypiąć efekt z gry, na przykład ogień do ostrza, albo postawić go przy wybranej kości, a animacjom zmienić tempo albo pożyczyć ruch od innej jednostki. Jeden przycisk pokazuje obok oryginał z gry w tej samej animacji. Zestaw może zacząć od oryginału z gry albo od nowego modelu z moda, a części można też brać z innych modeli z pasującym szkieletem, na przykład z ulepszeń jednostki. W widoku Zasoby można zaznaczyć model i od razu wziąć z niego części do zestawu, dodać go w całości albo zacząć od niego nowy zestaw. Wybrany wygląd trafia do moda. Widok Biblioteka trzyma pliki `.glb` do wielokrotnego użycia, całe modele i pojedyncze siatki, na przykład hełm albo miecz. Pokazuje ich miniatury i obracany podgląd, sam proponuje rodzaj i jednostki, do których pasują, a w projektancie modeli przycisk „Z biblioteki…” przymierza wybrane rzeczy na jednostce w ruchu i dodaje je do zestawu: całe, tylko wskazane części albo w wersji z mniejszą liczbą trójkątów. Gdy plik w bibliotece ma nową wersję, zestaw proponuje aktualizację swoich części. Do biblioteki można też odłożyć część z zestawu razem z jej kolorami, malowaniem i kształtem, kilka elementów zapisać jako komplet, a wybrane przenieść w jednym pliku razem z etykietami. Model z biblioteki można podpiąć pod obiekt mapy w projektancie obiektów. Widok Pole bitwy stawia na siatce dwie jednostki: można nimi chodzić i bić przeciwnika, żeby sprawdzić ruchy i cały model, także prosto z projektu, przed zapisem do moda. Widok Projektant efektów dodaje efekty, cząsteczki i światła do animacji postaci, łączy efekty w jeden i zmienia kość, położenie, obrót, skalę i prędkość klocka. Wynik widać od razu w 3D i można go zapisać jako mod `.h5u` w katalogu `UserMODs` gry. Karta „Wymiana” w widoku Obiekt zapisuje model z teksturami, szkieletem i animacjami do pliku `.glb`, a po zmianach w Blenderze albo innym edytorze pokazuje je w podglądzie i zapisuje w modzie. Pliki gry pozostają bez zmian.

Program jest do użytku własnego: bez podpisywania i bez publicznych wydań.

## Praca na lokalnym dysku

Potrzebne są Windows x64, Git i .NET SDK 10. Kopię roboczą trzymaj poza folderem synchronizowanym przez Dysk Google.

```powershell
git clone https://github.com/sylwki-stary/H5-SHANTIRI.git D:\H5_SHANTIRI_DEV
cd D:\H5_SHANTIRI_DEV
.\BRANCH.cmd
```

Polecenia są dla PowerShell. Skrypty można też uruchomić dwuklikiem, ale okno zamknie się od razu po zakończeniu.

| Polecenie | Co robi |
|---|---|
| `.\BRANCH.cmd` | pokazuje gałęzie z GitHuba, pobiera wybraną i proponuje BUILD oraz TEST |
| `.\BRANCH.cmd -Main` | wraca na `main` i usuwa scalone gałęzie lokalne |
| `.\BUILD.cmd` | kompiluje program do `.build/work/app/SHANTIRI.exe` |
| `.\BUILD.cmd -Full` | to samo, ale od zera |
| `.\TEST_SHANTIRI.cmd` | uruchamia wszystkie testy i sprawdza, czy otwiera się okno i każdy widok |
| `.\TEST_SHANTIRI.cmd -Only "Core,Startup"` | uruchamia tylko wybrane zestawy |
| `.\CHECK_GAME.cmd` | otwiera wszystkie pliki gry zbudowanym programem i zapisuje raport, czego nie umie odczytać albo narysować |
| `.\CHECK_GAME.cmd "D:\Folder gry"` | to samo dla podanego folderu zamiast tego z ustawień programu |

Jest jedna robocza instalacja: `.build/work/app`. BUILD wymienia w niej program, a katalogi `Data` i `Logs` zostawia. Wszystko, co tworzą skrypty, trafia do `.build`.

## Zmiana modelu w Blenderze

1. Otwórz postać albo model w widoku Obiekt i wejdź w kartę „Wymiana”.
2. Wybierz „Eksportuj model”. Program zapisze plik `.glb` w `Dokumenty\SHANTIRI\Modele` i pokaże go w folderze.
3. W Blenderze wybierz File, Import, glTF 2.0. Po zmianach wybierz File, Export, glTF 2.0 i zapisz pod tą samą nazwą, w formacie glTF Binary (.glb).
4. Program sam zauważy zapis i pokaże listę zmian oraz podgląd „Po zmianach” i „Oryginał”.
5. „Zapisz w modzie” tworzy mod w `UserMODs`. „Przywróć oryginał” go wycofuje.

Nazwy obiektów, materiałów, kości i animacji łączą plik z grą, więc zostaw je bez zmian. Nowa część potrzebuje tylko materiału: kości dobierze program.

## Dokumenty

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): moduły.
- [docs/PLAN.md](docs/PLAN.md): kolejność prac.
- [docs/SOURCES.md](docs/SOURCES.md): skąd bierzemy wiedzę i jak rozstrzygać sprzeczności.
- [AGENTS.md](AGENTS.md): zasady pracy w repozytorium.

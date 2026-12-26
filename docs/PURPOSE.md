# Cel programu

SHANTIRI to narzędzie moderskie na Windows do zasobów Heroes V (ToE 3.1). Pokazuje, z czego gra jest zbudowana, i pozwala składać z tych części nowe obiekty. Program jest do użytku własnego.

Ustalił właściciel 23 grudnia 2026. Zmiana celu wymaga jego decyzji.

## Funkcje

1. **Przeglądarka.** Wyszukuje zasoby w archiwach gry i modach. Pokazuje, skąd pochodzi plik i która wersja wygrywa.
2. **Powiązania.** Pokazuje, z czego składa się obiekt: model, materiały, tekstury, szkielet, animacje i efekty.
3. **Podgląd 3D.** Rysuje obiekt według badań silnika, z animacjami, światłem i efektami.
4. **Projektanci.** Składają nowe rzeczy z zasobów gry jak z klocków. Podział ustalił właściciel 25 grudnia 2026.
   - **Projektant obiektów** składa obiekt mapy, czyli plik typu Shared, z klocków: modelu, animacji, efektu, dźwięków, pól na mapie, właściwości i tekstów. Zaczyna od czystego pliku albo od kopii obiektu z gry. Typ pliku decyduje, co obiekt robi w grze. Każdy obiekt to osobny projekt z nazwą, do którego można odkładać pliki z zasobów. Ma też folder z lokalnymi kopiami, a w nim można zmienić każdy dalszy plik klocka, na przykład teksturę modelu, także na własny z dysku.
   - **Projektant modeli** łączy przygotowane siatki na oryginalnym szkielecie jednostki, na przykład głowy i ramiona chłopa. Zestaw części należy do jednej jednostki i korzysta z jej szkieletu, a części można brać także z modeli, których szkielet do niego pasuje, na przykład z ulepszeń (decyzja właściciela z 25 grudnia 2026). Program sam tnie model z gry na głowę, tułów, ręce, nogi i broń, a nowe części powstają w Blenderze. Części można zmieniać w samym programie: usuwać i wydzielać z nich kawałki, zmieniać materiał i teksturę, a całej jednostce proporcje (decyzja właściciela z 25 grudnia 2026). Nowy wygląd trafia też na mapę przygody, a z podglądu powstaje ikona jednostki (decyzja właściciela z 26 grudnia 2026). Do części można przypiąć efekt z gry, na przykład ogień do broni, a animacjom zmienić tempo albo dać im ruch innej jednostki z pasującym szkieletem (decyzja właściciela z 26 grudnia 2026). Efekt, dodatek i broń można przypiąć do wskazanej kości, a potem dopasować w płaszczyznach uchwytami na podglądzie (decyzja właściciela z 26 grudnia 2026). Składany model można porównać z oryginałem i obejrzeć tak, jak widać go w bitwie (decyzja właściciela z 26 grudnia 2026). Wygląd jednostki w modzie jest jeden, a wariantów w zestawie może być dowolnie dużo. Po częściach można też malować pędzlem i naklejać na nie obrazki, zmieniać ich kształt i podmieniać dźwięki jednostki, a na mapę przygody trafia uproszczony model (decyzja właściciela z 26 grudnia 2026).
   - **Biblioteka** trzyma pliki `.glb` właściciela, całe modele i pojedyncze siatki, z których korzystają projektant modeli i projektant obiektów. Porządkują je etykiety, a nie foldery: do jakich jednostek element pasuje albo że jest uniwersalny, rodzaj, frakcja i własne etykiety. Zestaw dostaje swoją kopię elementu, a zamiana na pliki gry następuje dopiero przy zapisie moda. Element można najpierw przymierzyć na jednostce, wziąć z niego tylko niektóre części albo jego lżejszą wersję, a gdy plik w bibliotece się zmieni, zestaw proponuje aktualizację części. Do biblioteki można odłożyć część z zestawu, kilka elementów zapisać jako komplet, a wybrane przenieść w paczce razem z etykietami. Element dodany do zestawu trafia na listę do wyboru i nie zmienia wyglądu jednostki, dopóki ktoś go nie wybierze (decyzje właściciela z 26 grudnia 2026).
   - **Projektant animacji** zmienia ruchy, które jednostka ma w grze: tempo, siłę, stronę i chwilę trafienia. Składa też nowe ruchy z istniejących, razem z ich dźwiękiem i efektem, i łączy je z pozami ustawionymi ręcznie. Ruch może też pochodzić od innej jednostki o podobnej budowie, a program dopasowuje go do szkieletu i broni. Jednostka może też dostać ruch, którego w grze nie ma, zrobiony od postawy i własnych póz. Wynik jest zwykłym klipem zapisanym w modzie. Zlecił właściciel 26 grudnia 2026.
   - **Pole bitwy** to makieta do oglądania jednostek w ruchu, a nie gra. Na siatce bitwy stoją dwie jednostki, a użytkownik sam mówi, dokąd idą i kiedy biją, żeby sprawdzić animacje i cały model, także prosto z projektu, przed zapisem do moda. Nie ma tu tur, obrażeń, zdolności ani komputerowego gracza. Zlecił właściciel 26 grudnia 2026.
   - **Projektant efektów** dodaje efekt jednostce albo łączy kilka efektów w jeden.
5. **Edycja i eksport.** Zmienia kopie plików i zapisuje wynik jako mod. To funkcja dodatkowa.
6. **Wymiana modeli.** Zapisuje model z teksturami, szkieletem i animacjami do pliku `.glb`, który otwiera Blender i większość edytorów, a po zmianach wkłada go z powrotem do gry jako mod. Dodał właściciel 24 grudnia 2026.

## Poza zakresem

- Rozgrywka: zasady walki, komputerowy gracz, skrypty, sieć i zapisy gry. Makieta pola bitwy pokazuje tylko ruch.
- Zmiany w `H5_Game.exe`.
- Warownia i ARKATH. To osobne projekty.

## Zasady

- Oryginalne pliki gry są tylko do odczytu i służą za referencję. Program nigdy ich nie zmienia. Każda zmiana trafia do moda, pod tą samą ścieżką co w grze, więc usunięcie jej z moda przywraca oryginał.
- Program mówi, czego brakuje i czego nie obsługuje. Nie pokazuje po cichu przybliżenia.
- Zgodność z grą ogłaszamy dopiero po porównaniu z nią.

## Projektant efektów: co wynika z badań

Adresy plików odnoszą się do `docs` w H5-Render.

- **Efekt jest zestawem klocków.** Plik `SEffect` ma trzy listy: cząsteczki, światła i modele (`engine/13-effects.md`). Kilka efektów można więc połączyć, zbierając ich elementy w jednym nowym pliku.
- **Element może trzymać się kości.** Wskazuje ją nazwa w `GlueToNamedBone`. Gdy kości nie ma, gra używa korzenia szkieletu, więc projektant musi ostrzegać (`pseudocode/attachments.md`).
- **Efekt jednostki należy do klipu animacji** (`BasicSkelAnim.Effect`). Stały efekt trzeba podpiąć do każdego klipu, w którym ma być widoczny.
- **Model w efekcie ma własną animację.** Gdy gra nie potrafi jej uruchomić, odrzuca cały efekt. Model bez wpisanej animacji stoi nieruchomo i efektu nie psuje (`engine/13a-effect-functions.md`).
- **Światło trzyma się tylko kości z numerem.** Nie ma pola z nazwą, więc działa tylko z kośćmi `Effect1`, `Effect2` i dalszymi.
- **Ruch cząsteczek jest nagrany w pliku BIN.** Projektant może go użyć ponownie, przesunąć, obrócić, przeskalować i zmienić prędkość. Tworzenie nowego ruchu jest osobnym tematem.
- **Gra czyta mody z `UserMODs/*.h5u`.** To zwykłe archiwa ZIP (`engine/02-files.md`).

Założenie: ten sam klip lub efekt może służyć kilku obiektom, dlatego projektant tworzy kopię dla zmienianego obiektu. Złożonych obiektów nie sprawdzono jeszcze w grze.

## Projektant obiektów: co wynika z badań

- **Działanie wynika z typu pliku.** Drogowskaz to `AdvMapSignShared`, a budynek `AdvMapBuildingShared` z polem `Type`. Sam plik XDB nie doda działania, którego gra nie ma.
- **Każdy typ ma swoje pola**, na przykład siedlisko listę stworzeń, a skarb ilość (`evidence/RN140A-fields.csv`). Nieznaną nazwę z listy gra zamienia na pierwszą, dlatego projektant podpowiada tylko wartości, które mają obiekty z gry.
- **Nazwa i opis** to dwa pierwsze teksty z `messagesFileRef` (`pseudocode/adventure-buildings.md`).
- **Bohater odwiedza obiekt z pól `activeTiles`**, a przez `blockedTiles` nie przejdzie. Gdy pole jest na obu listach, wygrywa wejście (`pseudocode/world-code.md`). Obiekt bez wejścia gra zgłasza jako błąd danych (`pseudocode/adventure-object-base.md`).
- **`holeTiles` należą do modelu.** Grunt w tych polach rysuje sam obiekt, więc z innym modelem trzeba je zmienić.
- **Na mapie obiekt powtarza ruch `idle00`**, a obiekt bez właściciela, który można zająć, `idle01` (`pseudocode/adventure-scene.md`, `pseudocode/adventure-owned.md`).
- **Obiekt rusza się też z głębi swoich gałęzi.** Modele w jego efekcie i w efekcie granego ruchu mają własny ruch w polu `SkelAnim`, więc obiekt z pustym zestawem animacji nie musi stać (`engine/13a-effect-functions.md`, `pseudocode/attachments.md`). Ruchów wymienionych w samym modelu i w jego szkielecie badania nie wiążą z obiektem na mapie: gra czyta jego ruch tylko z zestawu (`pseudocode/adventure-scene.md`, VA 00CE1160). Nie porównano tego jeszcze z grą.

Założenia, których nie sprawdzono w grze: gra wczytuje z moda zupełnie nowy plik Shared, także taki, który powstał od czystego pliku, a edytor map pokazuje obiekt, gdy ma on własny plik `AdvMapObjectLink` w `MapObjects/_(AdvMapObjectLink)`.

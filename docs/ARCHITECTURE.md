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

## Okno

- **Nowy widok** to plik w `GUI/Views` i jeden wpis w `GUI/ViewCatalog.cs`. Widok dostaje `CoreSession` jako `DataContext`. Okna się nie zmienia.
- **Przejście do pliku** w innym widoku robi `ShellModel.Show`. Widok, który to obsługuje, implementuje `IResourceView`.
- **Historia.** „Wstecz” i „Naprzód” są wspólne dla całego okna. Widok, w którym jest kilka miejsc, implementuje `IPlaceView`: zgłasza `Leaving` przed zmianą i `Moved` po niej. Kolejność miejsc pamięta `Core/VisitHistory.cs`.
- **Karty obiektów.** Widok Obiekt to `ObjectTabsView`, a każda karta ma własny `ObjectView` z modelem i kamerą. Kart jest najwyżej 10, bo mapa zajmuje dużo pamięci. Zamknięta karta oddaje model, a ukryta nie czyta nowego spisu, dopóki ktoś na nią nie spojrzy. Obiekty z karty podpinają się pod `CoreSession` słabymi zdarzeniami, żeby nie zostawały w pamięci.
- **Pamięć programu.** `Core/Workspace.cs` opisuje otwarte karty, ostatnie i ulubione pliki, układ okna i przeglądarkę. Jest częścią `Data/settings.json`. Widok, który ma co zapamiętać, implementuje `IStateView`, a zapis następuje przy zamykaniu okna. Szukany tekst nie jest zapisywany.
- **Motyw:** `Themes/Dark.xaml` ma tylko kolory. Obok są ikony (`Icons`), pismo (`Text`) i style kontrolek (`Buttons`, `Inputs`, `Lists`, `Popups`, `Layout`). `Theme.Apply` wczytuje je dla całego programu, a okna odwołują się do nich przez `DynamicResource`.
- **Wzornik motywu** otwiera się w ustawieniach i pokazuje każdy styl. Nowy styl dopisz także tam. Koloru, kroju i rozmiaru pisma nie wpisuje się w `GUI`, czego pilnuje zestaw `Architecture`.
- **Komunikaty** zgłasza się przez `CoreSession.Messages`. Każde źródło podaje swój pełny stan, więc rozwiązany problem znika.
- **Gotowość funkcji** na ekranie startowym podają moduły w `Features`. Gdy funkcja zacznie działać, moduł ustawia jej `IsReady`.
- **Ustawienia** są w `Data/settings.json` obok programu.

## Moduły

Każdy moduł zależy tylko od `Core`. Współpracują przez kontrakty z `Core`: `Assets` czyta i zapisuje dane, `Animation` liczy położenia kości, a `Render` rysuje i odtwarza dźwięk. Rozdziały są w `docs/engine` w H5-Render.

| Moduł | Odpowiedzialność | Rozdziały badań |
|---|---|---|
| `Assets` | archiwa gry i mody, baza zasobów XDB, odczyt modeli, tekstur, szkieletów, klipów i terenu, zapis kopii i modów, wymiana modeli z edytorami | `02-files.md`, `03-database.md`, `04-serializer.md`, `05-ndb-classes.md`, `06-geometry.md` |
| `Animation` | odtwarzanie klipów, położenia kości, ruch cząsteczek i świateł efektu | `07-animation.md`, `13-effects.md` |
| `Render` | karta graficzna, scena, kamera, materiały, światło, efekty, teren, klatka i odtwarzanie dźwięku | od `08-parts.md` do `16-camera.md`, a dźwięk w `docs/pseudocode/sound.md` |

Mniejsze tematy są folderami w module, na przykład `Render/Lighting`, a nie osobnymi projektami. Nowy projekt w `src` wymaga decyzji właściciela, bo każdy to kolejny plik DLL.

## Pliki gry

- **Kontrakt** jest w `Core/ResourceLibrary.cs`, a odczyt w `Assets/Files`. `CoreSession` wczytuje spis w tle po wskazaniu folderu i udostępnia go jako `Library`.
- **Spis jest niezmienny.** Zawiera wszystkie wersje każdego pliku, od wygrywającej. Odświeżenie tworzy nowy spis. Archiwa otwiera się tylko na czas czytania, więc program ich nie blokuje.
- **Wersja do podglądu.** Użytkownik może obejrzeć przegraną wersję pliku. `WithVersions` tworzy wtedy spis, który czyta ją zamiast wygrywającej, także w modelach i scenach, które używają pliku. `CoreSession` udostępnia go jako `PreviewLibrary`, a biorą go tylko widoki Zasoby i Obiekt. Projektanci, zapis moda, wyszukiwanie i powiązania zostają przy tym, co wczyta gra. Wybór trwa do zamknięcia programu albo zmiany folderu gry.
- **Własny czytnik ZIP.** `ZipArchive` z .NET odrzuca `data.pak`, bo plików jest więcej, niż mieści licznik w ZIP.
- **Rodzaj zasobu** pochodzi najpierw z nazwy pliku, a po odczytaniu bazy XDB z typu obiektu w pliku.
- **Bez podpiętego moda.** Program pokazuje stan gry uruchomionej zwyczajnie. Mod podpięty przez edytor wygrywa zawsze, ale tego trybu jeszcze nie ma.

## Baza XDB

- **Kontrakt** jest w `Core/ResourceObject.cs`, a odczyt w `Assets/Database`. `ReadObject` czyta jeden plik wtedy, gdy ktoś go otwiera.
- **Powiązania powstają w tle.** Najpierw jest spis samych plików i można już przeglądać. Potem `WithLinks` czyta wszystkie pliki XDB i tworzy nowy spis, który zna ich typy, użytkowników i braki. `CoreSession` podmienia wtedy `Library`.
- **Własny czytnik XML.** Gra przyjmuje pliki, które czytnik z .NET odrzuca, i inaczej traktuje odwołania.
- **Typ pól nie jest sprawdzany.** Program pokazuje to, co jest w pliku. Wartości domyślnych, które gra daje brakującym polom, nie dopisuje.
- **Powiązania dotyczą tylko XDB.** Skrypty i kod gry też wskazują pliki, a tego spis nie obejmuje.

## Zawartość plików

- **Kontrakt** jest w `Core/ResourceContent.cs`, a odczyt w `Assets/Content`. `ReadContent` czyta tekstury DDS, siatki, szkielety i klipy animacji. Rodzaj pliku BIN wynika z katalogu.
- **Dane do ruchu.** Siatka ma wagi kości przy wierzchołkach, szkielet pozę spoczynkową, a klip krzywe ruchu kości i liczb.
- **Miniatury powstają w tle.** `Thumbnail` czyta najmniejszy wystarczający poziom tekstury i pamięta kilkaset ostatnich. `TilePanel` tworzy tylko widoczne kafelki.
- **Bez kanału alfa.** Miniatury i inspektor pokazują sam kolor, bo w teksturach modeli alfa często nie oznacza przezroczystości. Widok Obiekt ma do tego przełącznik.

## Podgląd 3D

- **Kontrakt** jest w `Core/ModelContent.cs`. `ReadModel` w `Assets` składa siatkę, materiały i tekstury w `ModelContent`, a `IModelRenderer` z `Render` zamienia go na obraz. Host przekazuje go przez `CoreSession.Renderer`.
- **Rysowanie do pamięci.** `Render` nie zna WPF: oddaje piksele, a `GUI/Views/ModelViewport.cs` je pokazuje i obsługuje mysz. Obraz powstaje tylko wtedy, gdy coś się zmieni.
- **Podstawowe opcje są wszędzie te same.** Każdy podgląd ma w rogu pasek `PreviewBar`: tekstury, bez tekstur, sama siatka, siatka na modelu i szkielet. Wybór trzyma `CoreSession.Preview` (`PreviewOptions`), więc działa od razu we wszystkich widokach, a po starcie programu wraca do wyglądu z gry. Nowy widok z podglądem dostaje pasek i `Options` tak jak pozostałe.
- **Bez tekstur** zostaje światło, cień i dziury z kanału alfa. Świecące dodatki, woda i niebo są samą teksturą, więc się nie zmieniają. Krawędzie trójkątów rysuje karta (`DrawEdges`). Te widoki pomagają w pracy i nie odtwarzają niczego z gry.
- **Szkielet** pojedynczego modelu podgląd odczytuje sam (`ModelBones`) i rusza nim razem z animacją. Projektant modeli podaje własny opis kości, bo pozwala do nich podpinać części. Sceny i mapy szkieletu nie pokazują, bo stoi w nich wiele modeli.
- **Strony.** Pasek pokazuje pojedynczy model z przodu, z boku i z góry, a drugie kliknięcie z przeciwnej strony (`ModelViewport.LookFrom`). Zmienia się tylko kąt kamery. Gdy zmieniony model ma inną wielkość, na przykład po odsunięciu broni, kamera zostaje w tej samej odległości.
- **Kamera bitwy.** Przycisk „Jak w bitwie” ustawia odległość, pochylenie i kąt widzenia ze zwykłego pola walki (`BattleCamera` w `Core`). Podgląd jest wtedy wycinkiem ze środka ekranu gry, więc model ma tyle samo pikseli co w grze na pełnym ekranie głównego monitora. Kółko i pochylenie mają granice z gry, a obrót jest wolny. Projektant obiektów tego przycisku nie ma, bo obiekt mapy nie stoi w bitwie.
- **Podgląd obok.** `ModelViewport.Leader` wskazuje podgląd, za którego kamerą idzie drugi. Projektant modeli pokazuje tak oryginał (`IModelWorkshop.Original`): zawsze plik z gry, także gdy zestaw zaczyna od wersji z moda. Oryginał gra swój własny ruch w swoim tempie, a zegar jest wspólny.
- **Braki są wypisane.** Wszystko, czego podgląd nie pokazuje tak, jak gra, trafia do `ModelContent.Problems` i na ekran.
- **Wzory koloru** są w `Render/Models/Model.hlsl`, a kolejność rysowania w `DrawOrder.cs`. Program karty jest kompilowany przy pierwszym rysowaniu.
- **Rodzaj materiału** (`MaterialKind`) odpowiada polu `Effect` z gry. Wybiera wzór koloru w `ModelRenderer` i miejsce w kolejce w `DrawOrder`.
- **Klatka ma do trzech przejść:** mapa cienia (`ShadowMap.cs`), odbicie sceny w wodzie, a na końcu właściwy obraz. Dwa pierwsze powstają tylko wtedy, gdy są potrzebne.
- **Cienie** rzuca i przyjmuje sam model. Gruntu w podglądzie nie ma, więc cień na nim się nie pojawia.
- **Mapa cienia ma wszędzie ten sam rzut.** W grze materiały z połyskiem, szczegółami, lustrem i na wietrze czytają ją w złym miejscu. Podgląd celowo nie powtarza tego błędu.
- **Lustra** odbijają kostkę z pola `Sky` wybranego światła. Światło bez niej nie daje odbić.
- **Test rysowania** działa tylko w Windows. Gdzie indziej jest pomijany.

### Karta graficzna i wydajność

- **Kontrakt** jest w `Core/Performance.cs`: `GraphicsSettings` zapisuje się w ustawieniach programu, a `IGraphicsOptions` spełnia `ModelRenderer`. Zmiana działa od następnego obrazu i dotyczy tylko podglądu.
- **Wybór karty.** `Render/Device/GraphicsCards.cs` bierze listę kart z DXGI, a rysować można na tych, które podaje Direct3D 9. Bez wyboru program bierze tę z największą własną pamięcią. Gdy karta odmówi, próbuje następnej.
- **Laptop z dwiema kartami** pokazuje programowi czasem tylko jedną. Dlatego wybór z listy trafia też do ustawień grafiki Windows dla `SHANTIRI.exe` (`HKCU\Software\Microsoft\DirectX\UserGpuPreferences`) i działa po ponownym uruchomieniu programu. Powrót do „Automatycznie” usuwa ten wpis. Założenie: Windows stosuje go także do Direct3D 9. Nie sprawdzono tego na takim komputerze.
- **Za mało pamięci na karcie** nie zatrzymuje podglądu: obraz powstaje wtedy w zwykłej wielkości, a w ostateczności bez wygładzania.
- **Zapasy w pamięci** (miniatury, tekstury części, przymierzane elementy) rosną z pamięcią komputera. Mnoży je `CacheBudget`.
- **Granice programu a granice gry.** Zapasy, liczba kart i dokładność podglądu to granice programu, więc można je podnosić. 65 535 wierzchołków siatki, liczba kości i wielkość tekstur wynikają z formatu gry i zostają.

## Sprawdzenie całej gry

- **`CHECK_GAME.cmd`** uruchamia zbudowany program bez okna (`Host/GameCheckRun.cs`). `Core/GameCheck.cs` otwiera każdy plik tymi samymi metodami co widok Obiekt, a modele i animacje rysuje w małym rozmiarze.
- **Raport** dzieli wyniki na błędy programu, pliki nieodczytane, braki w samej grze i uwagi do podglądu. Rodzaj wynika z początku komunikatu, więc nowe komunikaty modułów zaczynaj od „Nie odczytano”, „Brakuje” albo „Gra nie ma”, gdy czegoś nie ma na obrazie.
- **Czego nie widać, a winna nie jest ani karta, ani program,** tłumaczy `Core/InvisibleModel.cs`: przezroczysta tekstura, sama tafla wody, model o zerowej wielkości, pusta scena. Taki wynik jest uwagą, a nie błędem.
- **Próba wymiany.** Każdy model i każda animacja przechodzi raz eksport i import, bez zapisu na dysku. Różnica po powrocie to błąd programu.
- **Raport nie porównuje obrazu z grą.** Wykrywa tylko wyjątki, puste i czarne obrazy oraz to, co moduły same zgłaszają.

## Animacje

- **Kontrakt** jest w `Core/ModelAnimation.cs`. `Assets` znajduje animacje obiektu i czyta klip, `ClipAnimator` z `Animation` zamienia klip i czas na `ModelPose`, a `Render` rysuje model w tej pozie. Host przekazuje `ClipAnimator` przez `CoreSession.Animator`.
- **Skąd lista.** Animacje są w zestawach `AnimSet` postaci. Dla samego modelu program szuka ich w obiektach, które go używają, więc potrzebuje spisu powiązań.
- **Odtwarzanie** jest w `GUI/Views/AnimationPlayer.cs`, a zegar w `Core/PlaybackClock.cs`. Gdy podglądu nie widać, zegar stoi.
- **Wierzchołki liczy procesor** w `Render/Models/Skinning.cs`. Wygląd materiału się przez to nie zmienia.
- **Chód w miejscu.** Klip chodu sam przesuwa model, a gra to znosi, bo przesuwa cały obiekt. Podgląd robi to samo według `MovementSpeed`.

### Zmiana ruchu

- **Projekty.** `MoveProjects` z `Core` trzyma projekty, każdy z ruchami jednej jednostki. Jedna jednostka może mieć ich kilka, ale w modzie są ruchy z jednego: `Saved` mówi z którego, a po każdym sprawdzeniu gry program to poprawia, bo mod mógł się zmienić gdzie indziej. Zakładki, nazwy i kolejność są wspólne z projektantem obiektów: `ProjectList` w `Core` i `ProjectTabs` w `GUI`. Zapis sprzed projektów zamienia `Upgrade`: każda jednostka dostaje swój projekt.
- **Przepis, a nie klip.** `MoveEdit` z `Core` trzyma same ustawienia jednego ruchu. Zmiana liczy się zawsze od klipu z gry, więc kolejne zapisy się nie nakładają. Przepisy są w `Data/moves.json` i zapisują się same.
- **Czas** liczy `MoveTiming`: uderzenie zaczyna się 0,14 s przed pierwszym znacznikiem `action` i kończy 0,1 s po ostatnim (to założenie, bo gra tej granicy nie zapisuje), a zamach i powrót to reszta klipu. Znacznik trafienia przesuwa się razem z pozą. Z tej samej klasy korzysta oś czasu w oknie.
- **Podział.** `MoveShaper` z `Animation` liczy pozy, a `MoveStudio` z `Assets` czyta i zapisuje pliki. Łączy je kontrakt `IMoveShaper` i `Host`.
- **Klip klatka po klatce.** Gra nie zna siły ruchu ani lustra i nie miesza dwóch klipów, więc wynik jest gotowym klipem. Ma tę samą ścieżkę i ten sam numer co w grze.
- **Składanie.** `MoveMix` z `Core` mówi, z jakich ruchów powstaje ruch: klip, od którego się zaczyna, kawałek od sekundy do sekundy, część ciała z drugiego ruchu i ruchy grane po nim. `MoveMixer` robi z tego jeden klip, a dopiero potem `MoveShaper` zmienia tempo, siłę i stronę. Przejście między ruchami trwa 0,2 s (założenie programu, gra ma własne 0,3 s tylko między postawą a innym ruchem). Obrażenia padają w grze przy ostatnim trafieniu. Do marszu nic się nie dołącza, bo klip ma jedną prędkość.
- **Ruch od innej jednostki.** `BorrowedMove` z `Core` zapisuje w przepisie plik postaci i klucz jej ruchu. Gra łączy klip z kośćmi po nazwie i nie poprawia proporcji, więc `MoveTransfer` z `Animation` liczy ten ruch od nowa na szkielecie jednostki, a dalej jest on taki sam jak jej własny. Kości idą w te same strony co u dawcy i zachowują własną długość, a stopy i kroki są w skali nóg. Wzorem jest pierwsza klatka postawy obu jednostek. Broń zostaje w dłoni, w której jest w postawie, i celuje tam, gdzie broń dawcy. Do postawy ruch wchodzi i wraca przez 0,2 s (założenie programu). Obie jednostki muszą mieć tyle samo nóg i rąk, a marsz da się zastąpić tylko marszem. Ruch, który zastępuje cały inny, gra z dźwiękiem i efektem tego zastąpionego. Dołączony na końcu przynosi swój dźwięk, ale nie efekt, bo ten trzyma się kości dawcy. Jednostki pod ręką w projekcie trzyma `MoveProject.Donors`.
- **Nowy ruch.** `NewMove` z `Core` robi z nazwy klucz przepisu i zna nazwy, o które pyta bitwa. Własnej nazwy gra sama nie odtworzy, tylko skrypt. `IMoveShaper.Stand` daje postawę o wybranej długości: z oddechem z klipu `idle`, w całych powtórzeniach, żeby koniec pasował do początku, albo nieruchomą, z jego pierwszej klatki. Zamiast niej ruch może zaczynać od klipu z gry i wtedy bierze jego dźwięk, a od własnej jednostki też efekt. Smuga za bronią nie przechodzi. `MoveStudio` zapisuje nowy klip i jego opis w `Shantiri/<jednostka>/Ruchy` i dokłada wpis do zestawu, z którego jednostka bierze ruchy w bitwie. Wpis o tej samej nazwie zastępuje, bo gra bierze pierwszy. Przy zapisie dla wszystkich zmienia się zestaw z gry, a przy jednej jednostce jego kopia. Nowe ruchy nie składają się jeden z drugiego, więc nie ma kółek.
- **Dźwięk i efekt** gra uruchamia razem z klipem i nie ma pola na opóźnienie dźwięku. Dlatego `MoveScore` zapisuje przesunięty dźwięk jako nowe nagranie WAV z ciszą na początku albo uciętym początkiem, a w złożonym ruchu miesza dźwięki wszystkich kawałków. Efekt ma w grze pole `Offset`, więc wystarcza jego kopia. Dźwięki zapętlone i części efektu bez końca zostają na swoim miejscu.
- **Role kości** (stopy, dłonie, broń, lewa i prawa strona) `MoveRig` zgaduje z nazw, wag i kształtu siatki. To pomoc edytora, a nie zachowanie gry.
- **Ustawione pozy.** `MovePose` z `Core` trzyma w wybranej chwili ruchu tylko różnicę: obrót kości w jej własnym układzie i przesunięcie w układzie modelu. `PoseTrack` łączy pozy osobno dla każdej kości, więc głowa ustawiona na początku i ręka ustawiona na końcu sobie nie przeszkadzają. Do pierwszej pozy ruch wchodzi, a z ostatniej wychodzi przez 0,25 s (założenie programu, da się zmienić), najpóźniej na brzegu ruchu, bo tam łączy się on z sąsiednimi. Powtarzany ruch przechodzi od ostatniej pozy do pierwszej. `MoveShaper` dokłada pozy po lustrze i sile. Stopy zostają na ziemi, chyba że ustawiono samą nogę, a broń trzymana oburącz idzie za ustawioną ręką. Przesunięta dłoń i stopa same zginają łokieć i kolano. To pomoc edytora, a nie zachowanie gry.
- **Broń** ma w grze własną kość obok ciała, a w dłoni trzyma ją sam klip. `WeaponGrips` poznaje po ruchu, kto ją w danej chwili trzyma, i po zmianie prowadzi ją za tą samą dłonią albo za tułowiem.
- **Kogo dotyczy.** Klip może należeć do kilku jednostek, więc przed zapisem okno pyta (`KitReach`, tak jak w projektancie modeli). „Wszystkie z tymi ruchami” zapisuje klip pod ścieżką z gry. „Tylko ta jednostka” kopiuje całą drogę: `ObjectCopier` robi kopię zestawu i opisu animacji w `Shantiri/<ścieżka postaci>/`, a klip dostaje nowy numer. Pod starą ścieżką zmienia się tylko plik postaci, bo po niej gra poznaje jednostkę. Ruchy bez zmian nadal prowadzą do plików gry. Gdy postać albo zestaw zmienił już w modzie projektant modeli lub import, osobnej kopii zrobić się nie da i okno to mówi.

### Pole bitwy

- **Podział.** Cała makieta liczy się w `Core` bez okna i bez rysowania: `BattleField` zna siatkę 16 × 12, zajęte pola i proste, `BattleReach` zasięg i drogi, a `BattleStage` prowadzi obie jednostki. `BattleUnits` czyta je z gry, z projektu ruchów albo z zestawu części. Okno to `BattleView`, a siatkę i zaznaczenia rysuje `BattleGround` tym samym sposobem co pola obiektów w `TileGround`.
- **Plan zamiast klatek.** Rozkaz od razu układa cały ciąg ruchów obu stron z chwilami w milisekundach, tak jak gra. Podgląd pyta tylko, co widać w danej chwili, więc pauza i prędkość niczego nie zmieniają w przebiegu.
- **Dwa modele naraz.** `IAnimator.GetPose` z listą `BattleActor` łączy pozy jednostek w jeden model sceny. Przejście między czekaniem a marszem trwa 300 ms i miesza kości, a atak, trafienie i śmierć zaczynają się od razu, jak w grze.
- **Mysz.** `ModelViewport` podaje promień pod kursorem (`SceneRay`), a `BattleStage.Point` mówi, czy to pole, czy jednostka. Strona, z której wskazuje się przeciwnika, wybiera pole do ciosu.
- **To nie walka.** Nie ma tur, obrażeń ani zdolności. Wielkość, szybkość, lot i teleport są z opisu stwora i można je zmienić. Szybkość zero podnosimy do jednego, żeby jednostkę dało się przesunąć.

## Efekty

- **Kontrakt** jest w `Core/EffectContent.cs`. `EffectReader` z `Assets` czyta nagrania i obrazki, `EffectAnimator` z `Animation` liczy z nich cząsteczki i światła jednej chwili, a `Render` je rysuje. Wynik trafia do `ModelPose`.
- **Tylko czas decyduje o obrazie.** Program nie pamięta poprzedniej klatki, więc animację z efektem można przewijać w obie strony.
- **Powtórzenia.** Efekt z końcem rusza od nowa razem z klipem, a efekt bez końca trwa dalej. Dlatego zegar liczy powtórzenia.
- **Jedna kolejność.** Cząsteczki i części przezroczyste są rysowane razem, od najdalszych. Pilnuje tego `ModelRenderer`, a `SpriteRenderer` rysuje same cząsteczki.
- **Modele w efekcie** mają własny klip, opóźnienie i liczbę powtórzeń. `ModelRenderer` rysuje je razem z obiektem jako jedną scenę, więc kolejność części jest wspólna.
- **Efekt otwarty osobno** dostaje pustą scenę: `ModelContent` bez części, tylko z pudełkiem dla kamery. Dzięki temu gra tym samym odtwarzaczem co animacja postaci.
- **Animacja modelu z efektu** jest zapisana w efekcie, a nie w modelu. Dlatego `AnimationReader` szuka jej w plikach, które używają modelu.
- **Ruch tekstury i kołysanie** na wietrze i wodzie liczy `Render/Models/TextureMotion.cs`, niezależnie od animacji. Zmiany siatki, które nie zależą od czasu, robi raz `MaterialShape.cs`.
- **Smugi za bronią** liczy `TrailAnimator` z `Animation` jako gotową siatkę. Gra dokłada do nich próbkę w każdej klatce, a program odtwarza je co 1/60 sekundy wstecz.
- **Deszcz i śnieg** powtarzają się wokół kamery. Miejsce wybiera `SpriteQuads`, bo dopiero `Render` zna kamerę. Deszcz zapisany w świetle sceny to osobny wzór i liczy go `RainDrop`.
- **Słońce i chmury** należą do światła sceny (`SceneLight`). Odblaski liczy `SunGlare` na gotowym obrazie, a chmury mnożą kolor mapy cienia.
- **Światła efektu** dodają się do światła sceny w programie wierzchołków, najwyżej 16 na jedną część. Gdy sięga jej więcej, zostają najbliższe.

## Dźwięki

- **Kontrakt** jest w `Core/SoundContent.cs`. `ReadSound` w `Assets` czyta obiekt `Sound` albo `Music` razem z próbkami, a `ISoundPlayer` z `Render` je odtwarza. Host przekazuje go przez `CoreSession.Sounds`.
- **Własny odczyt formatów.** `WaveReader` zna WAV bez kompresji, IMA ADPCM i MS ADPCM, a `VorbisReader` pliki OGG. Plików MP3 program nie odtwarza i mówi to wprost.
- **Muzyka** leży w folderze gry poza archiwami, więc nie ma jej w spisie plików. Program czyta ją tylko przez obiekt `Music` i tylko z folderu gry.
- **Odtwarzanie.** `SoundMixer` miesza dźwięki, a `SoundPlayer` oddaje wynik Windows przez `winmm.dll`. Urządzenie jest otwarte tylko wtedy, gdy coś gra. Komputer bez głośników dostaje komunikat, a reszta programu działa.
- **Dźwięk animacji** pilnuje `AnimationPlayer`. Po pauzie i przewinięciu dźwięk rusza od miejsca, w którym jest animacja, według reguły spóźnienia z gry. Prędkość podglądu zmienia też wysokość dźwięku.
- **Dźwięki sceny i mapy** mają dwa etapy. `SceneReader` i `MapSounds` zapisują w `SceneContent.Sounds` same odnośniki, a `ReadSceneSounds` czyta próbki osobno, więc obraz na nie nie czeka. Kontrakt jest w `Core/SceneSounds.cs`.
- **`SceneVoice`** z `Render` gra tło, muzykę i dźwięki obiektów według zegara sceny i kamery. Teren mapy wybiera tło i utwór przez `SoundGrid`. Podgląd łączy z tym `SceneSoundtrack` w `GUI`.
- **Skąd bierze się tło.** Miasto ma je w tabeli ras z `UIGameRoot`, arena w swoim pliku, a mapa w kafelkach terenu. Menu główne ma w grze samą muzykę.
- **Czego nie słychać.** Program nie losuje głośności i wysokości. Muzyki walki na arenie nie ma, bo gra wybiera ją według ras obu stron. Zestaw `AmbientSoundSet` otwarty osobno nie gra jako całość, ale każdy jego dźwięk da się odsłuchać po zaznaczeniu go w drzewie.

## Sceny

- **Kontrakt** jest w `Core/SceneContent.cs`. Menu główne, miasta i areny gra zapisuje tak samo, jako `ArenaDesc`, więc czyta je jeden `SceneReader`.
- **Scena to pusty `ModelContent`** z wypełnionym polem `Scene`. `SceneAnimator` wkłada jej modele do `ModelPose`, tak samo jak modele efektu. Dzięki temu scena ma ten sam odtwarzacz i tę samą kolejność rysowania.
- **Mgła i kopuła nieba** działają tylko w scenie. Pojedynczy model ze światłem, które je ma, wygląda jak dotąd.
- **Gotowe światło** (lightmapa) zastępuje w części zwykłe tło i nieruchome światła sceny. Światła efektów dalej na nią padają.
- **Mapa cienia** obejmuje w scenie to, co widzi kamera, najdalej 200 jednostek. Na oddalonej mapie sięga dalej.
- **Wskazywanie obiektów.** Każdy model sceny zna swój `SceneObject`, czyli element listy obiektów pliku. `ObjectFinder` z `Render` szuka najbliższego trójkąta, który widać pod kursorem, a `ReadSceneObject` z `Assets` podaje nazwę i plik. Obiekt bez własnego modelu ma w scenie `SceneMark`.

## Mapy

- **Mapa to też scena.** `MapReader` z `Assets/Maps` składa piętro mapy (`AdvMapDesc`) w `SceneContent`. Nieruchome modele są w `Props`, a ruszające się w `Actors`. Jeden model stoi w wielu miejscach.
- **Teren** czyta `Terrain`. `TerrainTiles` układa z niego grunt i morze, `Crags` stawia skały, `Surf` fale przy brzegu, a `GroundMesher` kładzie wszystko na wysokości terenu i miesza tekstury. Wynik to zwykły model, więc `Render` nie wie, że to teren.
- **Ruch na mapie** (pogoda, rozbryzgi, piana i ptaki) dokłada `MapLife` jako zwykłe modele sceny z opóźnieniem albo drogą. Porusza nimi `SceneAnimator`.
- **Wygląd obiektów** (bohater, miasto, kopalnia, potwór) wybiera `MapLooks`. Obiekt, którego wyglądu nie ma, trafia do ostrzeżeń, a reszta mapy się pokazuje.
- **Szybkość.** Dane modelu są na karcie raz, a miejsce dostaje dopiero program karty (`PlacedPart`). Potwory z tym samym modelem i ruchem mają wspólną pozę. Części poza obrazem i mniejsze niż punkt nie są rysowane.
- **Podziemia** to osobne odczytanie tej samej mapy. Piętro wybiera przełącznik nad podglądem.
- **Kamera z gry** przychodzi w `ModelPose.Camera`. `ModelViewport` idzie za nią, dopóki użytkownik nie ruszy obrazu.

## Projektanci i edycja

[Projektanci](PURPOSE.md) nie mają osobnego projektu. Opis składanego obiektu jest w `Core`, okna w `GUI`, podgląd w `Render`, a zapis kopii i moda w `Assets`.

### Projektant obiektów

- **Projekty.** `MapObjectProjects` w `CoreSession` wie, które projekty są, które mają zakładki i jakie pliki do nich odłożono. Zapisuje je przy każdej zmianie w `projects.json`, obok ustawień. Plik z widoku Zasoby można dodać do dowolnego z nich albo zacząć od niego nowy: `AddWith` wstawia go wtedy w pierwsze miejsce, do którego pasuje (`MapObjectSlot.Find`). Projekt trzyma tylko różnice względem pliku, od którego zaczął, więc po zapisie obiektu w modzie jest pusty.
- **Gałąź.** `BranchNode` idzie po odnośnikach klocka aż do końca. Odnośniki jednego pliku czyta `FileLinks` w `Assets`, a `LinkField` wymienia znane pola, dzięki czemu widać też miejsca puste. Podmiana w głębi gałęzi zmienia jeden `href` w lokalnej kopii pliku, a reszta pliku zostaje co do bajtu.
- **Pliki projektu.** `MapObjectDesign.Files` trzyma pliki inne niż w grze pod ich ścieżkami z gry, więc cofanie obejmuje także je. `Attach` nakłada je na spis przez `WithFiles` i z tego spisu czyta podgląd. Zapis i porównania biorą spis bez nich.
- **Folder projektu.** `ProjectFolder` układa w `Data/Projects/<nazwa>` te same pliki oraz kopie wszystkiego, do czego prowadzą podpięte klocki. Gałąź klocka z szablonu kopiuje dopiero przycisk „Kopiuj”. Zmiany z innych programów wczytuje po powrocie do okna. Kopię, której nikt nie zmieniał, poznaje po `kopie.json` i odświeża ją, gdy zmieni się plik w grze.
- **Pliki z dysku.** `FileImporter` robi z obrazu teksturę, z nagrania dźwięk, a do obiektu XDB dobiera pliki, które wskazuje i które też są na dysku. Do zapisu leżą w `Shantiri/Nowe`.
- **Model z biblioteki.** `ModelBuilder` robi z pliku `.glb` nowy obiekt Model: zaczyna od pustego modelu i siatki, a resztę dopisuje do niego `ModelImporter`, ten sam, który zmienia modele z gry. Model nie ma szkieletu ani animacji i dostaje wielkość podaną w procentach. Leżący z boku albo wiszący w powietrzu staje na ziemi na środku. Bryły `AIGeometry` nie ma, a gra używa wtedy pudełka z `Size` i `Center` (H5-Render: `docs/pseudocode/adventure-object-base.md`, VA 004B6F10).
- **Czysty plik.** `BlankMapObject` daje szablon, którego nie ma w grze: puste miejsca na klocki i wartości początkowe pól z rejestru gry. Dalej działa ten sam `MapObjectDesign`, co przy obiekcie z gry.
- **Właściwości.** `MapObjectProperty` opisuje proste pola każdego typu. Wartości do wyboru zbiera z obiektów gry tego samego typu, zamiast trzymać własne listy.
- **Szablon.** `MapObjectType` wymienia typy Shared, z których można zrobić obiekt, a `MapObjectSlot` miejsca na klocki i typ pliku, który do nich pasuje.
- **Opis.** `MapObjectDesign` jest niezmienny. Trzyma szablon i jego zmienione pola, więc cofanie to powrót do poprzedniego opisu, a nieznane pola zostają nietknięte. Tu są też ostrzeżenia, na przykład o braku wejścia albo o animacjach innego modelu.
- **Ruchy z głębi.** `MapObjectMotion` zbiera ruchy ze wszystkich klocków obiektu, także z modeli w efekcie, i mówi przy każdym, czy gra odtworzy go z tego miejsca. Klocek „Animacje” pokazuje tę listę i prowadzi do miejsca w gałęzi. Gdy pasujący ruch jest tylko tam, skąd gra go nie bierze, „Dopasuj do modelu” robi z niego w projekcie nowy zestaw z `idle00`.
- **Dopasowanie.** Animacje, dziury w gruncie i pola podpowiada obiekt z gry, który ma ten sam model. Program niczego nie zmienia sam, tylko daje przycisk.
- **Podgląd.** Obiekt rysuje ten sam `ModelViewport`, co wszędzie. Pola mapy dokłada `TileGround` jako drugi model.
- **Zapis.** `MapObjectWriter` tworzy `MapObjects/Shantiri/<nazwa>/` z plikiem Shared i tekstami, a obok wpis `AdvMapObjectLink` dla edytora map. Obiekt z gry się nie zmienia. Ścieżka powstaje z nazwy projektu przy pierwszym zapisie i potem jest stała, bo mapy znają obiekt po ścieżce. Gdy zmienił się plik gry, program pyta przed zapisem, kogo ma to dotyczyć. Przy „tylko ten obiekt” zmienione pliki gałęzi i te po drodze do nich `ModelMover` przenosi do tego samego folderu, więc inne obiekty dalej używają plików gry. Przy „wszędzie” (`KeepsPaths`) zmienione pliki gry mają w modzie swoje ścieżki z gry, a do folderu obiektu idą tylko nowe. Pliki bez zmian zostają odnośnikami do gry. Zmienione pliki, do których obiekt już nie prowadzi, nie trafiają do moda, a w folderze projektu idą do `_nieuzywane`.

### Projektant modeli

- **Zestaw.** `ModelKit` opisuje jedną jednostkę: miejsca na części, cięcie, własne części, warianty i wygląd na podglądzie. `ModelKitStore` trzyma go w `Data/Kits/<nazwa>` jako `zestaw.json` i pliki `.glb` własnych części. Części z gry w nim nie ma, jest tylko przepis na cięcie: numer miejsca dla każdego trójkąta. Skrót siatki pilnuje, żeby przepis nie trafił na inny model.
- **Cięcie.** `CutPlanner` dzieli model według nazw kości. Osobna siatka, na przykład broń, jest osobnym miejscem, razem z tym, co w innych siatkach rusza się z kością tej broni, na przykład z owijkami. Broń i tarcza z własną kością są osobnym miejscem także wtedy, gdy leżą w siatce ciała, jak u Chłopa z Renegatów. Spódnica tuniki, która jest osobnym kawałkiem siatki i ma pod sobą nogi, idzie cała z tułowiem, razem z podszewką i szwami, choć po części rusza się z udami. Granice można poprawić pędzlem na podglądzie, dopóki zestaw nie ma własnej części, która kończy się na linii cięcia.
- **Źródło.** Zestaw czyta oryginał z plików gry, z pominięciem tego, co zapisało w modach SHANTIRI, więc zapisany wygląd nie zmienia cięcia. Cudze mody liczą się jak gra.
- **Wersja z moda.** Nowy zestaw może zacząć od modelu, który SHANTIRI zapisało w modzie, na przykład po imporcie z Blendera. `ModelDesigner.FindCopy` porównuje pliki modelu z oryginałem i pakuje te z moda do `ModelCopy`: jednego pliku `.shantiri` w folderze zestawu, z nazwą zależną od zawartości. Kopia jest potrzebna, bo zapis wyglądu zastępuje w modzie te same pliki. Ruchów w niej nie ma, zostają z gry. Zapis takiego zestawu dokłada do moda wszystkie pliki kopii, których wygląd nadal używa. Nowsza wersja modelu wymaga nowego zestawu.
- **Krawędź.** `CutEdge` zna punkty na linii cięcia, ich normalne i wagi kości. Część, która ma tam te same punkty, zamyka się bez szpary i nie rozchodzi w ruchu. Drobne przesunięcia `PartReader` dociąga, a punkty, które zostały bez pary, zgłasza.
- **Części główne i dodatki.** Miejsca z cięcia tworzą pełny model, więc zawsze coś w nich jest: część z gry albo własna. Puste miejsce trzeba wybrać, a program o nim przypomina. Dodatek leży na modelu, niczego nie zastępuje i nie ma krawędzi do sprawdzenia. Na liście dodatki są w grupach (`KitGroup`), które program proponuje według kości i położenia. Grupa tylko porządkuje listę.
- **Ruch części.** `KitMotion` mówi, skąd część bierze wagi kości: z pliku, z najbliższych miejsc ciała albo z jednej kości. Kość można wybrać z listy albo wskazać na modelu. Liczy to `PartRig`, już po ustawieniu położenia, więc zapis w modzie dostaje zwykłe wagi. Ruch wybiera się dodatkom i miejscom, które nie łączą się z ciałem, na przykład broni (`ModelKit.CanChooseMotion`). Części przy linii cięcia muszą mieć te same wagi co reszta. Broń przeniesiona do innej kości trafia do niej tym miejscem, za które trzymała ją poprzednia, a większa dłoń z proporcji przesuwa ją, ale nie powiększa. Część z pliku bez kości rusza się w całości z najbliższą.
- **Kopia i odbicie.** Drugi egzemplarz dodatku to osobna część z własnym położeniem i ruchem, która korzysta z tego samego pliku `.glb`. Odbicie zamienia też kości lewe z prawymi. Pary znajduje `BoneSides` po nazwach, a polskie nazwy na liście daje `BoneNames`.
- **Kolory.** `PartDyer` znajduje główne kolory części, licząc tylko to, co widać na siatce, i zmienia wybrany na inny (`KitDye`). Każdy piksel zostaje tyle samo razy jaśniejszy albo ciemniejszy od średniej, więc cienie, brud i wzór nie znikają. Zmiana powstaje w kopii tekstury z własną nazwą, a plik `.glb` się nie zmienia. Tekstura z gry nigdy się nie zmienia: część w nowym kolorze dostaje w modzie własną kopię, a materiały bez zmian dalej wskazują pliki gry.
- **Malowanie części z gry.** Pierwsza zmiana koloru dokłada do zestawu część `KitPart.IsPainted`. To oryginalna część tego samego miejsca w innych kolorach. Nie ma pliku ani własnych trójkątów, więc idzie za cięciem i za ukrytym ciałem. Część bez zmian zostaje na liście jako „Z gry”.
- **Fragmenty.** Na jednej teksturze leży zwykle kilka rzeczy, na przykład kaptur i twarz. `TextureMap` dzieli teksturę na wyspy: trójkąty, które mają na niej wspólną krawędź. Wyspy, które się nakładają, jak lewa i prawa strona ciała, są jednym fragmentem i malują się razem. `KitDye.Spot` wskazuje fragment punktem na teksturze, a kolor fragmentu wygrywa z kolorem całej części. Lista pokazuje fragmenty od 2% powierzchni, gdy razem obejmują większość części.
- **Paleta.** `KitPalette` ma kolory proponowane dla każdej z ośmiu frakcji, zmierzone na oryginalnych teksturach jej jednostek, i paletę ogólną. Frakcję podpowiada folder modelu. `ColorBoard` to plansza do mieszania własnego koloru. Próbki i plansza są rozjaśnione jak w świetle gry, a do tekstury trafia kolor ciemniejszy, widoczny jako kod.
- **Kawałki.** `PieceFinder` mówi, co zaznacza kliknięcie: osobną bryłę siatki razem z tym, co na niej leży, cały materiał albo trójkąty pod pędzlem. Bryła, która jest prawie całą częścią, dzieli się dalej na płaty z osobnym miejscem na teksturze. Drobiazg, na przykład szew, idzie z tą bryłą, z którą dzieli kości, a dopiero potem z bliższą. `KitPart.Removed` pamięta usunięte trójkąty, więc plik `.glb` i siatka z gry się nie zmieniają i wszystko można przywrócić. Wydzielony kawałek jest dodatkiem: z części z gry powstaje przepis `KitOrigin`, a z własnej części druga pozycja z tym samym plikiem i odwrotnym `Removed`. Kawałek zrośnięty z resztą zostawia dziurę, a program o tym uprzedza.
- **Materiał.** `KitFinish` przy części ma tylko te pola, które ktoś zmienił. `PartFinisher` robi z nich materiał na podgląd, a `MaterialImporter` te same pola materiału w modzie. Maska połysku powstaje z tekstury części, tak jak w materiałach z gry, więc metal błyszczy mocniej niż szwy. Krycie trafia do kanału alfa kopii tekstury, a na przezroczystych częściach gra nie rysuje połysku.
- **Własna tekstura.** `KitTexture` zastępuje obraz jednego materiału części plikiem PNG z folderu zestawu. Nazwa pliku zależy od treści, więc „Cofnij” ma do czego wrócić, a stare pliki `ModelKitStore.RemoveOldTextures` usuwa przy starcie programu. Zapis do PNG daje obraz razem ze zmienionymi kolorami. Program pilnuje potem tego pliku i czyta go po każdym powrocie do okna.
- **Malowanie pędzlem.** `PaintStroke` prowadzi pędzel po modelu, a `PartPainter` przelicza miejsce w przestrzeni na piksele tekstury. Malowanie jest osobnym obrazem PNG w folderze zestawu (`ModelKit.Paint`), więc można je zetrzeć gumką, a tekstura spod spodu się nie zmienia. W trakcie pociągnięcia podgląd dostaje sam obraz z pamięci, a zapis powstaje po puszczeniu przycisku. Malowana kopia małej tekstury ma boki dwa razy dłuższe.
- **Obrazki.** `KitDecal` pamięta plik, trójkąt pod środkiem, wielkość i obrót. Obrazek idzie więc za częścią, a zmienić go można w każdej chwili. Trafia na ściany zwrócone w jego stronę, także za szwem tekstury. Tam, gdzie kilka miejsc modelu ma ten sam kawałek tekstury, na przykład lewa i prawa strona ciała, malowanie i obrazek widać we wszystkich naraz.
- **Kolejność warstw.** Najpierw tekstura z gry albo własna, potem kolory, malowanie, a na końcu obrazki. Zapis tekstury do PNG daje wszystko w jednym obrazie, a po powrocie z edytora warstwy nie nakładają się drugi raz.
- **Proporcje.** `KitProportions` należy do wyglądu, więc każdy wariant ma własne. `BodyShape` rozpoznaje po nazwach kości głowę, barki, ręce, dłonie, tułów i nogi. Każda kość ma swoje przekształcenie, a wierzchołek miesza je według wag, tak samo jak w ruchu. Dlatego przejścia są gładkie, a punkty na linii cięcia trafiają w obu częściach w to samo miejsce. Kości i animacje się nie zmieniają. Barki poszerzają tułów i skracają samo ramię, więc dłoń dalej trzyma broń. Zwierzęta i modele bez rąk mają tylko te suwaki, które coś u nich znaczą.
- **Ukrywanie ciała.** Gdy dodatek ma to włączone, `BodyCover` pomija trójkąty ciała, które część zasłania w każdym sprawdzonym miejscu i z każdej strony. Liczy się to w pozie z siatki. Przy brzegu części ciało zostaje, a własnych części głównych i broni to nie dotyczy.
- **Losowanie.** Miejsce albo grupa z kłódką (`ModelKit.Locked`) zostaje przy losowaniu bez zmian.
- **Położenie.** `KitPlace` przy części mówi, jak ją przesunąć, obrócić, powiększyć i docisnąć do ciała. Plik `.glb` się nie zmienia, a poprawka jest wspólna dla wszystkich wariantów. Liczy ją `PartPlacer`, a z wyniku korzystają tak samo podgląd, kafelki i zapis w modzie. Przy linii cięcia poprawka gaśnie, więc krawędź zostaje zamknięta. Wagi kości się nie zmieniają, dlatego część przesunięta na inne miejsce ciała nadal rusza się ze starym, dopóki nie dostanie innej kości.
- **Kształt.** `KitShape` przy części mówi, jak ją wydłużyć, pogrubić, zwęzić na końcu i wygiąć, wzdłuż której osi i od którego jej miejsca. Liczy to `PartShaper`, przed położeniem z `KitPlace`. Oś zapisuje się razem z ustawieniami, więc usunięcie kawałka części nie przesuwa kształtu. Długie boki trójkątów dostają nowe wierzchołki, bo siatka zgina się tylko w wierzchołkach. Przy linii cięcia zmiana gaśnie, więc krawędź zostaje zamknięta.
- **Dosuwanie i dociskanie.** Ciało to siatki modelu bez tych, które mają własną kość, na przykład broni. „Dosuń do ciała” przesuwa całą część, aż się go dotknie. „Dociśnij kształt” wygina i spłaszcza to, co leży blisko, a co odstaje daleko, na przykład rondo kapelusza, zostawia. Obie rzeczy liczą się w pozie z siatki, więc w ruchu mocno dociśniętą część ciało może przebić. Rzadziej, gdy część rusza się jak ciało pod spodem.
- **Uchwyty.** `PlaceGizmo` rysuje je na podglądzie i zamienia ruch myszy na zmianę położenia. Idą za średnim ruchem kości części, więc działają w każdej klatce animacji. Pole między dwiema strzałkami przesuwa w jednej płaszczyźnie. Kierunki uchwytów to osie świata, bo w widoku z przodu albo z boku tylko one leżą równo. Po wyłączeniu „Uchwyty prosto” są to osie części, te same co na suwakach.
- **Części innych jednostek.** `ModelDesigner.FindRelatives` porównuje szkielety wszystkich modeli z gry. Model zmieniony w modzie jest na liście dwa razy, jako oryginał i jako wersja „z moda”. Tak samo można połączyć nową i oryginalną wersję tej samej jednostki. Kość jest wspólna, gdy ma tę samą nazwę, tę samą nadrzędną i tę samą proporcję długości (`BoneMatch`). Model trafia na listę od 60% wspólnych kości. Uproszczonych modeli z mapy przygody, z `_LOD` w nazwie, program nie pokazuje.
- **Model z zasobów.** `ModelDesigner.FindUse` znajduje model zaznaczonego pliku i mówi przy każdym zestawie, co można z nim zrobić. Zestaw tego samego modelu się otwiera. Z modelu o pasującym szkielecie bierze się części. Każdy inny, na przykład broń albo posąg, `IModelWorkshop.Take` dodaje w całości jako dodatek: bez własnych kości i z własną teksturą. Wybór pokazuje `KitChoice` w widoku Zasoby.
- **Przeliczanie.** Każdy wierzchołek trafia tam, gdzie leży względem swoich kości, więc inna wielkość i poza nie przeszkadzają. Kość, której jednostka nie ma, oddaje siatkę najbliższej nadrzędnej. `RelativeModel` dzieli drugi model tym samym cięciem, co zestaw, a krawędź zamyka `CutEdge`.
- **Przepis zamiast kopii.** Część z gry zapisuje się w zestawie jako `KitOrigin`: ścieżka modelu, skrót jego siatki i numery trójkątów. Siatkę i materiał program czyta za każdym razem z gry. Część z wersji z moda czyta z `ModelCopy` w folderze zestawu i zawsze dostaje własną teksturę, bo tamten mod może zniknąć. W modzie materiał jest odwołaniem do tego z gry, a po zmianie koloru kopią z własną teksturą. Własna część z zestawu innej jednostki jest zwykłym plikiem `.glb`, już z jej położeniem i ruchem.
- **Szkielet na podglądzie.** `BoneOverlay` rysuje kości na gotowym obrazie, w tej samej pozie i z tej samej kamery (`ScreenView`), co uchwyty z `PlaceGizmo`. Kość, której siatka z gry nie używa (`ModelBone.IsFree`), jest pokazana rombem jako wolny zaczep. Zaznaczona kość mówi, co się z nią rusza, i przyjmuje dodatek z listy albo z pliku. Podpięcie to zwykły `KitMotion` z jedną kością, a przy efekcie `KitEffect.Bone`.
- **Rozpoznanie miejsca.** `GuessSlot` patrzy kolejno na nazwę obiektu, na kość, której używa tylko osobna siatka, i na punkty wspólne z krawędzią.
- **Dodawanie.** Pliki `.glb` można wskazać albo upuścić na okno od razu w składaniu, także kilka naraz i całe foldery. Program kopiuje je do folderu zestawu, więc oryginał z Blendera nie jest już potrzebny. Pojedynczy plik, przy którym trzeba coś wybrać albo poprawić, otwiera krok „Dodaj część do zestawu”. Tego samego pliku program nie dodaje dwa razy. Nowa część, także z biblioteki i z innego modelu, trafia tylko na swoją listę z napisem „nowa”, a zakłada ją użytkownik (decyzja właściciela z 26 grudnia 2026). Od razu na modelu jest tylko kopia i odbicie dodatku, bo powstają po to, żeby je zaraz ustawić.
- **Efekt przy części.** `KitEffect` należy do części i pamięta tylko plik efektu, wielkość, tempo i miejsce: wzdłuż całej części, przy wskazanym trójkącie albo przy wskazanej kości. `EffectPlacer` liczy z tego miejsce względem kości, już po zmianie położenia części i proporcji. Nowy efekt na mieczu zaczyna za rękojeścią, a na drzewcu trzymanym w środku leży przy końcu roboczym. Nagranie bywa daleko od początku układu, więc `UnitMoves.FindShape` znajduje jego środek i to on trafia na część. Efekt przy kości staje w środku tego kawałka ciała, którym ona rusza, i nie zależy od kształtu części. Znika jednak razem z nią. Gra zna efekt tylko w animacji, dlatego dostaje go każda animacja jednostki, razem z tym, który już ma. Świateł gra nie przyczepia do zwykłych kości, więc zostają pominięte.
- **Tempo i pożyczony ruch.** `KitMove` należy do wyglądu, więc każdy wariant ma własne ruchy. Tempo zmienia pole `SpeedFactor`, z którego gra liczy też chwilę ciosu i prędkość marszu. Pożyczony ruch pasuje po nazwach kości. Gdy kości mają inną długość, w modzie powstaje kopia klipu z przeliczonym położeniem, a w pozostałych przypadkach animacja wskazuje klip z gry.
- **Kogo dotyczy ruch.** Kilka jednostek może mieć w grze te same animacje, na przykład Chłop i Milicjant. Program pyta wtedy przed zapisem (`KitReach`). Przy „tylko ta jednostka” `ObjectCopier` robi w modzie kopie zestawu animacji i zmienionych klipów, a postać i opis z mapy wskazują te kopie. Przy „wszystkie” zmienione pliki mają swoje ścieżki z gry.
- **Dźwięki.** Dźwięk należy w grze do animacji (`BasicSkelAnim.Sound`), dlatego `KitSound` jest częścią `KitMove`, a pytanie `KitReach` dotyczy go tak samo jak ruchu. Zapis tworzy w modzie nowy obiekt `Sound` i kieruje na niego animację, więc inne jednostki z tym samym dźwiękiem zostają przy swoim. Własne nagranie leży w folderze zestawu, a program przyjmuje tylko takie, które sam umie odczytać.
- **Składanie.** `ModelWorkshop.Compose` układa wybrane części w scenę i oddaje ją tej samej ścieżce, co import z `Wymiany modeli`. Dlatego model złożony z samych części z gry nie zmienia żadnego pliku, a wierzchołki części, których nikt nie ruszał, zostają co do bajtu.
- **Mapa przygody.** Gra ma tam dla stworzenia osobny, prostszy model z `_LOD` w nazwie. `UnitFiles` idzie po powiązaniach od modelu, przez postać i wygląd stworzenia, do stworzenia i jego `AdvMapMonsterShared`. Zapis nie przerabia prostszego modelu, tylko kieruje ten plik na model z bitwy, a zestaw animacji zostaje z mapy. Robi to wtedy, gdy oba szkielety mają co najmniej 90% wspólnych kości (`BoneMatch`), i tylko przy zmienionym modelu. Wyłącza to `ModelKit.IsOnMap`. `ModelKit.MapLimit` to najwięcej trójkątów na mapie. Gdy model z bitwy ma ich więcej, `MapModel` zapisuje obok niego uproszczoną kopię z `_mapa` w nazwie, z tym samym szkieletem, materiałami i teksturami. `MeshSimplifier` ściąga krawędzie do jednego z ich końców, więc każdy wierzchołek, który zostaje, ma te same kości i miejsce na teksturze. Bez uproszczenia gęsty model rysuje się na mapie w całości dla każdej grupy, więc program o tym uprzedza.
- **Ikona.** `KitIcon` należy do wyglądu i pamięta samo ujęcie: kamerę, animację i jej chwilę. Obrazek rysuje się od nowa, więc zawsze pokazuje obecny wygląd. Kamerę ustawia się w ramce na podglądzie (`ModelViewport.Framed`), a pierwszy kadr na głowę proponuje `FindPortrait`. `IconPainter` rysuje model na czarnym i na białym tle, z różnicy liczy przezroczystość i dokłada czarny obrys. Zapis podmienia plik DDS każdej wielkości ikony, którą ma jednostka, z tym samym nagłówkiem i formatem. Gdy tego samego obrazka używa inny obiekt, program wymienia go po zapisie.
- **Jeden zapis.** Mapa i ikona należą w modzie do tego samego modelu, co siatka. Dlatego „Przywróć oryginał” cofa wszystko naraz, a zapis bez którejś z tych rzeczy zdejmuje ją z moda.
- **Zapis.** Wygląd zastępuje w modzie model jednostki pod jego ścieżką z gry. „Przywróć oryginał” usuwa go z moda.

### Biblioteka

- **Katalog.** `PartLibrary` trzyma w `Data/Library` pliki `.glb`, a obok każdego plik `.json` z etykietami, więc element można skopiować razem z nimi. Plik wrzucony do folderu ręcznie też staje się elementem. Takiego samego pliku program nie dodaje dwa razy.
- **Etykiety.** `LibraryItem` ma rodzaj (`LibraryKind`), jednostki, do których pasuje, albo znak, że jest uniwersalny, frakcję i własne etykiety. Folderów w programie nie ma, bo jedna rzecz może pasować do kilku jednostek naraz.
- **Rozpoznanie.** `AssetReader` czyta plik i proponuje rodzaj: najpierw z nazw, a potem z kości, które ruszają siatką. `ModelDesigner.FindUnits` porównuje szkielet z pliku ze szkieletami jednostek z gry, tą samą miarą co części innych jednostek (`BoneMatch`, od 60%). Rzecz bez kości jest uniwersalna. Propozycję można poprawić, a poprawki program już nie zmienia.
- **Wspólna półka.** `LibraryShelf` czyta elementy i rysuje miniatury w tle, a korzystają z niej widok Biblioteka i panel „Z biblioteki” w projektancie modeli. Miniatury są zapisane w folderze `.miniatury`. Element w świetle biblioteki (`SceneLight.Plain`) wygląda inaczej niż w grze, bo tu ma go być po prostu dobrze widać.
- **Dodanie do zestawu.** `IModelWorkshop.TakeFile` robi z elementu części tego zestawu. Cały model z pasującym szkieletem dzieli tym samym cięciem, co zestaw. Pojedynczą rzecz z kośćmi przelicza na kości jednostki. Rzecz bez kości ustawia `LooseFitter`: broń i tarczę według kształtu i dłoni w pozie stojącej, a resztę przy kości, na którą wskazuje rodzaj. To pomoc w programie, a nie zachowanie gry, i zawsze można ją poprawić w zakładce „Położenie”.
- **Inna poza.** Pokrewne jednostki mają te same kości, ale siatkę połączoną z nimi czasem w innej pozie: Zbrojny ma ręce rozłożone, a Fanatyk z Renegatów stoi z bronią w ręku. `BindFit` poznaje to po tym, że każda kość leży względem nadrzędnej tak samo jak w grze, i przelicza siatkę kość po kości.
- **Osobne bryły.** Gdy model z pliku ma inną siatkę niż jednostka, bryły ruszane tą samą jedną kością, na przykład naramiennik z okuciami, trafiają razem do jednego miejsca. Bryły, przez które przechodzi linia, dzielą kości, o ile nikt nie przesunął linii zestawu pędzlem.
- **Kopia.** Zestaw dostaje własny plik `.glb`, więc zmiana albo usunięcie elementu w bibliotece niczego w nim nie psuje. Pliki gry powstają dopiero przy zapisie moda.
- **Przymiarka.** Panel „Z biblioteki” ma własny podgląd i animację. `IModelWorkshop.Try` składa jednostkę z dopasowanymi częściami bez zapisywania czegokolwiek w zestawie. Zmiana zaznaczenia przerywa niepotrzebne już dopasowanie. Przymiarka zawsze pokazuje dokładność wybraną na liście, więc do zestawu trafiają gotowe, już policzone części.
- **Granica trójkątów.** `SceneSimplifier` upraszcza cały plik przed podziałem na części, tą samą metodą co model na mapę (`MeshSimplifier`), więc brzegi części nadal się stykają. Plik w bibliotece zostaje bez zmian.
- **Nowa wersja pliku.** Część pamięta w `KitSource`, z którego elementu, z której jego wersji, z której części i z jaką granicą powstała. Wersja to rozmiar i czas zapisu pliku. Gdy jest inna, zestaw proponuje aktualizację, a sam niczego nie zmienia. Części dodane przed tym etapem nie mają źródła, więc trzeba je raz dodać od nowa.
- **Przeniesienie zmian.** `PartRenewer` szuka na nowej siatce miejsc najbliższych tym na starej. Położenie, ruch, materiał i kolory całej części przechodzą zawsze, usunięte kawałki, naklejki i przypięte efekty według miejsca, a malowanie, własna tekstura i kolory fragmentów tylko wtedy, gdy układ tekstury jest ten sam. Czego się nie da przenieść, o tym mówi komunikat. To pomoc edytora, a nie zachowanie gry. Każda wersja części ma w zestawie własny plik, więc „Cofnij” wraca do poprzedniej, a nieużywane pliki znikają przy następnym starcie programu.
- **Listy zamiast zakładania.** Element dodany do zestawu trafia na listę swojego miejsca albo dodatków ze znakiem „nowa”. Wygląd jednostki zmienia dopiero użytkownik.
- **Część z zestawu.** `IModelWorkshop.Save` zapisuje w pliku `.glb` część ze zmianami: kolorami, malowaniem, naklejkami, kształtem i położeniem, bez usuniętych kawałków. Połysku i odbić ten format nie zna w takiej postaci jak gra, więc trzyma je `LibraryItem.Finish`, a zestaw dostaje je razem z częścią. Przypięte efekty zostają w zestawie.
- **Komplety.** `LibrarySet` to nazwa i lista elementów, przy każdym opcjonalnie wybrane części. Wszystkie są w pliku `komplety.json`. Komplet bez jednego elementu działa dalej, a pusty znika.
- **Paczki.** `LibraryPack` to archiwum ZIP z plikami `.glb`, etykietami i kompletami, które mają w paczce wszystkie elementy. Wczytanie niczego w bibliotece nie zastępuje: taki sam plik zostaje pominięty, a inna wersja tego samego elementu staje obok. Nazwy plików na dysku nadaje program, więc ścieżka zapisana w cudzej paczce nigdzie nie prowadzi.
- **Gęste siatki.** Jedna siatka w grze mieści 65 535 wierzchołków, więc gęstszą program dzieli na kilka z tym samym materiałem.

### Projektant efektów

Składany obiekt opisuje niezmienny `ObjectDesign`. Każda zmiana tworzy nowy opis, dlatego cofanie to powrót do poprzedniego. Efekty rozkłada na klocki `Assets`, a podgląd dostaje klocki zamiast efektu z gry. Zmiana klocka nie przerywa animacji.

### Zapis moda

Mod z projektanta efektów zapisuje `SaveMod` ze spisu plików, a składa go `Assets/Mods`:

- **Które pliki.** `ObjectCopier` idzie od obiektu do zmienionej animacji. Obiekt zostaje pod swoją ścieżką, a zestaw, animacja i efekt dostają kopie w `Shantiri/<ścieżka obiektu>/`. Dzięki temu inne obiekty, które używają tych samych animacji, się nie zmieniają. Model bez własnych animacji zmienia postacie, które go używają.
- **Kopia co do bajtu.** `XdbText` zmienia w pliku tylko odwołania. Pola, których program nie zna, zostają.
- **Efekt od nowa.** `EffectWriter` zapisuje klocki w jednym pliku, razem z obiektami, które były w ich środku.
- **Archiwum.** `ModArchive` dokłada pliki tylko do modów z własnym znacznikiem `shantiri.txt`. Daty dobiera tak, żeby mod wygrał z wersją, która wygrywa teraz. Najpierw powstaje cały nowy plik, a dopiero potem zastępuje stary.

Po zapisie program wczytuje spis od nowa, więc projektant pokazuje obiekt już z moda.

Kolejność prac jest w [PLAN.md](PLAN.md).

## Wymiana modeli

Kontrakt jest w `Core/ModelExchange.cs`, a praca w `Assets/Exchange`. W oknie to karta „Wymiana” obok właściwości obiektu (`GUI/Views/ExchangeModel.cs`).

```
gra ── ExchangeSource ── ModelExporter ── GltfScene ── GltfWriter ──> model.glb ──> edytor
                │                                                                      │
                └────── ModelImporter <── SceneConverter <── GltfScene <── GltfReader ──┘
                              │
                         pliki gry ──> podgląd i mod
```

- **Jeden plik `.glb`** (glTF 2.0) mieści siatkę, tekstury PNG, szkielet i animacje. Zapis i odczyt są własne, więc nie ma nowych bibliotek. JPEG czyta dekoder z Windows, który podaje `GUI`.
- **Plik `.shantiri` obok modelu** to ZIP z plikami gry z chwili eksportu. Program porównuje model z nim, a nie z grą, więc pozna zmiany także wtedy, gdy są już w modzie. Model bez tego pliku jest porównywany z oryginałem z gry, także gdy w modzie jest już inny model.
- **Układ osi** zmienia tylko `ExchangeAxes`. W grze oś Z idzie w górę, a w glTF oś Y.
- **Liczy się to, co widać.** Edytor zmienia kolejność wierzchołków i przelicza liczby. `PartComparer` i `ClipImporter` szukają więc różnic, które widać, a wierzchołki i krzywe bez zmian przepisują z gry co do bajtu.
- **Szkielet z gry zostaje.** `BindFit` znajduje przesunięcie, obrót i skalę między plikiem a grą, więc model wraca do swojej wielkości. Szkielet z pliku wchodzi tylko wtedy, gdy większość kości ma nieznane nazwy i użytkownik to potwierdzi.
- **Poza łączenia siatki z kośćmi** bywa w grze inna niż spoczynkowa i ma skalę. Blender tę skalę gubi i przelicza siatkę, więc `BindFit` rozpoznaje także pliki po nim, a `SceneConverter` odwraca to przeliczenie. Kość ściśnięta prawie do zera dostaje w wymianie skalę ograniczoną (`ExchangeSource.LimitScale`), a jej plik w grze się nie zmienia.
- **Uwagi, pytania i problemy.** Co da się poprawić bez straty, program poprawia sam i pisze o tym. Pyta, gdy możliwe są dwa dobre wyniki. Problem blokuje zapis.
- **Wynik to słownik plików:** ścieżka w grze i treść. `ResourceLibrary.WithFiles` nakłada go na spis, więc podgląd „Po zmianach” czyta zmieniony model tym samym kodem, co każdy inny.
- **Zapis** ma trzy zakresy. „Wszędzie” zostawia ścieżki z gry. „Tylko ten obiekt” i „nowy obiekt” idą przez `ModelMover`, który daje kopie wszystkiemu po drodze do zmiany. Przed zapisem program czyta gotowe pliki jeszcze raz i porównuje je z podglądem, a po zapisie porównuje zawartość moda.
- **Przywracanie.** `shantiri.txt` w modzie ma listę plików każdego modelu z sumami kontrolnymi. Dzięki niej da się wycofać jeden model bez ruszania reszty. `FindSaved` i `Restore` przeglądają wszystkie mody z SHANTIRI, więc oryginał wraca także wtedy, gdy model zapisano z innego obiektu albo pod inną nazwą moda. Podgląd przechodzi wtedy na oryginał, a `Workspace.SetAside` pamięta, że użytkownik wycofał się z tego pliku. Gdy obiekt zmienia jeszcze inny mod, program podaje jego nazwę. Plik projektanta, który model zastąpił, czeka w `Shantiri/Przed` i wraca.
- **Pliki ruchu.** `GrannyWriter` wychodzi od pliku z gry i podmienia ścieżki kości, więc znaczniki i przezroczystość zostają. Zmieniona kość dostaje ruch klatka po klatce.
- **Pilnowanie pliku.** Panel co sekundę sprawdza datę pliku `.glb` i czyta go, gdy edytor skończy zapis. Pliki użytkownika są w `Dokumenty\SHANTIRI\Modele`. Ponowny eksport zostawia poprzedni plik z datą w nazwie.
- **Czego `.glb` nie przenosi:** połysku, odbić, drugiej tekstury, przewijania tekstury i kolejności rysowania. Zostają z materiału gry, a panel je wymienia. Kształtów (shape keys) gra nie zna.

## Technologia

WPF i .NET 10 przejęto z dawnego programu. Program korzysta z .NET zainstalowanego w systemie.

Grafika to Direct3D 9Ex, bo tego API używa gra: te same tryby mieszania, test przezroczystości i filtry tekstur. Program woła je bezpośrednio (`Render/Device`), bez dodatkowej biblioteki i pliku DLL. Potrzebne `d3d9.dll` i `d3dcompiler_47.dll` są częścią Windows, tak samo jak `winmm.dll` od dźwięku.

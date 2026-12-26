# Plan prac

Kolejność ustalił właściciel 23 grudnia 2026. Każdy etap zaczyna się na jego polecenie. Zakres programu opisuje [PURPOSE.md](PURPOSE.md).

| Etap | Co powstaje | Kiedy gotowe |
|---|---|---|
| 1. Układ UI | makieta, potem okno z nawigacją, miejscem na widoki, ustawieniami i paskiem stanu | nowy widok dodaje się bez przebudowy okna |
| 2. Motyw przewodni | kolory, czcionki, przyciski, listy i ikony | wszystkie okna korzystają tylko z motywu |
| 3a. Archiwa | pliki PAK i mody, wybór wygrywającej wersji | przeglądarka pokazuje i wyszukuje pliki z gry właściciela |
| 3b. Baza XDB | typy, pola i odwołania między plikami | widać, z czego składa się na przykład jednostka |
| 3c. Zawartość | tekstury, potem dane modeli, szkieletów i animacji | działa podgląd tekstur i opis modelu |
| 4a. Model nieruchomy | siatka, materiały i światło | podgląd 3D obiektu wybranego w przeglądarce |
| 4b. Animacje | lista animacji obiektu, odtwarzanie, pauza, przewijanie, pętla i prędkość | wybrana animacja działa w podglądzie 3D |
| 4c. Efekty | cząsteczki i światła razem z animacją | efekt animacji widać w podglądzie 3D |
| 4d. Domknięcie renderu | cienie, lustra, wiatr, woda, niebo i smugi za bronią | każdy rodzaj materiału z gry ma w podglądzie swój wzór koloru |
| 5a. Składanie | klocki z gry, łączenie efektów i ustawienia klocka, na razie tylko w podglądzie | złożony obiekt gra w podglądzie 3D |
| 5b. Zapis | kopie zmienionych plików i mod `.h5u` | gra wczytuje złożony obiekt |
| 5c. Modele w efektach | podgląd modeli, które są częścią efektu, i odtwarzanie efektu bez postaci | dołożony model widać w podglądzie, a po 5b także w grze |
| 6a. Sceny | menu główne, miasta i areny w całości, z mgłą, kopułą nieba, lightmapami i kamerą z gry | scenę menu głównego widać w podglądzie i można ją obracać |
| 6b. Teren i mapy | teren przygody i całe mapy z obiektami | mapę z gry widać w podglądzie 3D |
| 6c. Dopracowanie renderu | odblaski słońca, cienie chmur, deszcz, pogoda, rozbryzgi, piana, ptaki i cienie koron drzew | podgląd pokazuje wszystko, co opisują badania obrazu, poza listą pod tabelą |
| 6d. Dopracowanie zasobów | stworzenia, bohaterowie, miasta i inne obiekty mapy otwierane osobno, teksty, skrypty i zapis XDB, szukanie w treści, kopie plików na dysku | każdy taki obiekt widać bez szukania jego modelu, a tekst i kopię pliku ma się bez innych programów |
| 6e. Wybór wyglądu | kolory graczy, rozbudowa miasta, poziomy budynków, stany i właściciel obiektu, ostrzejsze tekstury na życzenie | każdy wygląd zapisany w plikach obiektu da się wybrać w podglądzie |
| 6f. Obrysy i tura ducha | obrys bohaterów w kolorze gracza i obiektów, z którymi można coś zrobić, oraz barwy tury ducha | oba widoki włącza się w menu „Widok” pod podglądem |
| 7. Test na pełnej grze | `CHECK_GAME.cmd` otwiera każdy plik gry, rysuje każdy model i animację i zapisuje raport | raport z pełnej gry właściciela nie ma błędów programu ani nieodczytanych plików, a wyjątki są opisane |
| 8. Dźwięki | odczyt WAV i OGG, odsłuch w przeglądarce i w widoku Obiekt, muzyka z folderu gry, dźwięk razem z animacją | dźwięk z gry słychać w podglądzie, a animacja gra ze swoim dźwiękiem |
| 8b. Dźwięki scen i map | tło i muzyka menu, miast, aren i terenów mapy, dźwięki obiektów zależne od miejsca kamery | tło zmienia się razem z terenem pod kamerą, a obiekt słychać z jego strony |
| 9. Wskazywanie obiektów | kliknięcie w podglądzie sceny i mapy, obrys, nazwa z gry, plik i pola obiektu | każdy obiekt mapy da się wskazać i otworzyć bez szukania go na liście |
| 10a. Wygodna nawigacja | „Wstecz” i „Naprzód” między widokami, karty obiektów, ostatnie i ulubione, pamięć układu okna i filtrów, większy podgląd 3D, klikane i przeszukiwane pola | po powrocie z obiektu na mapę widać ją tak, jak ją zostawiono, a po ponownym uruchomieniu program wygląda tak samo |
| 11a. Eksport modeli | siatka, tekstury, szkielet i animacje w jednym pliku `.glb`, bez dodatkowych programów | Blender pokazuje model tak, jak podgląd: z nazwami, kośćmi i ruchem |
| 11b. Import modeli | odczyt `.glb`, lista zmian, pytania tylko tam, gdzie program nie może zdecydować sam, podgląd „Po zmianach” i „Oryginał”, zapis w modzie i przywracanie oryginału | eksport i import bez poprawek daje zero zmian na każdym modelu z gry właściciela, a poprawiony model wczytuje gra |
| 11c. Import animacji | zmieniony i nowy ruch jako pliki Granny | poprawioną animację odtwarza gra |
| 11d. Całkiem nowe modele | własny szkielet z pliku i nowy obiekt obok tego z gry | nowy obiekt widać w grze, gdy wskaże go stworzenie albo obiekt mapy |
| 12. Projektant obiektów | projekty w zakładkach od czystego pliku Shared albo od obiektu z gry, klocki podpinane przez `href`, cała gałąź plików klocka z podmianą w każdym miejscu, własne pliki z dysku i lokalne kopie w folderze projektu, pola na mapie, właściwości, nazwa i opis, podgląd 3D i zapis nowego obiektu w modzie | własny drogowskaz stoi na mapie w grze i działa jak drogowskaz |
| 13a. Zestaw części jednostki | cięcie modelu z gry na części: głowa, ramiona, tułów, nogi i dodatki | pocięty i złożony z powrotem model wygląda tak samo jak w grze |
| 13b. Części z Blendera | eksport części razem ze szkieletem, import nowych i sprawdzenie, czy ich brzegi pasują do reszty | nowa głowa pasuje do tułowia i rusza się z animacjami jednostki |
| 13c. Projektant modeli | wybór części w oknie, podgląd 3D z animacją i zapis dowolnej liczby wariantów | złożony wariant wczytuje gra |
| 13d. Części główne i dodatki | osobne listy, grupy dodatków, wybór kości, kopia i odbicie na drugą stronę | tarcza przełożona na rękę rusza się w grze z ręką |
| 13e. Wygoda składania | ukrywanie ciała pod częścią, zmiana koloru części, losowanie z blokadą | ta sama tunika w kilku kolorach bez wracania do Blendera |
| 13f. Części między ulepszeniami | wyszukiwanie modeli z pasującym szkieletem i branie z nich części z gry oraz własnych części z ich zestawów | Chłop z hełmem i kolczugą Militiamana rusza się w grze jak Chłop |
| 13g. Szkielet na podglądzie | kości i wolne zaczepy widoczne na modelu, zaznaczanie kości i podpinanie do niej dodatków | dodatek podpięty z podglądu rusza się w grze z wybraną kością |
| 13h. Malowanie części z gry | zmiana koloru oryginalnych części w całości albo po kawałku, kolory frakcji i plansza do mieszania | Chłop z czerwonym kapturem i oryginalną twarzą wygląda w grze tak, jak w podglądzie |
| 13i. Opcje podglądu | wspólny pasek w każdym podglądzie 3D: tekstury, bez tekstur, sama siatka, siatka na modelu, szkielet | wybór z widoku Obiekt działa też w trzech projektantach |
| 13j. Projekt prosto z zasobów | plik zaznaczony w Zasobach trafia do wybranego projektu albo zaczyna nowy | nowy projekt otwiera się z wybranym modelem |
| 13k. Modele z moda w projektancie modeli | zestaw zaczyna od nowego modelu jednostki z moda albo od oryginału, a części nowych modeli można brać do innych zestawów | zestaw od wersji z moda wygląda tak samo po usunięciu moda |
| 13l. Model prosto z zasobów | model zaznaczony w Zasobach trafia do istniejącego zestawu, w częściach albo w całości, albo zaczyna nowy zestaw | projektant modeli otwiera się od razu z zaznaczonym modelem |
| 13m. Edycja części | usuwanie kawałków części i zamiana ich w dodatek, materiał (połysk, odbicia, świecenie, krycie), własna tekstura przez plik PNG, proporcje jednostki | Chłop z Renegatów bez sakiewek, z większą głową i własną teksturą wygląda w grze tak, jak w podglądzie |
| 13n. Mapa przygody i ikona | nowy wygląd także na mapie przygody, ikona jednostki z podglądu | Chłop po zapisie wygląda na mapie tak samo jak w bitwie i ma nową ikonę |
| 13o. Efekty i ruch | efekt z gry przypięty do części, tempo animacji, ruch pożyczony od innej jednostki | widły Chłopa płoną w każdej animacji, a zmieniony cios gra w bitwie w nowym tempie |
| 13p. Przypinanie do kości i płaszczyzny | efekt, dodatek albo broń przypięte do wskazanej kości, uchwyty do przesuwania w płaszczyznach, widok z przodu, z boku i z góry | widły Chłopa przełożone do lewej ręki ruszają się w grze razem z nią |
| 13q. Porównanie i kamera bitwy | oryginał z gry obok składanego modelu, w tej samej animacji, oraz widok z odległości i pod kątem kamery z bitwy | Chłop w podglądzie ma tyle samo pikseli co na początku walki w grze na pełnym ekranie |
| 13r. Uproszczony model na mapę | program sam zmniejsza liczbę trójkątów modelu na mapę przygody, z wyborem granicy i podglądem | Chłop z gęstą siatką jest na mapie rozpoznawalny, a mapa działa tak płynnie, jak z modelem z gry |
| 13s. Dźwięki jednostki | dźwięk animacji zamieniony na inny z gry, na własny plik WAV albo OGG albo na ciszę, i głośność | cios Chłopa brzmi w grze jak wybrane nagranie |
| 13t. Kształt części | wydłużanie, pogrubianie, zwężanie i wyginanie części bez Blendera, od wybranego miejsca | dłuższe widły Chłopa wyglądają w grze tak, jak w podglądzie |
| 13u. Malowanie pędzlem i obrazki | kolor kładziony prosto na modelu, gumka i naklejone obrazki, na przykład herb | herb na tunice Chłopa leży w grze w tym samym miejscu, co w podglądzie |
| 14a. Biblioteka części, etap 1 | osobna zakładka z plikami `.glb`: całymi modelami i pojedynczymi siatkami, z miniaturami, podglądem 3D i etykietami, oraz wybieranie z niej w projektancie modeli | hełm wrzucony raz do biblioteki trafia do zestawu Chłopa i Szeregowego bez ponownego wskazywania pliku |
| 14b. Wygodniejsza biblioteka | przymiarka elementu na jednostce w ruchu przed dodaniem, wybór pojedynczych części z całego modelu, granica liczby trójkątów i aktualizacja części, gdy plik w bibliotece ma nową wersję | sam hełm i tarcza Fanatyka trafiają do zestawu Zbrojnego w lżejszej wersji, a po poprawce w Blenderze zestaw bierze nową siatkę i zostawia zmienione kolory |
| 14c. Własne części, komplety i paczki | odkładanie do biblioteki części z zestawu, komplety elementów dodawane razem, model z biblioteki w projektancie obiektów i paczki do przenoszenia elementów z etykietami; nowe elementy trafiają na listy zestawu i nie zakładają się same | część odłożona z jednego zestawu działa w drugim, model z biblioteki stoi w grze jako obiekt mapy, a paczka z jednej instalacji programu wczytuje się w drugiej z tymi samymi etykietami i kompletami |
| 15a. Projektant animacji, podstawa | osobna zakładka „Animacje”: podgląd z osią czasu, tempo całego ruchu oraz zamachu, uderzenia i powrotu, siła ruchu, lustro, odtwarzanie od tyłu, stopy na ziemi, dłonie na broni, przesuwanie chwili trafienia i zapis do moda, dla jednej jednostki albo dla wszystkich z tymi samymi ruchami | mocniejszy i szybszy cios Chłopa wygląda w grze tak, jak w podglądzie, a obrażenia padają w ustawionej chwili |
| 15b. Projektant animacji, składanie | przycinanie ruchu, dołączanie kolejnych ruchów, nogi, tułów albo ręce z innego ruchu tej samej jednostki oraz dźwięk i efekt przesunięte razem z trafieniem | podwójny cios Chłopa wygląda i brzmi w grze tak, jak w podglądzie |
| 15c. Projektant animacji, projekty | osobne projekty w zakładkach, z własną nazwą, kopią i ekranem startowym, także kilka dla jednej jednostki | dwa projekty Chłopa trzymają różne wersje ciosu, a w grze widać tę zapisaną ostatnio |
| 15d. Projektant animacji, klatki kluczowe | wybór kości na podglądzie, obracanie i przesuwanie jej uchwytami, pozy na osi czasu z płynnym przejściem, kopiowanie póz, także między ruchami | cios Chłopa z ustawioną ręką i głową wygląda w grze tak, jak w podglądzie, a widły zostają w dłoniach |
| 15e. Projektant animacji, ruch od innej jednostki | wybór jednostki z gry i jej ruchy na listach: cały ruch, część ciała, dołączanie na końcu; dopasowanie do kości, proporcji i broni | Chłop z ciosem Fechmistrza uderza w grze tak, jak w podglądzie, stoi na ziemi i trzyma widły |
| 15f. Projektant animacji, całkiem nowe ruchy | ruch, którego jednostka nie ma w grze: nazwa z listy tych, o które pyta bitwa, albo własna; początek od postawy albo od innego ruchu; długość, chwila trafienia i pozy; wpis w zestawie animacji | Chłop z nowym `victory` pokazuje je w grze po wygranej bitwie tak, jak w podglądzie |
| 16a. Pole bitwy, ruch i walka wręcz | makieta z siatką bitwy i dwiema jednostkami: marsz, lot i teleport, atak z podejściem, trafieniem i odwetem, śmierć, radość i inne ruchy; jednostki z gry, z moda albo prosto z projektów i zestawów | Chłop podchodzi do przeciwnika i bije go tak samo jak w grze, w tym samym tempie i z reakcją w tej samej chwili |

## Na później

Etapy odłożone przez właściciela. Żaden nie zaczyna się bez jego polecenia.

| Etap | Co powstaje | Kiedy gotowe |
|---|---|---|
| Podział wszystkich jednostek | sprawdzenie, które tnie na części wszystkie jednostki z gry właściciela i wypisuje podejrzane podziały, na przykład nieznane nazwy kości albo jednostki bez głowy, a potem poprawki reguł w `CutPlanner`, także dla nietypowej budowy: smoków, ogarów i jeźdźców | raport z pełnej gry nie ma podejrzanych podziałów, a wyjątki są opisane |

## Historia ustaleń

24 grudnia 2026 właściciel zlecił dostosowanie GUI do wygodnego moddingu, zaczynając od największych bolączek (etap 10a).

24 grudnia 2026 właściciel przesunął etapy 6a i 6b przed 5b.

24 grudnia 2026 właściciel zlecił wymianę modeli z edytorami, wszystkie etapy od 11a do 11d naraz.

25 grudnia 2026 właściciel rozdzielił projektanta na dwa: obiektów (etap 12) i modeli (etapy od 13a do 13c). Zatwierdził ich [makietę](https://claude.ai/artifact/Uuqb6z9LWrZZbGF2SBb1AZ) i zlecił najpierw etap 12. Tego samego dnia zlecił pierwszą wersję etapów 13a do 13c, na Chłopie z Przystani. Potwierdził, że złożony Chłop działa w grze, i zlecił edytor położenia części, a potem etapy od 13d do 13q, a 26 grudnia 2026 etapy od 13r do 13u. Tego samego dnia opisał bibliotekę części i z trzech zaproponowanych etapów zlecił pierwszy (14a), a po jego obejrzeniu cztery usprawnienia (14b) i cztery kolejne (14c). Zdecydował też, że program nie ma oszczędzać pamięci ani karty graficznej, i zlecił ich wybór w ustawieniach. Potem obejrzał próbę zmieniania ruchów Chłopa i zlecił pierwszy z pięciu zaproponowanych etapów projektanta animacji (15a), a po nim dalszy jego rozwój; etap 15b wykonano jako pierwszy z listy, w zaproponowanej kolejności. Potem zlecił osobne projekty (15c), a z pozostałych etapów klatki kluczowe (15d), ruch od innej jednostki (15e) i całkiem nowe ruchy (15f). Po próbie ruchów w grze wymyślił makietę pola bitwy i zlecił jej pierwszą część (16a). Druga, czyli strzały, czary, tło areny i więcej oddziałów, nie jest zlecona. Dotychczasowy Projektant z etapu 5 nazywa się teraz Projektant efektów. Po obejrzeniu etapu 12 właściciel dodał do niego projekty: nowy od czystego pliku albo z istniejącego obiektu, każdy w swojej zakładce i z własną nazwą, oraz odkładanie do nich plików z widoku Zasoby. Potem dodał śledzenie odnośników klocka aż do końca, podmianę dalszych plików, folder projektu z lokalnymi kopiami i wskazywanie plików z dysku.

Podgląd nie pokazuje jeszcze: mgły wojny, śladów za bohaterem i przezroczystości obiektów, które zasłaniają widok. To części rozgrywki, a nie wyglądu plików.

## Ustalenia

- **Układ przed kodem.** Właściciel najpierw ocenia makietę. Ma ona miejsce na podgląd 3D, listę animacji, pasek odtwarzania i projektanta.
- **Kolory i style tylko z `Themes`**, już od pierwszego okna. Wartości kolorów nie wpisuje się w `GUI`.
- **Najpierw motyw ciemny.** Jasny można dodać później bez zmiany okien.
- **Assets i przeglądarka rosną razem.** Każdy krok etapu 3 daje coś, co widać w programie.
- **W folderze gry program zapisuje wyłącznie własne mody.** Kopie plików trafiają poza ten folder. Archiwów gry i cudzych modów nie zmienia.
- **Wierność sprawdza się na plikach gry właściciela**, osobnym testem na jego dysku. Testy w repozytorium używają danych utworzonych w kodzie.

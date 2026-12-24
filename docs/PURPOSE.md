# Cel programu

SHANTIRI to narzędzie moderskie na Windows do zasobów Heroes V (ToE 3.1). Pokazuje, z czego gra jest zbudowana, i pozwala składać z tych części nowe obiekty. Program jest do użytku własnego.

Ustalił właściciel 23 grudnia 2026. Zmiana celu wymaga jego decyzji.

## Funkcje

1. **Przeglądarka.** Wyszukuje zasoby w archiwach gry i modach. Pokazuje, skąd pochodzi plik i która wersja wygrywa.
2. **Powiązania.** Pokazuje, z czego składa się obiekt: model, materiały, tekstury, szkielet, animacje i efekty.
3. **Podgląd 3D.** Rysuje obiekt według badań silnika, z animacjami, światłem i efektami.
4. **Projektant.** Składa obiekty z zasobów gry jak z klocków, na przykład dodaje efekt jednostce albo łączy kilka efektów w jeden.
5. **Edycja i eksport.** Zmienia kopie plików i zapisuje wynik jako mod. To funkcja dodatkowa.
6. **Wymiana modeli.** Zapisuje model z teksturami, szkieletem i animacjami do pliku `.glb`, który otwiera Blender i większość edytorów, a po zmianach wkłada go z powrotem do gry jako mod. Dodał właściciel 24 grudnia 2026.

## Poza zakresem

- Rozgrywka: zasady walki, komputerowy gracz, skrypty, sieć i zapisy gry.
- Zmiany w `H5_Game.exe`.
- Warownia i ARKATH. To osobne projekty.

## Zasady

- Oryginalne pliki gry są tylko do odczytu. Każda zmiana powstaje na kopii.
- Program mówi, czego brakuje i czego nie obsługuje. Nie pokazuje po cichu przybliżenia.
- Zgodność z grą ogłaszamy dopiero po porównaniu z nią.

## Projektant: co wynika z badań

Adresy plików odnoszą się do `docs` w H5-Render.

- **Efekt jest zestawem klocków.** Plik `SEffect` ma trzy listy: cząsteczki, światła i modele (`engine/13-effects.md`). Kilka efektów można więc połączyć, zbierając ich elementy w jednym nowym pliku.
- **Element może trzymać się kości.** Wskazuje ją nazwa w `GlueToNamedBone`. Gdy kości nie ma, gra używa korzenia szkieletu, więc projektant musi ostrzegać (`pseudocode/attachments.md`).
- **Efekt jednostki należy do klipu animacji** (`BasicSkelAnim.Effect`). Stały efekt trzeba podpiąć do każdego klipu, w którym ma być widoczny.
- **Model w efekcie ma własną animację.** Gdy gra nie potrafi jej uruchomić, odrzuca cały efekt. Model bez wpisanej animacji stoi nieruchomo i efektu nie psuje (`engine/13a-effect-functions.md`).
- **Światło trzyma się tylko kości z numerem.** Nie ma pola z nazwą, więc działa tylko z kośćmi `Effect1`, `Effect2` i dalszymi.
- **Ruch cząsteczek jest nagrany w pliku BIN.** Projektant może go użyć ponownie, przesunąć, obrócić, przeskalować i zmienić prędkość. Tworzenie nowego ruchu jest osobnym tematem.
- **Gra czyta mody z `UserMODs/*.h5u`.** To zwykłe archiwa ZIP (`engine/02-files.md`).

Założenie: ten sam klip lub efekt może służyć kilku obiektom, dlatego projektant tworzy kopię dla zmienianego obiektu. Złożonych obiektów nie sprawdzono jeszcze w grze.

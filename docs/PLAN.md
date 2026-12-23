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
| 5. Projektant i edycja | składanie obiektów, zapis kopii i moda | gra wczytuje złożony obiekt |

Teren i całe sceny są na później, bez ustalonego etapu.

## Ustalenia

- **Układ przed kodem.** Właściciel najpierw ocenia makietę. Ma ona miejsce na podgląd 3D, listę animacji, pasek odtwarzania i projektanta.
- **Kolory i style tylko z `Themes`**, już od pierwszego okna. Wartości kolorów nie wpisuje się w `GUI`.
- **Najpierw motyw ciemny.** Jasny można dodać później bez zmiany okien.
- **Assets i przeglądarka rosną razem.** Każdy krok etapu 3 daje coś, co widać w programie.
- **Do etapu 5 program tylko czyta pliki.**
- **Wierność sprawdza się na plikach gry właściciela**, osobnym testem na jego dysku. Testy w repozytorium używają danych utworzonych w kodzie.

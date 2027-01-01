# Taśma LTO

Prosty program dla Windows do archiwizowania plików na taśmie, korzystający z wbudowanego `tar.exe`.

## Funkcje
- dopisywanie folderów i plików jako kolejnych zapisów, z opcjonalną nazwą i datą
- weryfikacja po zapisie (SHA-256)
- przeglądanie zawartości i odtwarzanie wybranych plików
- kasowanie ostatnich zapisów albo zapis taśmy od nowa

## Budowanie
Uruchom `zbuduj.cmd`. Używa kompilatora C# z .NET Framework 4, który jest częścią Windows. Powstanie `Tasma.exe` (wymaga uprawnień administratora).

## Sprzęt
Próby na Windows 10, z napędem HP LTO-3 Ultrium 920 (SAS) i kartą HP Smart Array P212.
Program używa napędu `\\.\Tape0`.

## Stan projektu i ostrzeżenia
- To wczesna wersja. Nie trzymaj na taśmie jedynej kopii danych.
- Znany, niewyjaśniony problem: przy jednym zapisie `tar` zgłosił `Truncated input file`.
- Kasowanie i zapis od nowa są nieodwracalne.

# Publikacja dokumentów i weryfikacja Discorda

Dokumenty publiczne opisują bieżącą implementację, nie stanowią certyfikatu zgodności. Publikacja informacji o prywatności nie zastępuje obowiązków operacyjnych; nie potwierdzać Discordowi szyfrowania ani testów, których nie zweryfikowano.

## Przygotowanie publikacji

- [x] Adres kontaktowy: discordoazabot@gmail.com, wskazany przez operatora.
- [x] Operator i administrator danych: Konrad Siuda (osoba fizyczna), potwierdzone przez użytkownika.
- [x] Regulamin i polityka: uzupełnione pola, data wersji i opis dostawców oraz rzeczywistej retencji.
- [x] Publiczna dokumentacja MonsterASP: płatne usługi obejmuje DPA (§8.2); dokumentacja i regulamin różnią się co do okresu kopii (14/21 dni), DR do 31 dni.
- [x] Kod: 28 ostatnich udanych kopii logicznych (co 6 godzin, jeśli mechanizm włączony), wygasanie rekordów dostarczenia przypomnienia po 7 dniach i sprzątanie przez aktywny harmonogram. Brak automatycznej retencji opuszczonych zakresów.
- [x] CI #606, merge PR #32 i udany deploy #607.
- [ ] Potwierdzić publiczne HTTPS /privacy i /terms bez logowania.

## Otwarte zadania operacyjne

Scenariusz i kryteria akceptacji: [privacy-production-acceptance.md](privacy-production-acceptance.md). Weryfikacja tożsamości właściciela zespołu została wykonana według informacji operatora; nie oznacza jeszcze weryfikacji aplikacji.

- [ ] Potwierdzić, że skrzynka przyjmuje żądania i jest monitorowana.
- [ ] Odczytać region witryny i PostgreSQL z panelu. Zachować DPA, sprawdzić właściwe zabezpieczenia transferów i retencję logów.
- [x] Operator poinformował 8 grudnia 2026 r., że MonsterASP potwierdził szyfrowanie danych w spoczynku. Odpowiedź dostawcy nie jest załączona do repozytorium.
- [ ] Zachować odpowiedź dostawcy prywatnie i upewnić się, że jej zakres obejmuje PostgreSQL, pliki, kopie i rejestr usunięć.
- [ ] Przetestować eksport i selektywne/pełne usuwanie, w tym byłego członka, oraz odtworzenie i replay rejestru. Nie włączać Storage__ErasureLedgerVerified bez wykonania procedury technicznej.
- [ ] Regularnie przeglądać nieaktywne zakresy, logi, kopie i rejestr; ustalić i wdrożyć limity po sprawdzeniu zależności i bezpiecznego usuwania. Nie deklarować nieistniejącej automatycznej retencji.
- [ ] Zweryfikować podstawy prawne, role administratorów serwerów i transfery; w razie potrzeby konsultacja prawna.
- [ ] Po potwierdzeniu wymagań Discorda: Developer Portal → General Information → Terms of Service URL i Privacy Policy URL; App Verification.

## Źródła

- https://www.monsterasp.net/Terms/
- https://help.monsterasp.net/websites/manage/backups
- https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service
- https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy
- https://discord.com/privacy
- https://policies.google.com/privacy/frameworks
- https://eur-lex.europa.eu/eli/reg/2016/679/oj

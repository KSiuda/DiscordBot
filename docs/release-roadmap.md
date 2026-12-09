# Roadmapa wydania 1.0

Zakres funkcjonalny kandydata jest zaimplementowany. PR #71 zamyka planową modularizację. Do 1.0 obowiązuje zamrożenie funkcji: poprawiamy wyłącznie wykazane regresje i blokery bezpieczeństwa. Etapy 4–6 przebudowy architektury odkładamy do okresu po wydaniu.

## Bramki wydania

| Bramka | Odpowiedzialność | Dowód akceptacji |
| --- | --- | --- |
| Kod i CI | techniczna | Zielony format, testy szybkie, PostgreSQL, publish dla dokładnego SHA kandydata |
| Rejestr usunięć | techniczna + operator | [PR #39](https://github.com/KSiuda/OazaBot/pull/39), aktualny CI, odizolowany zapis/replay/restore, niezależny checkpoint i kontrolowany deploy |
| Hosting | operator | HTTPS, gotowość, niezależny monitoring i sprawdzone powiadomienia, zapis obserwacji |
| Soak | techniczna + operator | 86400 sekund w odizolowanej bazie; wynik testu, liczba operacji, p95, błędy; obserwacja procesu i bazy |
| Discord | operator | [checklista akceptacyjna](acceptance-1.0.md), syntetyczne konta, dwa serwery, desktop/mobile |
| Dokumentacja | operator + techniczna | Aktualne UI, zrzuty bez danych prywatnych, [DPA i dowody konta](compliance/monsterasp-dpa-2026-12-08.md) prywatnie |
| Wydanie | operator | Brak blockerów, zaakceptowany SHA, changelog, tag 1.0.0 i potwierdzony deploy |

## Kolejność

1. Zweryfikuj nowy CI PR #39. Nie merguj przed przygotowaniem konfiguracji i odizolowaną próbą według instrukcji z PR.
2. Przygotuj kandydat z rejestrem, sprawdź backup/restore na danych syntetycznych. Nie odtwarzaj nad produkcją.
3. Uruchom soak i sprawdź monitoring oraz akceptację Discorda na tym samym SHA. Test magazynu nie zastępuje testu Discorda.
4. Napraw wyłącznie wykazane blokery; ponów odpowiednie testy po zmianie. Oznacz wydanie dopiero po zapisanej akceptacji operatora.

## Test magazynu — 24 godziny

Na maszynie z .NET 10 i osobną, jednorazową bazą PostgreSQL ustaw zmienne środowiskowe OAZA_TEST_POSTGRES (connection string do bazy testowej, nie produkcyjnej) i OAZA_SOAK_SECONDS=86400. Uruchom:

```powershell
$env:OAZA_SOAK_SECONDS = '86400'
dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj -c Release --filter "Category=Soak" --logger "console;verbosity=detailed" --logger "trx;LogFileName=soak.trx" --results-directory TestResults
```

OAZA_TEST_POSTGRES ustaw wcześniej lokalnie; nie zapisuj hasła w repozytorium. Utrzymaj maszynę aktywną przez cały przebieg. Test używa 32 pracowników i syntetycznych danych 100 czytelników. Nie uruchamiaj go w produkcyjnej bazie. Zapisz SHA, czas, wynik i linię soak_seconds/operations/recent_p95_ms/managed_bytes/errors. Przerwany przebieg nie jest zaliczeniem; krótsze próby to smoke, nie 24-godzinny soak. Obserwacja RAM i gotowości hostingu pozostaje odrębnym zadaniem.

Szczegóły: [checklista](acceptance-1.0.md), [plan screenshotów](screenshots-1.0.md), [historia zmian](changelog.md), [runbook](runbook.md).

# Procedury awaryjne operatora

## Usługa nie odpowiada

1. Sprawdź HTTPS /health/live, /health/ready i panel hostingu.
2. Sprawdź ostatni workflow build i deploy oraz logi procesu. Przy TLS sprawdź certyfikat.
3. Sprawdź połączenie z Discordem, bazą i stan aktywnych serwerów.
4. Nie uruchamiaj drugiej instancji na tych samych danych. Restart wykonaj po ustaleniu sytuacji.

## Monitoring

Workflow Availability check sprawdza oba endpointy przez HTTPS dwa razy na godzinę (minuty 17 i 47), z ograniczonymi ponowieniami; można go uruchomić ręcznie. Powiadomienia zależą od ustawień GitHuba. Harmonogram może się opóźniać; nie jest to gwarantowany monitoring SLA. Jeżeli odstępy między sprawdzeniami przekraczają 60 minut, traktuj monitoring jako zdegradowany i skonfiguruj niezależny monitor HTTPS obu endpointów (np. co 5 minut) z powiadomieniami operatora. Sprawdź powiadomienie o awarii na testowym celu i powrocie do zdrowia bez zatrzymywania produkcji. Metryki /health/metrics wymagają osobnego X-Monitoring-Key. Monitoruj RAM, CPU, błędy interakcji, ACK, bazę i dysk.

## Awaria kopii lub usuwania danych

Nie włączaj kasowania bez sprawdzonego niezależnego rejestru usunięć. Nie przywracaj starego rejestru ani nie zastępuj uszkodzonego pustym katalogiem. Zatrzymaj instancję przed odtworzeniem i użyj odizolowanego zakresu. Pełne kroki: [dokumentacja techniczna](/docs/technical).

## Niejednoznaczna publikacja na Discordzie

Nie ponawiaj w ciemno. Sprawdź kanał i wiadomość, następnie skorzystaj z funkcji odzyskiwania rezerwacji dostępnej w danym module.

## Eskalacja

Zabezpiecz logi bez danych osobowych i sekretów. Zapisz SHA, czas, serwer, objawy i podjęte kroki. Wyłącz dotkniętą funkcję, jeśli ograniczy skutki; nie przywracaj starszego programu na zmigrowanym magazynie bez zgodnej procedury.

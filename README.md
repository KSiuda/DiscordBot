# OazaBot v0.1.0 — MVP

Bot Discorda dla Oazy Czytelników. ASP.NET Core .NET 10 + Discord.Net, jeden proces, jeden serwer, trwała konfiguracja JSON. Nie wymaga Message Content Intent i nie zapisuje treści wiadomości.

## Konfiguracja Discorda

1. https://discord.com/developers/applications → New Application → OazaBot.
2. Bot → Reset Token. Zachowaj token lokalnie; nie wklejaj do czatu ani repozytorium.
3. Installation → Guild Install → scopes `bot` i `applications.commands`. Uprawnienia: View Channels, Send Messages, Create Public Threads, Read Message History. Nie nadawaj Administrator.
4. Zainstaluj bota na serwerze testowym. Włącz tryb deweloperski Discorda i skopiuj ID serwera.
5. Nie trzeba włączać Message Content Intent, Server Members Intent ani Presence Intent.

## Uruchomienie lokalne (.NET 10 SDK)

```bash
dotnet user-secrets set "Discord:Token" "TWOJ_TOKEN" --project src/OazaBot
dotnet user-secrets set "Discord:GuildId" "ID_SERWERA" --project src/OazaBot
dotnet run --project src/OazaBot
```

Alternatywnie użyj zmiennych środowiskowych Discord__Token i Discord__GuildId. Nie dodawaj tokenu do appsettings.json.

Po połączeniu bot rejestruje komendę na skonfigurowanym serwerze. Użytkownik z Manage Server może użyć:

- /autothread enable kanal:#test-bota
- /autothread disable kanal:#test-bota
- /autothread list

Bot tworzy publiczny wątek "Dyskusja – nazwa_użytkownika" pod nową zwykłą wiadomością użytkownika na włączonym kanale; pomija boty, webhooki, odpowiedzi i stare wiadomości. Archiwizacja po dobie nieaktywności. Można włączyć kilka kanałów.

## MonsterASP

- Osobna witryna ASP.NET Core z .NET 10. Ustaw Discord__Token, Discord__GuildId w konfiguracji środowiska. Storage__Path powinien wskazywać na trwały, zapisywalny plik poza katalogiem nadpisywanym podczas wdrożeń i poza wwwroot. Domyślnie App_Data/autothreads.json.
- Opublikuj: `dotnet publish src/OazaBot/OazaBot.csproj -c Release -o publish` lub pobierz artefakt z CI. SDK Web generuje web.config dla IIS.
- Włącz AlwaysRunning i potwierdź z supportem dostęp do wss://gateway.discord.gg oraz HTTPS Discord API: https://help.monsterasp.net/websites/configuration/always-running
- Uruchom tylko jedną instancję. /health/live oraz /health/ready (200 = Gateway połączony i komenda zarejestrowana, 503 = niegotowy). Health check nie testuje tworzenia wątków.
- Wiadomości wysłane podczas przerwy mogą zostać pominięte. Kolejka 512 elementów odrzuca nowe zadania po zapełnieniu (z logiem ostrzeżenia). JSON nie jest magazynem dla wielu instancji.

## Testy

`dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj`

Test ręczny: włącz kanał, wyślij wiadomość, sprawdź wątek; sprawdź inny kanał i wiadomości wewnątrz wątku; wyłącz kanał, sprawdź nową wiadomość; uruchom ponownie i sprawdź konfigurację. Sprawdź uprawnienia zwykłego użytkownika i bota.

## Roadmapa

- v0.2: ustawienia archiwizacji i szablonów, Starboard, przypomnienia, pytanie dnia.
- v0.3: feed konkursów literackich.
- v0.4: bingo, biblioteczki, recenzje, klub książki.
- v0.5: sprinty pisarskie, cele i beta-czytelnicy.

CI buduje projekt, uruchamia testy i publikuje artefakt. Nie wdraża automatycznie na MonsterASP.

# OazaBot v0.1.0

Bot Discorda dla Oazy Czytelników. .NET 10 + Discord.Net. Jeden serwer, jedna instancja, konfiguracja JSON. Nie zapisuje treści wiadomości ani nie wymaga Message Content Intent.

## Discord

1. https://discord.com/developers/applications → New Application.
2. Bot → Reset Token. Zachowaj token lokalnie.
3. Installation → Guild Install → bot, applications.commands. Uprawnienia: View Channels, Send Messages, Create Public Threads, Read Message History. Bez Administrator.
4. Zainstaluj na serwerze testowym i skopiuj ID serwera w trybie deweloperskim.

## Uruchomienie lokalne

```bash
dotnet user-secrets set "Discord:Token" "TWOJ_TOKEN" --project src/OazaBot
dotnet user-secrets set "Discord:GuildId" "ID_SERWERA" --project src/OazaBot
dotnet run --project src/OazaBot
```

Użyj SDK .NET 10 i środowiska Development dla user secrets (np. ustaw ASPNETCORE_ENVIRONMENT=Development). Alternatywnie zmienne środowiskowe Discord__Token i Discord__GuildId. Nigdy nie commituj tokenu.

Komendy dla użytkowników z Manage Server:
- /autothread enable kanal:#test-bota
- /autothread disable kanal:#test-bota
- /autothread list

Bot tworzy publiczne wątki pod nowymi zwykłymi wiadomościami na włączonych kanałach. Pomija boty, webhooki, odpowiedzi i wiadomości wewnątrz wątków. Archiwizacja po dobie nieaktywności.

## MonsterASP

Utwórz witrynę ASP.NET Core .NET 10, ustaw Discord__Token i Discord__GuildId. Storage__Path musi wskazywać na trwały, zapisywalny plik poza wwwroot i katalogiem nadpisywanym podczas wdrożeń. Domyślnie App_Data/autothreads.json. Włącz AlwaysRunning i potwierdź dostęp do wss://gateway.discord.gg oraz HTTPS Discord API.

Publikacja: dotnet publish src/OazaBot/OazaBot.csproj -c Release -o publish. CI publikuje artefakt, nie wdraża automatycznie.
Health checks: /health/live i /health/ready. Ready nie sprawdza realnego tworzenia wątków.
Kolejka 512 elementów odrzuca nowe zadania po zapełnieniu; wiadomości podczas przerwy mogą zostać pominięte. JSON nie jest magazynem dla wielu instancji.

## Testy

dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj

Test ręczny: włącz kanał, wyślij wiadomość, sprawdź wątek, sprawdź inny kanał i wiadomości w wątku, wyłącz kanał i sprawdź restart. Zweryfikuj uprawnienia zwykłego użytkownika.

## Roadmapa

- v0.2: ustawienia archiwizacji, Starboard, przypomnienia.
- v0.3: feed konkursów literackich.
- v0.4: bingo, biblioteczki, recenzje, klub książki.
- v0.5: sprinty pisarskie i beta-czytelnicy.

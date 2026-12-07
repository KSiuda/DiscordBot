# OazaBot 🌴

Bot społeczności czytelniczej Oazy. .NET 10, Discord.Net, PostgreSQL lub JSON dla pojedynczego serwera.

**Stan:** zakres funkcjonalny 1.0 zaimplementowany; trwają testy akceptacyjne. Nie jest to oznaczenie finalnego wydania.

## Dokumentacja

- [Publiczna dokumentacja na MonsterASP](https://oazabot.runasp.net/docs)
- [Instalacja na kolejnym serwerze](docs/installation-guide.md)
- [Przewodnik czytelnika](docs/user-guide.md)
- [Przewodnik administratora](docs/admin-guide.md)
- [Dokumentacja techniczna](docs/technical-guide.md)
- [Testy akceptacyjne 1.0](docs/acceptance-1.0.md)
- [Panel operatora](https://oazabot.runasp.net/admin)
- [Roadmapa](docs/release-roadmap.md)

Instrukcje są osadzane w aplikacji podczas kompilacji, więc publiczna dokumentacja i repozytorium korzystają z tej samej treści. Schematy ekranów są opisane jako poglądowe; rzeczywiste zrzuty z testów są osobną bramką akceptacji.

## Lokalnie

SDK .NET 10, testowy serwer Discord i token w user secrets lub środowisku. Patrz dokumentacja techniczna. Testy: `dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj -c Release`. Wdrożenie przez GitHub Actions i Web Deploy z main. Nie commituj sekretów.

## Historia

Starsze dokumenty techniczne i instrukcje w docs opisują wcześniejsze iteracje; szczegóły weryfikuj względem aktualnego kodu. [Poprzedni README i historia implementacji](https://github.com/KSiuda/DiscordBot/blob/9a5fb80f6a65e1910707f2ce68c287021c23ac98/README.md).

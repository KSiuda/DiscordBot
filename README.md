# OazaBot 🌴

Bot społeczności czytelniczej Oazy. .NET 10, Discord.Net, PostgreSQL lub JSON dla pojedynczego serwera.

**Stan:** zakres funkcjonalny 1.0 zaimplementowany; trwają testy akceptacyjne. Nie jest to oznaczenie finalnego wydania.

## Warunki i prywatność

- [Regulamin](https://oazabot.runasp.net/terms)
- [Polityka prywatności](https://oazabot.runasp.net/privacy)

## Strona i dokumentacja

- [OazaBot — strona główna](https://oazabot.runasp.net/)
- [Dodaj do Discorda](https://oazabot.runasp.net/invite)
- [Centrum pomocy](https://oazabot.runasp.net/docs)

## Dokumentacja

- [Publiczna dokumentacja na MonsterASP](https://oazabot.runasp.net/docs)
- [Pierwsze kroki](docs/quickstart.md)
- [Instalacja na kolejnym serwerze](docs/installation-guide.md)
- [Pierwsze wdrożenie i hosting](docs/hosting-guide.md)
- [FAQ](docs/faq.md) · [Gotowe konfiguracje](docs/recipes.md) · [Procedury awaryjne](docs/runbook.md)
- [Historia zmian](docs/changelog.md) · [Archiwum](docs/archive/README.md)
- [Przewodnik czytelnika](docs/user-guide.md)
- [Przewodnik administratora](docs/admin-guide.md)
- [Dokumentacja techniczna](docs/technical-guide.md)
- [Testy akceptacyjne 1.0](docs/acceptance-1.0.md)
- [Panel operatora](https://oazabot.runasp.net/admin)
- [Roadmapa](docs/release-roadmap.md) · [Engineering Excellence](docs/engineering-roadmap.md) · [Zasady pracy](AGENTS.md)

Instrukcje są osadzane w aplikacji podczas kompilacji, więc publiczna dokumentacja i repozytorium korzystają z tej samej treści. Schematy ekranów są opisane jako poglądowe; rzeczywiste zrzuty z testów są osobną bramką akceptacji.

## Lokalnie

SDK .NET 10, testowy serwer Discord i token w user secrets lub środowisku. Patrz dokumentacja techniczna. Szybkie testy bez PostgreSQL i soak: `dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj -c Release --filter "Category!=PostgreSQL&Category!=Soak"`. Scenariusze PostgreSQL i soak wymagają osobnej konfiguracji — patrz dokumentacja techniczna. Wdrożenie przez GitHub Actions i Web Deploy z main. Nie commituj sekretów.

## Historia

Starsze dokumenty techniczne przeniesiono do docs/archive; dawne ścieżki prowadzą do informacji o przeniesieniu. Nie stosuj archiwalnych procedur. [Poprzedni README i historia implementacji](https://github.com/KSiuda/DiscordBot/blob/9a5fb80f6a65e1910707f2ce68c287021c23ac98/README.md).

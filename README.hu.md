# AgOpenGPS

[English](README.md) · **Magyar** · [Русский](README.ru.md)

[![GitHub Release](https://img.shields.io/github/v/release/trueAnonymous808/AgOpenGPS)](https://github.com/trueAnonymous808/AgOpenGPS/releases/latest)
[![Languages](https://img.shields.io/badge/languages-27%20complete-brightgreen)](#nyelvek)
[![License](https://img.shields.io/badge/license-Apache%202.0-blue)](LICENSE)

GPS-es sorvezető és automata kormányzás traktorhoz, kombájnhoz és permetezőhöz, a fülkében lévő windowsos gépen.
Végigkormányoz a vonalaidon, megfordul a forgóban, kapcsolja a szakaszokat, és megjegyzi, hol jártál már.

**[⬇️ A legújabb kiadás letöltése](https://github.com/trueAnonymous808/AgOpenGPS/releases/latest)**

Ez egy önálló változat, amely az [eredeti AgOpenGPS-re](https://github.com/AgOpenGPS-Official/AgOpenGPS) épül, és annak
a változásait is rendszeresen átveszi.

> **Mielőtt használnád:** a kormányzást kiadás előtt automata tesztek és szimulált traktorok ellenőrzik, nem pedig
> mindenféle igazi traktor. Az új változatot először üres táblán, lassan próbáld ki, és nézd meg, hogy az automata
> kormányzás a kormánykapcsolóval és a képernyő gombjával is kikapcsol-e. Mindig állj készen arra, hogy átveszed a
> kormányt. A kiadási megjegyzésekben ott van, mit nem próbált még ki senki.

## Mit tud

- **Vezetés** AB vonalon, íven, kontúron és körforgó öntöző körein, automata fordulóval a forgóban, művelőúttal és
  rögzített útvonallal.
- **Szakaszvezérlés** legfeljebb 16 különböző szélességű vagy 64 egyforma szakasszal, hogy semmit ne művelj vagy
  permetezz meg kétszer.
- **Táblák** határral, forgóval, zászlókkal és háttértérképpel, ISOXML-beolvasással és megosztással az AgShare-en.
- **Egyszerű vezetés**, ha gyorsan, tábla nélkül indulnál: add meg a munkaszélességet, húzz egy vonalat, és mehetsz.
- **Szimulátor**, amivel az íróasztalnál mindent kipróbálhatsz, vevő és modulok nélkül.

## Mi a több ebben a változatban

**Kormányzás**

- A Pure Pursuit és a Stanley mellett több kormányzási mód: MPC, LQR, és a kettő keveréke, a hibrid.
- Automata hangolás: munka közben méri a kormányzást (az érzékelő nullpontját és léptékét, a motor gyorsaságát, a
  csuklók holtjátékát), és ehhez állítja az értékeket.
- Kiegyenlíti a puha talajt, az oldallejtőt és azt, ha a vevő adatai késve érkeznek.
- Az automata kormányzás üzenettel kikapcsol, ha a kerékszög-érzékelő adata biztosan rossz.

**Pozíció**

- Ha az RTK elmegy, az RTK-híd egy ideig tovább viszi a pozíciót.
- A TDCP (vivőfázis) pontosabban méri a két pozíció közötti elmozdulást. Ehhez olyan modulfirmware kell, amely a nyers
  méréseket is küldi, lásd [lent](#modulok-és-firmware).

**A táblán**

- Táblatervező, amely összehasonlítja a lehetséges menetirányokat, és megtervezi a vonalat, a forgót és a menetek
  sorrendjét.
- Jelentés arról, mennyire voltak pontosak a menetek, és traktor-ellenőrzés, amely szól, ha a kormányzás valamelyik
  része kopottnak vagy hibásnak látszik.
- Az ISOBUS-os munkagép saját képernyője, mint egy gyári terminálon. Ehhez a mi
  [AOG-TaskController](https://github.com/trueAnonymous808/AOG-TaskController/releases) programunk kell. Igazi
  munkagéppel még nem próbáltuk.
- Navigáció a táblához. Ha az úttérkép már le van töltve, nem kell hozzá internet. A kormányzás az útvonalon még
  kísérlet.

**Mindenhol**

- Az AgIO a hálózaton át frissíti a modulok firmware-ét, és beállítja a vevőt (UM982 vagy F9P).
- A nyelvi menü mind a 27 nyelve teljes.

Hogy melyik változatban mi változott, a [kiadási megjegyzésekben](https://github.com/trueAnonymous808/AgOpenGPS/releases)
olvasható, angolul.

## Telepítés

1. Töltsd le a [legújabb kiadás](https://github.com/trueAnonymous808/AgOpenGPS/releases/latest) zip fájlját.
2. Csomagold ki egy külön mappába, például az asztalra. Ne közvetlenül a `C:\` meghajtóra.
3. Indítsd el az `AgOpenGPS.exe` programot.

Windowson fut, .NET Framework 4.8-cal. Ez a Windows 11-ben és a frissített Windows 10-ben már benne van.

Két program van. Az **AgIO** beszél a vevővel, a modulokkal és a korrekciós szolgáltatással, az **AgOpenGPS** pedig maga
a sorvezető. Bármelyik el tudja indítani a másikat. A szimulátorhoz elég az AgOpenGPS.

**Frissítés:** az AgOpenGPS és az AgIO fájljait együtt cseréld. A tábláid és a járműveid nem a program mappájában
vannak, hanem a `Documents\AgOpenGPS` mappában, hacsak nem választottál másik helyet.

## Modulok és firmware

Az AgOpenGPS a megszokott panelekkel működik: All-In-One v4 és v2.5, CANBUS, és a Keya motor. A firmware-jeik az
[AOGConfigOMatic](https://github.com/trueAnonymous808/AOGConfigOMatic) repóban vannak, letölteni és felírni az AgIO tudja
őket: **AgIO > Beállítások > Modul konfigurátor**.

| Firmware | Mire való |
|---|---|
| `... (OTA & RawGNSS)` | Ezt válaszd: egy és két antennával is működik, magától megtalálja a vevőt, és küldi a nyers méréseket a TDCP-hez |
| `... (OTA)` | Az eredeti firmware, csak a hálózati frissítés van hozzáadva. **A `Keya (OTA)` csak két antennával működik** |
| A többi | Az eredeti firmware-ek, változatlanul |

Az első alkalommal a firmware USB-n megy fel, később már a hálózaton.

## Kapcsolódó projektek

| Projekt | Mi ez |
|---|---|
| [AgOpenWeb](https://github.com/trueAnonymous808/AgOpenWeb) | Sorvezető, amelynek a böngészőben van a képernyője, tabletről vagy telefonról is |
| [AgOpenOS](https://github.com/trueAnonymous808/AgOpenOS) | Tabletből vagy mini PC-ből terminált csinál, amely egyenesen az AgOpenWebbel indul |
| [AgOpenAI](https://github.com/trueAnonymous808/AgOpenAI) | Agronika, a segítő, akit az AgOpenOS használata közben kérdezhetsz |
| [AgOpenHardware](https://github.com/trueAnonymous808/AgOpenHardware) | Panelek, adapterek és 3D nyomtatható alkatrészek |
| [AOGConfigOMatic](https://github.com/trueAnonymous808/AOGConfigOMatic) | A modulok firmware-jei és a program, amely felírja őket |
| [AOG-TaskController](https://github.com/trueAnonymous808/AOG-TaskController) | Az ISOBUS-os munkagépeket köti be |

Az eredeti projekté: [leírás](https://docs.agopengps.com/), [fórum](https://discourse.agopengps.com/),
[panelek és firmware](https://github.com/AgOpenGPS-Official/Boards),
[dózisszabályozás](https://github.com/AgOpenGPS-Official/Rate_Control).

## Nyelvek

A főprogram és a segédprogramok (AgIO, GPS_Out, ModSim, AgDiag, Updater) az AgOpenGPS-ben választott nyelvet követik, és
a nyitott ablak újraindítás nélkül átvált.

![A fordítások állapota](docs/images/translation-status.svg)

Български, Čeština, Dansk, Deutsch, Eesti, English, Español, Français, Hrvatski, Italiano, Latviski, Lietuvių,
Magyar, Nederlands, Norsk, Polski, Português, Română, Русский, Suomi, Slovenčina, Srpski, Svenska, Türkçe,
Українська, 中文 (简体), 日本語, 한국어

Sok szöveg gépi fordítás, ezért örülünk, ha anyanyelvi beszélő kijavítja. A szövegek a
`SourceCode/AgOpenGPS.Core/Translations/gStr.<nyelv>.resx` fájlokban vannak. Változtatás után ezzel frissítsd a képet:
`powershell -ExecutionPolicy Bypass -File docs\translation-status.ps1`.

## Ha magad fordítanád le a forrásból

Windows és .NET SDK 9.0.300 vagy későbbi 9.0-s kell hozzá (lásd `global.json`), vagy Visual Studio ugyanezzel.

```sh
git clone https://github.com/trueAnonymous808/AgOpenGPS
cd AgOpenGPS
dotnet publish SourceCode/AgOpenGPS.sln
```

Ez az összes programot egyetlen `AgOpenGPS` mappába teszi. Visual Studióban a `SourceCode/AgOpenGPS.sln` fájlt nyisd meg.

Hogyan épül fel a program (angolul): [felépítés](docs/architecture.md), [osztályok](docs/classes.md),
[beállítások](docs/settings.md), [üzenetek a moduloknak (PGN)](docs/pgn-protocol.md).

A változtatásokat pull requestben várjuk a `develop` ágra, itt csak ez az egy van. A kiadások is ebből készülnek.

## Licenc

[Apache License 2.0](LICENSE). A programot használhatod, módosíthatod és továbbadhatod, üzleti célra is. Ha továbbadod,
mellékeld a licencet, hagyd meg a szerzői jogi megjegyzéseket, és jelöld meg, melyik fájlokat változtattad meg. A
program olyan, amilyen: semmilyen garancia nincs rá.

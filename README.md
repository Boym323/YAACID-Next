# YAACID-Next

Nezávisle vyvíjený klient identifikace příchozích hovorů pro Asterisk AMI a Windows, včetně terminálových relací.

## Stav
Návrh / raný vývoj. Zatím nejde o funkční náhradu žádné existující aplikace.

## Cíle
- Spolehlivé spojení AMI s heartbeat, timeouty a opakovaným připojením.
- Rozpoznání původně volaného čísla a korelace událostí bez duplicit.
- Oddělená integrace CRM/ERP přes konfigurovatelný adaptér.
- Izolace uživatelských relací Windows a bezpečná konfigurace.
- Testování výhradně pomocí syntetických dat a lokálního simulátoru.

## Technologie (návrh)
C# / .NET 10, Windows Forms; kompatibilita cílového Windows Serveru musí být ověřena před nasazením.

## Bezpečnost a oprávnění
Veřejný repozitář. Neukládat firemní binárky, dekompilovaný cizí kód, reálné logy, telefonní čísla, interní adresy, databázová schémata ani tajné údaje. Nepřipojovat se k produkční infrastruktuře bez oprávnění. Převzetí cizího kódu či distribuce podléhají ověření práv; licence projektu zatím nebyla stanovena.

## Vývoj
Úkoly, akceptační kritéria a testy jsou vedeny v GitHub Issues. Produkční nasazení není součástí výchozího projektu.

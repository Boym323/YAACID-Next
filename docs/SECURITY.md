# Bezpečnostní model (vývojový návrh)

Klient čte AMI události a volá pouze Login a Ping. Použít účet s nejmenším potřebným oprávněním; povolení událostí nemění ACL serveru. TLS ověřuje certifikát. Staré AMI bez TLS lze povolit pouze vědomě v autorizované důvěryhodné síti; heslo může být v takovém režimu odposlechnuto.

SQL účet smí pouze provádět schválenou vyhledávací proceduru. Používáme parametrizaci, ověřený TLS certifikát a omezenou dobu dotazu. Nezapisovat firemní konfiguraci nebo hesla do GitHubu, příkazové řádky či logu. DPAPI CurrentUser chrání data v klidu před jiným běžným účtem, ne před kompromitovaným vlastním účtem nebo administrátorem. Profil a oprávnění musí ověřit správce RDP.

Volající nemůže vybrat spustitelný soubor; konfiguruje jej místní uživatel. ID je kladné číselné, argumenty se předávají bez shellu. Vypnuté skupinové hovory jsou bezpečný výchozí stav. Diagnostika nevypisuje AMI rámce ani výjimky obsahující připojovací řetězce. Historie je pouze v paměti, maximálně 100 položek.

Otevřené kontroly: oprávnění a licence, skutečné verze serveru, izolace více RDP relací, audit závislostí, test certifikátů, zátěž a dlouhodobý běh, podpis distribuce a schválená akceptace. Tento dokument nepředstavuje dokončený bezpečnostní audit.

AMI při přihlášení požaduje pouze kategorii událostí call. Vývojové testy zahrnují fragmentaci, limity rámce, injekci AMI, odpojení EOF, zamítnutí přihlášení a oddělení pomalého lookup od směrování.

# Vývojová distribuce (nikoliv produkční release)

CI vytváří samostatný Windows x64 ZIP a SHA-256. Stahovat pouze z ověřeného běhu a zkontrolovat SHA-256. Soubor scripts/Install-Development.ps1 umí rozbalit ověřený ZIP do uživatelského adresáře LocalAppData/Programs/YaacidNext/<hash>, vedle předchozích verzí, bez administrátora. Kontrolní součet musí být získán z důvěryhodného zdroje, není náhradou digitálního podpisu.

Skript neprovádí automatické spuštění, nemění systémové služby ani nepřepisuje starou aplikaci. Návrat: ukončit klienta přes tray, vypnout jeho autostart, spustit předchozí schválenou verzi. Konfigurace v LocalAppData/YaacidNext je oddělena od binárek; před změnou zálohovat v rámci téhož uživatelského profilu. Při odstranění smazat jen konkrétní adresář dané verze, ne společnou konfiguraci.

Otevřené: podepisování, instalace/upgrade/odinstalace na cílovém Windows Serveru, schválení IT a práva k distribuci. Žádné automatické vydání ani produkční instalace.

CI ověřuje odmítnutí nesprávného SHA-256, rozbalení do uživatelského adresáře a syntetický DPAPI import z HKCU. Kontrola závislostí je součástí workflow; výsledek je v artefaktu. Zkouška interaktivního GUI a skutečného cílového OS zůstává samostatnou provozní akceptací.

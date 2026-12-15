# Vývojová verze – spuštění

Vyžaduje .NET 10 SDK a podporovaný Windows. Sestavení: `dotnet build src/YaacidNext.Windows -c Release`. Test: `dotnet run --project tests/YaacidNext.Smoke -c Release`.

Před připojením vyplnit schválené AMI údaje a vlastní DID. TLS je výchozí; nepoužívat nezabezpečené spojení mimo důvěryhodnou síť. Bez SQL funguje upozornění na číslo. Volitelný SQL adaptér vyžaduje lokálně schválenou uloženou proceduru a sloupce; ERP adaptér používá absolutní cestu a jeden argument na řádek s tokenem {id}. Nastavení je chráněno Windows DPAPI CurrentUser. Nezapisovat skutečné hodnoty do repozitáře.

Vývojová verze není schválena k produkčnímu nasazení. Kompatibilita staršího AMI, skutečného ERP, RDP a SQL musí být ověřena. Při ukončení přes křížek běží v tray, ukončení z nabídky ikony.

CI vytváří nepodepsaný vývojový ZIP pro win-x64 s kontrolním součtem SHA-256. Nejde o produkční instalátor. Volba skupinových hovorů je výchozí vypnutá; prefixy zadávat pouze pokud je uživatel oprávněn sledovat dané cíle. Přihlášení do Windows lze povolit samostatnou volbou HKCU Run.

Adaptér umožňuje volitelný druhý sloupec jména a rozhodnutí mezi kontaktem a organizací podle počtu shod. Při zapnutí musí být uvedeny také sloupce ID a názvu organizace; samostatná šablona argumentů je povinná pro otevření organizace. Nulový počet nebo neplatné ID nespouští ERP. Skutečné mapování je výhradně lokální konfigurace.

Rozšířené testy: `dotnet test tests/YaacidNext.Tests -c Release`. Záložky oddělují připojení, hovory, ERP a historii. U nešifrovaného AMI je vyžadováno explicitní povolení uložené v místním šifrovaném nastavení.

Pro počáteční migraci lze použít `scripts/Import-LocalSettings.ps1`: explicitně mapuje zadané hodnoty z vlastního HKCU, zapisuje jen DPAPI šifrovanou konfiguraci a nepovoluje přepsání existujícího nastavení. Neimportuje automatické spuštění ani SQL tajemství. Po importu je nutná ruční kontrola a autorizace připojení.

Záložka Diagnostika uchovává posledních 100 stavových změn v paměti. Při obnově spojení je zachována informace o posledním výpadku. Hovor se skrytým číslem se zobrazí jako neznámý; SQL vyhledání se neprovádí. Historie ani diagnostika se neukládají na disk.

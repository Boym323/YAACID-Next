# Pravidla vývoje

- Dokumentaci a issues vést česky. Před změnou načíst relevantní požadavky a dokumentaci; HomeWiki je autoritativní evidence provozu, veřejné odkazy na interní wiki nezveřejňovat.
- Používat nezávislou implementaci a syntetická data. Žádné skutečné firemní údaje, logy, binárky, dekompilované zdroje, hesla ani interní adresy v kódu, issues, CI či artefaktech.
- Změny po etapách přes PR, testy a kontrolu bezpečnosti. Neoznačovat testy za úspěšné bez důkazu.
- AMI komunikaci, směrování událostí a integrace oddělit od GUI. Žádné blokující SQL v přijímacím vlákně; žádná tajemství v logu.
- Produkční přístup a nasazení pouze se schválením vlastníka infrastruktury. Ověřit verzi Windows Server a práva k původní aplikaci.
- Po významné změně aktualizovat relevantní soukromou provozní dokumentaci a ověřit zápis.

# IKEA Lampen

Windows-programma om je IKEA-lampen met een **DIRIGERA-hub** vanaf je pc te bedienen.

- Lampen per kamer: aan/uit, helderheid, warm/koud wit en kleur
- Stopcontacten aan/uit
- Scènes als lijst (zelf te rangschikken), met compacte weergave "Alleen scènes"
- Systeemvak-icoon, starten met Windows, automatische updates

## Installeren

1. Download `IkeaLampen.exe` bij de nieuwste [release](https://github.com/habborubriek-sys/Ikealampen/releases/latest).
2. Zet hem in een vaste map (bijv. Documenten) en start hem.
3. Klik op **Hub zoeken**, druk op de knop onder op de hub en klik op **Klaar**.

Nieuwe versies verschijnen vanzelf in het programma (knop *Nu bijwerken*).

## Techniek

C# / WinForms op .NET Framework 4.7.2 (standaard aanwezig in Windows 10/11). Praat lokaal met de
DIRIGERA via de (onofficiële) REST-interface op poort 8443. Bouwen: `./build.sh` (Mono `mcs`).

De koppelcode met de hub wordt versleuteld (Windows DPAPI) opgeslagen in `%APPDATA%\IkeaLampen\config.json`
en staat nooit in deze repository.

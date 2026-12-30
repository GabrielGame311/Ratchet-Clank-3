# Ratchet and Clank 3 PC Edition

Ett fanprojekt som bygger upp *Ratchet & Clank 3* (*Up Your Arsenal*) för PC i Unity. Målet är att rörelser, vapen, fiender, uppdrag och filmscener ska kännas som i originalspelet.

> Projektet är under utveckling (version 0.1). Allt är inte klart, och banor och funktioner ändras ofta.

## Det här finns i spelet

- **Ratchets rörelser:** dubbelhopp, glidflykt med Clank, långhopp, volthopp, vägghopp, linor och Charge Boots.
- **Vapen:** skiftnyckeln med kombo, hyperslag och kast, samt bland annat Shock Blaster, Nitro Launcher, Plasma Whip och Infector. Vapnen går upp i nivå och väljs i ett vapenhjul.
- **Uppdrag:** strider tillsammans med Galactic Rangers, bultar att skruva, dropships som släpper fiender, skeppsstrider och fritt fall.
- **Filmscener:** scener från originalet som spelas upp med Unity Timeline.
- **Annat:** butik, rustningar, sparning, minispel och en bana där man spelar som Qwark.
- **Styrning:** tangentbord och mus eller handkontroll.

## Banor

Veldin, Florana, Starship Phoenix, Marcadia, Annihilation Nation, Aquatos, Tyhrranosis, Blackwater City, Holostar Studios, Metropolis, Zeldrin Starport, Aridia, Qwarks gömställe och Command Center. Hur långt banorna har kommit varierar.

## Kontroller

| Gör | Tangentbord och mus | Handkontroll (PlayStation) |
|---|---|---|
| Gå | WASD | Vänster spak eller styrkorset |
| Kamera | Musen | Höger spak |
| Hoppa, dubbelhopp | Mellanslag | Kryss |
| Huka | C | R1 |
| Skjuta | Vänster musknapp | Cirkel |
| Slå med skiftnyckeln | F | Fyrkant |
| Kasta skiftnyckeln | Höger musknapp, eller C + F | R1 + fyrkant |
| Använda, prata, köpa | E | Triangel |
| Vapenhjulet | B | Triangel |
| Charge Boots | Vänster skift | R1 två gånger |
| Pausmeny | Esc | Options |

## Öppna projektet

1. Installera [Unity](https://unity.com/download) **6000.3.9f1** och [Git LFS](https://git-lfs.com).
2. Ladda ner projektet:
   ```
   git lfs install
   git clone https://github.com/GabrielGame311/Ratchet-Clank-3.git
   ```
3. Öppna mappen i Unity Hub. Första gången tar det en stund innan allt är inläst.
4. Öppna scenen `Assets/Ratchet and Clank 3/Scenes/MainMenu.unity` och tryck på Play.

Saknas bilder, ljud eller modeller efter nedladdningen beror det troligen på att projektets LFS-utrymme på GitHub är slut för tillfället.

## Mappar

| Mapp | Innehåll |
|---|---|
| `Assets/Ratchet and Clank 3/Scenes` | Spelets banor och menyer |
| `Assets/Ratchet and Clank 3/Prefab` | Spelaren, vapen, fiender, skepp och annat |
| `Assets/Cutscene` | Filmscener, banornas splines och modeller till dem |
| `Assets/Editor/RatchetImporter` | Moby Importer, verktyget som läser in modeller, banor, filmscener och ljud. Finns i Unity under `Tools > Ratchet & Clank 3` |

Projektet använder Universal Render Pipeline, Cinemachine, Timeline, Splines och Input System.

## Om rättigheter

Det här är ett ideellt fanprojekt och har ingen koppling till Sony Interactive Entertainment eller Insomniac Games. *Ratchet & Clank* med figurer, namn, musik och grafik tillhör sina rättighetsinnehavare.

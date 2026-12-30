# Ratchet and Clank 3 PC Edition

A fan project that rebuilds *Ratchet & Clank 3* (*Up Your Arsenal*) for PC in Unity. The goal is for the movement, weapons, enemies, missions and cutscenes to feel like the original game.

> The project is in development (version 0.1). Not everything is finished, and levels and features change often.

## What's in the game

- **Ratchet's movement:** double jump, gliding with Clank, long jump, side flip, wall jump, ziplines and Charge Boots.
- **Weapons:** the wrench with its combo, hyper-strike and throw, plus the Shock Blaster, Nitro Launcher, Plasma Whip, Infector and more. Weapons level up and are picked from a weapon wheel.
- **Missions:** battles alongside the Galactic Rangers, bolts to turn, dropships that drop off enemies, ship battles and free fall.
- **Cutscenes:** scenes from the original game, played with Unity Timeline.
- **More:** a shop, armor, saving, minigames and a level where you play as Qwark.
- **Input:** keyboard and mouse, or a controller.

## Levels

Veldin, Florana, Starship Phoenix, Marcadia, Annihilation Nation, Aquatos, Tyhrranosis, Blackwater City, Holostar Studios, Metropolis, Zeldrin Starport, Aridia, Qwark's Hideout and Command Center. How far along each level is varies.

## Controls

| Action | Keyboard and mouse | Controller (PlayStation) |
|---|---|---|
| Move | WASD | Left stick or D-pad |
| Camera | Mouse | Right stick |
| Jump, double jump | Space | Cross |
| Crouch | C | R1 |
| Shoot | Left mouse button | Circle |
| Swing the wrench | F | Square |
| Throw the wrench | Right mouse button, or C + F | R1 + Square |
| Use, talk, buy | E | Triangle |
| Weapon wheel | B | Triangle |
| Charge Boots | Left Shift | R1 twice |
| Pause menu | Esc | Options |

## Opening the project

1. Install [Unity](https://unity.com/download) **6000.3.9f1** and [Git LFS](https://git-lfs.com).
2. Download the project:
   ```
   git lfs install
   git clone https://github.com/GabrielGame311/Ratchet-Clank-3.git
   ```
3. Open the folder in Unity Hub. The first import takes a while.
4. Open the scene `Assets/Ratchet and Clank 3/Scenes/MainMenu.unity` and press Play.

If images, sounds or models are missing after the download, the project's LFS quota on GitHub has probably run out for the moment.

## Folders

| Folder | Contents |
|---|---|
| `Assets/Ratchet and Clank 3/Scenes` | The game's levels and menus |
| `Assets/Ratchet and Clank 3/Prefab` | The player, weapons, enemies, ships and more |
| `Assets/Cutscene` | Cutscenes, level splines and the models they use |
| `Assets/Editor/RatchetImporter` | Moby Importer, the tool that imports models, levels, cutscenes and sounds. Found in Unity under `Tools > Ratchet & Clank 3` |

The project uses the Universal Render Pipeline, Cinemachine, Timeline, Splines and the Input System.

## Legal

This is a non-profit fan project and is not affiliated with Sony Interactive Entertainment or Insomniac Games. *Ratchet & Clank*, including its characters, names, music and artwork, belongs to its respective owners.

# Minecraft

Shows your modpack, your dimension, your skin and the server's player count on your Discord profile. Works with Minecraft: Java Edition; nothing to set up.

## Turn off the modpack's own card

Many modpacks show a Discord card of their own, which can hide Aura's. Aura tells you in the plugin's status when it finds one of the first two.

| Modpack | How to turn its card off |
|---|---|
| All the Mods (AllTheTweaks) | In the game, open **Mods → AllTheTweaks → Config** and turn off **Discord Rich Presence Enabled**. No restart needed. |
| Older All the Mods versions without that switch | Set `discord = false` in `config/allthetweaks-common.toml` and restart the game. |
| Better MC and others with Simple Discord Rich Presence | Set `"enabled": false` in `config/sdrp-common.json5` and restart the game. |
| Anything else | Look for a mod with "Discord" or "Presence" in its name, then turn its card off in its settings or disable the mod in your launcher. |

The `config` folder is in the modpack's own folder, which your launcher can open for you.

## Live details

Your biome, your quests and the item in your hand are only known inside the game. Turn on **Use live details** to show them in modpacks with KubeJS, such as All the Mods. Aura then adds one small script, `aura_presence.js`, to the modpack's `kubejs/client_scripts` folder. Press **F3+T** in the game to load it. Turning the setting off while the game runs removes the script.

# AION 2 for Aura

Shows AION 2 on your Discord profile: where you are (logging in, choosing a character, in the Abyss, in a dungeon, in the Arena, on a quest, exploring Atreia) with a timer, and the character you play with its level and class. It also shows when you're fighting, flying, or in a party or force, with the number of players.

## Your character needs Npcap

To know which character you play, Aura reads AION 2's network traffic on your PC. It does that with [Npcap](https://npcap.com), the capture driver Wireshark uses. Without Npcap, the card still shows where you are, and you can type a character name in the plugin's settings instead.

1. Download the Npcap installer from [npcap.com](https://npcap.com/#download).
2. Run it and keep the default options. Leave **Restrict Npcap driver's access to Administrators only** unticked, so Aura can read without running as administrator.
3. That's it: Aura notices Npcap within a few seconds, without a restart.
4. Start AION 2 and pick a character, or teleport once if the game is already running. Aura shows it once you enter the world, and follows you when you switch characters. If Aura starts while you're already playing, your character appears after your next teleport.

## What Aura reads, and what it doesn't

- Only the traffic between AION 2 and its servers, and only what the servers send. Aura looks for the character you enter the world with and whether you're fighting, flying or in a party, and sends nothing to the game. It counts the players in your party, but doesn't read or keep their names, and doesn't read chat. It keeps only your last character's name, server, class and level, in its own settings.
- It never touches the game itself: no reading or changing its memory, no injecting, no automation.
- The character's name, level and class come from the game. The server and the character page come from AION 2's official site, aion2.plaync.com, which can take a while to know a new name.

NCSOFT doesn't approve third-party programs for AION 2, and tools that read the game's traffic, like damage meters, are used at your own risk. If you'd rather not, turn off **Find my character with Npcap** in the plugin's settings.

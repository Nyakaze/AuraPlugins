(() => {
  const Minecraft = Java.loadClass('net.minecraft.client.Minecraft')
  const QuestFile = Platform.isLoaded('ftbquests') ? Java.loadClass('dev.ftb.mods.ftbquests.client.ClientQuestFile') : null
  let ticks = 0
  let failures = 0
  let quests = null

  function countQuests() {
    if (!QuestFile || !QuestFile.exists()) return null

    const file = QuestFile.getInstance()
    const team = file.selfTeamData

    if (!team) return null

    let done = 0
    let total = 0

    file.forAllQuests(quest => {
      if (quest.hasTag('arr')) return

      total++

      if (team.isCompleted(quest)) done++
    })

    return { done: done, total: total }
  }

  function describe(client) {
    const held = client.player.getMainHandItem()
    const details = {
      biome: client.level.getBiome(client.player.blockPosition()).getRegisteredName(),
      item: held.isEmpty() ? '' : held.getHoverName().getString()
    }

    if (quests) details.quests = quests

    return details
  }

  ClientEvents.tick(() => {
    const client = Minecraft.getInstance()

    if (!client.level || !client.player) {
      ticks = 0
      quests = null
      return
    }

    ticks++

    if (failures > 5 || ticks % 100 != 0) return

    try {
      if (!quests || ticks % 600 == 0) quests = countQuests()

      JsonIO.write('local/aura-presence.json', describe(client))
      failures = 0
    } catch (error) {
      failures++
      console.warn('Aura: ' + error)
    }
  })
})()

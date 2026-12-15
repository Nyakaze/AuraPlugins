using System.Text.Json;
using System.Text.RegularExpressions;

namespace Aura.Presence.Minecraft;

public sealed record QuestCount(int Done, int Total);

public sealed partial record MinecraftLive(string? Biome, string? HeldItem, QuestCount? Quests)
{
    public static MinecraftLive? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);

            if (document.RootElement is not { ValueKind: JsonValueKind.Object } root)
                return null;

            var quests = root.TryGetProperty("quests", out var count) && Number(count, "done") is { } done && Number(count, "total") is { } total &&
                         done >= 0 && total >= done && total > 0
                ? new QuestCount(done, total)
                : null;

            return new MinecraftLive(Text(root, "biome") is { } biome && Identifier().IsMatch(biome) ? biome : null, Text(root, "item"), quests);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement parent, string key) =>
        parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text ? text : null;

    private static int? Number(JsonElement parent, string key) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.GetDouble() is var number && number == (int)number
            ? (int)number
            : null;

    [GeneratedRegex("^[a-z0-9_.-]+:[a-z0-9_./-]+$")]
    private static partial Regex Identifier();
}

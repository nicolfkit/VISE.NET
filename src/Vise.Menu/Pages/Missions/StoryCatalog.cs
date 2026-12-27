namespace ViseMenu.Data;

internal sealed record StoryMission(uint Node, string Title, string Id, string Category, int Chapter, bool SelfStart);

internal static partial class Catalogs
{
    internal static IReadOnlyList<StoryMission> StoryMissions => StoryMissionData.Value;
    private static readonly Lazy<IReadOnlyList<StoryMission>> StoryMissionData =
        new(() => Read("StoryMissions", r => new StoryMission(r[0].GetUInt32(), r[1].GetString()!, r[2].GetString()!,
            r[3].GetString()!, r[4].GetInt32(), r[5].GetBoolean())));
}

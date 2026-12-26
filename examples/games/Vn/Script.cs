namespace Niantu.Games.VisualNovel;

/// <summary>One choice button: its label and the node it jumps to.</summary>
public sealed record VnChoice(string Label, int Next);

/// <summary>
/// One script node: who speaks and with which portrait, the lines to type
/// out, and where the story goes -- a next node, a choice list or an ending
/// name. Entering an ending node ends the run immediately (its line shows in
/// full). SavePoint marks where a host would snapshot: the game counts visits
/// and emits "savepoint". Pure game data, not snapshot state.
/// </summary>
public sealed record VnNode(
    string Speaker,
    string Portrait,
    string[] Lines,
    int Next,
    VnChoice[]? Choices,
    string? Ending,
    bool SavePoint);

/// <summary>
/// "星夜灯塔" -- the sample visual novel (scope.md target type): narration
/// and 小月's dialog, two choice points, four endings and two save points.
/// Portrait names map onto the textures a host mounts from `textures/`.
/// </summary>
public static class VnScript
{
    /// <summary>Portrait name for 小月 (textures/vn-moon.png).</summary>
    public const string Moon = "moon";

    /// <summary>Node ids used by tests and eval tasks.</summary>
    public const int Intro = 0;
    public const int Choice1 = 1;
    public const int Stargaze = 2;
    public const int Talk = 3;
    public const int EndingMeteor = 4;
    public const int EndingFriend = 5;
    public const int EndingMoonlight = 6;
    public const int EndingLeave = 7;

    public static readonly VnNode[] Nodes =
    {
        new("旁白", "", new[] { "夜晚的灯塔亮着。", "你慢慢走上塔顶。" }, 1, null, null, true),
        new("小月", Moon, new[] { "旅人，你也来看星星吗？", "今晚的星星，比任何时候都亮。" }, -1,
            new[] { new VnChoice("看星星", Stargaze), new VnChoice("说话", Talk), new VnChoice("离开", EndingLeave) },
            null, false),
        new("小月", Moon, new[] { "你们一起看着星空。", "流星划过夜空。" }, EndingMeteor, null, null, true),
        new("小月", Moon, new[] { "她笑了起来。", "灯塔守着这片海，已经一百年了。" }, -1,
            new[] { new VnChoice("相信传说", EndingFriend), new VnChoice("只是笑笑", EndingMoonlight) },
            null, false),
        new("旁白", "", new[] { "你闭上眼，静静看着星星。" }, -1, null, "流星", false),
        new("小月", Moon, new[] { "谢谢你相信我。" }, -1, null, "朋友", false),
        new("小月", Moon, new[] { "你笑得，像海上的月光。" }, -1, null, "月光", false),
        new("旁白", "", new[] { "你转身离开了灯塔。" }, -1, null, "离开", false),
    };
}

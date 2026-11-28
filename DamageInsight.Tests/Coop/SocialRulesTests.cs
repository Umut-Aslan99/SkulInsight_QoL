using System.IO;
using System.Linq;
using DamageInsight.Coop;
using DamageInsight.Coop.Social;
using Xunit;

namespace DamageInsight.Tests;

/// <summary>0.18.0 social co-op (docs/coop/SPECS_0.18.0.md): chat lines, the send gaps, the Steam-friend consent of
/// matchmade partners, the lasting player key and the block list file.</summary>
public class SocialRulesTests
{
    [Fact]
    public void A_chat_line_is_cleaned_and_cut_at_60_characters()
    {
        Assert.Equal("hello there", SocialRules.CleanChat("  hello \n\t there  "));
        Assert.Equal("", SocialRules.CleanChat(" \r\n "));
        Assert.Equal("ab", SocialRules.CleanChat("a​b‮"));
        string longLine = new string('x', 100);
        Assert.Equal(SocialRules.MaxChatChars, SocialRules.CleanChat(longLine).Length);
    }

    [Fact]
    public void Every_script_stays_as_typed()
    {
        foreach (string line in new[] { "좋아, 다음 방으로 가자", "待って、回復する", "等一下，我在捡东西", "這個頭骨很強！", "Подожди меня", "Czekaj, leczę się", "¡Vamos!" })
            Assert.Equal(line, SocialRules.CleanChat(line));
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        string line = new string('a', SocialRules.MaxChatChars - 1) + "😀😀";
        string clean = SocialRules.CleanChat(line);
        Assert.False(char.IsHighSurrogate(clean[clean.Length - 1]));
        Assert.True(clean.Length <= SocialRules.MaxChatChars);
    }

    [Fact]
    public void Sixty_characters_fit_the_wire_limit()
    {
        string worst = string.Concat(Enumerable.Repeat("😀", 30)); // 4 bytes per pair: the most bytes per character
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(SocialRules.CleanChat(worst)) <= SocialRules.MaxChatBytes);
        string cjk = new string('漢', 60);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(SocialRules.CleanChat(cjk)) <= SocialRules.MaxChatBytes);
    }

    [Fact]
    public void Tags_typed_in_a_line_stay_text()
    {
        Assert.Equal("<noparse><size=200>big</ noparse></noparse>", SocialRules.NoTags("<size=200>big</noparse>"));
    }

    [Fact]
    public void The_gate_lets_one_through_per_gap()
    {
        var gate = new RateGate(1.0);
        Assert.True(gate.TryPass(10.0));
        Assert.False(gate.TryPass(10.5));
        Assert.True(gate.TryPass(11.0));
    }

    [Fact]
    public void The_friend_button_needs_both_players()
    {
        var consent = new FriendConsent();
        Assert.False(consent.Agreed(1));
        Assert.True(consent.Toggle(1));
        Assert.False(consent.Agreed(1));
        Assert.True(consent.Heard(1, true));
        Assert.True(consent.Agreed(1));
        Assert.False(consent.Toggle(1)); // taken back
        Assert.False(consent.Agreed(1));
        consent.Toggle(1);
        consent.Forget(1);
        Assert.False(consent.Offered(1) || consent.TheyOffered(1));
    }

    [Fact]
    public void The_player_key_hides_the_steam_id_and_is_the_same_everywhere()
    {
        ulong id = 76561198012345678UL;
        string key = SocialRules.PlayerKey(id);
        Assert.Equal(17, key.Length);
        Assert.StartsWith("k", key);
        Assert.DoesNotContain("12345678", key);
        Assert.Equal(key, SocialRules.PlayerKey(id));
        Assert.NotEqual(key, SocialRules.PlayerKey(id + 1));
        Assert.Equal("", SocialRules.PlayerKey(0));
    }

    [Fact]
    public void Test_copies_have_no_real_steam_id()
    {
        Assert.False(SocialRules.IsRealSteamId(DamageInsight.Coop.Match.CoopMatchmaking.TestSteamId(2)));
        Assert.True(SocialRules.IsRealSteamId(76561198012345678UL));
        Assert.False(SocialRules.IsRealSteamId(0));
    }

    [Fact]
    public void The_block_list_keeps_keys_and_names_in_its_file()
    {
        string file = Path.Combine(Path.GetTempPath(), "skulinsight_blocked_" + System.Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            BlockList.PathOverride = file;
            BlockList.Reload();
            string key = SocialRules.PlayerKey(76561198000000001UL);
            BlockList.Add(key, "Some\tName");
            BlockList.Add(key, "again");
            Assert.Equal(1, BlockList.Count);
            BlockList.Reload();
            Assert.True(BlockList.Contains(key));
            Assert.Equal("SomeName", BlockList.All[0].name); // control characters dropped (Protocol.CleanName)
            Assert.DoesNotContain("76561198000000001", File.ReadAllText(file));
            BlockList.Remove(key);
            BlockList.Reload();
            Assert.Equal(0, BlockList.Count);
        }
        finally
        {
            BlockList.PathOverride = null;
            BlockList.Reload();
            File.Delete(file);
        }
    }

    [Fact]
    public void The_wheel_picks_the_sticker_the_mouse_points_at()
    {
        Assert.Equal(-1, SocialRules.WheelSlot(5, 5, 40));      // the middle: nothing
        Assert.Equal(0, SocialRules.WheelSlot(0, 100, 40));     // up
        Assert.Equal(2, SocialRules.WheelSlot(100, 0, 40));     // right
        Assert.Equal(4, SocialRules.WheelSlot(0, -100, 40));    // down
        Assert.Equal(6, SocialRules.WheelSlot(-100, 0, 40));    // left
        Assert.Equal(1, SocialRules.WheelSlot(70, 70, 40));     // up right
        Assert.Equal(7, SocialRules.WheelSlot(-70, 70, 40));    // up left
        Assert.Equal(8, SocialRules.Stickers.Length);
    }

    [Fact]
    public void The_ticket_names_blocked_players_by_key_only()
    {
        var ticket = new DamageInsight.Coop.Match.MatchTicket { Player = "p", SteamId = "76561198000000001" };
        Assert.DoesNotContain("blocked", ticket.ToJson());
        string key = SocialRules.PlayerKey(76561198000000002UL);
        ticket.Blocked.Add(key);
        Assert.Contains("\"blocked\":[\"" + key + "\"]", ticket.ToJson());
        Assert.DoesNotContain("76561198000000002", ticket.ToJson());
    }
}

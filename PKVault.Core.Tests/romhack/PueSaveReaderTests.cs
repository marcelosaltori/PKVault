using System.Text;
using PKHeX.Core;
using PKVault.Core;

namespace PKVault.Core.Tests;

public class PueSaveReaderTests
{
    private const string SamplePueJson = """
    {
      "game_version": "0.8.1",
      "pue_version": "1.4.0",
      "state": {
        "player_name": "HORSE",
        "trainer_id": 14511,
        "player_gender": "male",
        "play_time": 298.89,
        "money": 3175,
        "party": [
          {
            "species": "Charmander",
            "nickname": "",
            "level": 6,
            "xp": 206,
            "nature": "rash",
            "gender": "male",
            "ball": "poke_ball",
            "friend": 70,
            "met_level": 5,
            "shiny": false,
            "egg": false,
            "ability_slot": 0,
            "ot_id": "14511",
            "ivs": { "hp": 28, "atk": 16, "def": 7, "spa": 27, "spd": 18, "spe": 14 },
            "evs": { "hp": 0, "atk": 0, "def": 1, "spa": 1, "spd": 0, "spe": 1 },
            "moves": ["growl", "scratch", "ember"]
          }
        ],
        "box": [
          {
            "species": "Pikachu",
            "nickname": "Sparky",
            "level": 12,
            "nature": "timid",
            "shiny": true,
            "moves": ["thunderbolt"]
          }
        ]
      }
    }
    """;

    [Fact]
    public void TryCreateReadOnlySaveFile_ParsesPartyBoxAndTrainer()
    {
        var bytes = Encoding.UTF8.GetBytes(SamplePueJson);
        var sav = PueSaveReader.TryCreateReadOnlySaveFile(bytes, "pue_save.json");

        Assert.NotNull(sav);
        Assert.False(sav.State.Exportable);
        Assert.Equal("pue_save.json", sav.Metadata.FilePath);
        Assert.Equal("HORSE", sav.OT);
        Assert.Equal((ushort)14511, sav.TID16);

        var party0 = sav.GetPartySlotAtIndex(0);
        Assert.Equal((ushort)4, party0.Species); // Charmander
        Assert.Equal(Nature.Rash, party0.Nature);
        Assert.Equal(28, party0.IV_HP);
        Assert.Equal(27, party0.IV_SPA);
        Assert.Equal((ushort)45, party0.Move1); // Growl
        Assert.Equal((ushort)10, party0.Move2); // Scratch
        Assert.Equal((ushort)52, party0.Move3); // Ember

        var box0 = sav.GetBoxSlotAtIndex(0, 0);
        Assert.Equal((ushort)25, box0.Species); // Pikachu
        Assert.Equal("Sparky", box0.Nickname);
        Assert.True(box0.IsShiny);
        Assert.Equal((ushort)85, box0.Move1); // Thunderbolt
    }

    [Fact]
    public void TryCreateReadOnlySaveFile_IgnoresNonPueJson()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"hello": "world"}""");
        Assert.Null(PueSaveReader.TryCreateReadOnlySaveFile(bytes, "other.json"));
    }
}

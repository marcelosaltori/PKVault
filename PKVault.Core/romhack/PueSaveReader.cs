using System.Text;
using System.Text.Json;
using PKHeX.Core;

namespace PKVault.Core;

/// <summary>
/// Read-only parser for Project Ultimate Evolved (Godot fangame) save.json files.
/// Maps party and box Pokémon into a non-exportable in-memory SAV9SV container so PKVault
/// can display them alongside official saves without touching the game's own cloud/local save.
/// </summary>
public static class PueSaveReader
{
    private static readonly Lazy<Dictionary<string, ushort>> SpeciesByKey = new(() =>
    {
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        var names = GameInfo.Strings.Species;
        for (int i = 1; i < names.Count; i++)
        {
            var key = NormalizeKey(names[i]);
            if (!string.IsNullOrEmpty(key))
                map.TryAdd(key, (ushort)i);
        }
        return map;
    });

    private static readonly Lazy<Dictionary<string, ushort>> MovesByKey = new(() =>
    {
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        var names = GameInfo.Strings.Move;
        for (int i = 1; i < names.Count; i++)
        {
            var key = NormalizeKey(names[i]);
            if (!string.IsNullOrEmpty(key))
                map.TryAdd(key, (ushort)i);
        }
        return map;
    });

    private static readonly Dictionary<string, byte> BallByKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["poke_ball"] = (byte)Ball.Poke,
        ["pokeball"] = (byte)Ball.Poke,
        ["great_ball"] = (byte)Ball.Great,
        ["greatball"] = (byte)Ball.Great,
        ["ultra_ball"] = (byte)Ball.Ultra,
        ["ultraball"] = (byte)Ball.Ultra,
        ["master_ball"] = (byte)Ball.Master,
        ["masterball"] = (byte)Ball.Master,
        ["premier_ball"] = (byte)Ball.Premier,
        ["luxury_ball"] = (byte)Ball.Luxury,
        ["dusk_ball"] = (byte)Ball.Dusk,
        ["quick_ball"] = (byte)Ball.Quick,
        ["timer_ball"] = (byte)Ball.Timer,
        ["nest_ball"] = (byte)Ball.Nest,
        ["net_ball"] = (byte)Ball.Net,
        ["dive_ball"] = (byte)Ball.Dive,
        ["heal_ball"] = (byte)Ball.Heal,
        ["repeat_ball"] = (byte)Ball.Repeat,
        ["safari_ball"] = (byte)Ball.Safari,
        ["cherish_ball"] = (byte)Ball.Cherish,
        ["beast_ball"] = (byte)Ball.Beast,
        ["dream_ball"] = (byte)Ball.Dream,
    };

    public static bool LooksLikeJson(ReadOnlySpan<byte> data)
    {
        int i = 0;
        // Skip UTF-8 BOM if present
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            i = 3;
        while (i < data.Length && data[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            i++;
        return i < data.Length && data[i] == (byte)'{';
    }

    public static SaveFile? TryCreateReadOnlySaveFile(ReadOnlySpan<byte> data, string path)
    {
        if (!LooksLikeJson(data))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(data.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            if (!root.TryGetProperty("pue_version", out _) || !root.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.Object)
                return null;

            string trainerName = GetString(state, "player_name", "PUE");
            ushort tid16 = (ushort)(GetInt(state, "trainer_id", 0) & 0xFFFF);
            byte gender = (byte)(GetString(state, "player_gender", "").Equals("female", StringComparison.OrdinalIgnoreCase) ? 1 : 0);

            var sav = new SAV9SV
            {
                OT = trainerName,
                TID16 = tid16,
                SID16 = 0,
                Gender = gender,
                Language = (int)LanguageID.English,
            };

            sav.SetBoxName(0, "PUE Box 1");

            // Load party (up to 6)
            if (state.TryGetProperty("party", out var party) && party.ValueKind == JsonValueKind.Array)
            {
                int slot = 0;
                foreach (var entry in party.EnumerateArray())
                {
                    if (slot >= 6)
                        break;
                    var pk = TryDecodePokemon(entry, trainerName, tid16, gender);
                    if (pk != null)
                    {
                        sav.SetPartySlotAtIndex(pk, slot++);
                    }
                }
            }

            // Load PC box
            if (state.TryGetProperty("box", out var box) && box.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (var entry in box.EnumerateArray())
                {
                    int boxNum = idx / sav.BoxSlotCount;
                    int boxSlot = idx % sav.BoxSlotCount;
                    if (boxNum >= sav.BoxCount)
                        break;
                    var pk = TryDecodePokemon(entry, trainerName, tid16, gender);
                    if (pk != null)
                    {
                        sav.SetBoxSlotAtIndex(pk, boxNum, boxSlot);
                        idx++;
                    }
                }
            }

            // Blank SAV9SV has State.Exportable = false by default (read-only safety),
            // which makes SetExtraInfo skip FilePath; set FilePath/FileName explicitly for PKVault.
            SetReadOnlyMetadata(sav, path);
            return sav;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static PK9? TryDecodePokemon(JsonElement entry, string defaultOt, ushort defaultTid, byte defaultGender)
    {
        if (entry.ValueKind != JsonValueKind.Object)
            return null;

        string speciesName = GetString(entry, "species", "");
        if (!SpeciesByKey.Value.TryGetValue(NormalizeKey(speciesName), out ushort speciesId))
            return null;

        int level = Math.Clamp(GetInt(entry, "level", 1), 1, 100);
        int exp = GetInt(entry, "xp", 0);
        string nickname = GetString(entry, "nickname", "").Trim();
        bool isShiny = GetBool(entry, "shiny", false);
        bool isEgg = GetBool(entry, "egg", false);
        int friendship = Math.Clamp(GetInt(entry, "friend", 70), 0, 255);
        int metLevel = Math.Clamp(GetInt(entry, "met_level", level), 0, 100);
        string ballKey = GetString(entry, "ball", "poke_ball");
        string natureStr = GetString(entry, "nature", "hardy");
        string genderStr = GetString(entry, "gender", "");

        ushort tid = defaultTid;
        if (int.TryParse(GetString(entry, "ot_id", ""), out int parsedOtId))
            tid = (ushort)(parsedOtId & 0xFFFF);

        Nature nature = Enum.TryParse<Nature>(natureStr, ignoreCase: true, out var parsedNature)
            ? parsedNature
            : Nature.Hardy;

        var pk = new PK9
        {
            Species = speciesId,
            TID16 = tid,
            SID16 = 0,
            OriginalTrainerName = string.IsNullOrEmpty(defaultOt) ? "PUE" : defaultOt,
            OriginalTrainerGender = defaultGender,
            Language = (int)LanguageID.English,
            Version = GameVersion.VL,
            CurrentLevel = (byte)level,
            OriginalTrainerFriendship = (byte)friendship,
            MetLevel = (byte)metLevel,
            IsEgg = isEgg,
            Ball = BallByKey.TryGetValue(ballKey, out var b) ? b : (byte)Ball.Poke,
            Nature = nature,
        };

        if (exp > 0)
            pk.EXP = (uint)exp;

        if (entry.TryGetProperty("ivs", out var ivs) && ivs.ValueKind == JsonValueKind.Object)
        {
            pk.IV_HP = Math.Clamp(GetInt(ivs, "hp", 0), 0, 31);
            pk.IV_ATK = Math.Clamp(GetInt(ivs, "atk", 0), 0, 31);
            pk.IV_DEF = Math.Clamp(GetInt(ivs, "def", 0), 0, 31);
            pk.IV_SPA = Math.Clamp(GetInt(ivs, "spa", 0), 0, 31);
            pk.IV_SPD = Math.Clamp(GetInt(ivs, "spd", 0), 0, 31);
            pk.IV_SPE = Math.Clamp(GetInt(ivs, "spe", 0), 0, 31);
        }

        if (entry.TryGetProperty("evs", out var evs) && evs.ValueKind == JsonValueKind.Object)
        {
            pk.EV_HP = Math.Clamp(GetInt(evs, "hp", 0), 0, 252);
            pk.EV_ATK = Math.Clamp(GetInt(evs, "atk", 0), 0, 252);
            pk.EV_DEF = Math.Clamp(GetInt(evs, "def", 0), 0, 252);
            pk.EV_SPA = Math.Clamp(GetInt(evs, "spa", 0), 0, 252);
            pk.EV_SPD = Math.Clamp(GetInt(evs, "spd", 0), 0, 252);
            pk.EV_SPE = Math.Clamp(GetInt(evs, "spe", 0), 0, 252);
        }

        if (entry.TryGetProperty("moves", out var moves) && moves.ValueKind == JsonValueKind.Array)
        {
            ushort[] moveIds = new ushort[4];
            int mi = 0;
            foreach (var m in moves.EnumerateArray())
            {
                if (mi >= 4)
                    break;
                if (m.ValueKind == JsonValueKind.String &&
                    MovesByKey.Value.TryGetValue(NormalizeKey(m.GetString() ?? ""), out ushort moveId))
                {
                    moveIds[mi++] = moveId;
                }
            }
            pk.Move1 = moveIds[0];
            pk.Move2 = moveIds[1];
            pk.Move3 = moveIds[2];
            pk.Move4 = moveIds[3];
        }

        int abilitySlot = GetInt(entry, "ability_slot", 0);
        pk.RefreshAbility(Math.Clamp(abilitySlot, 0, 2));

        pk.Gender = genderStr.ToLowerInvariant() switch
        {
            "male" => 0,
            "female" => 1,
            "genderless" => 2,
            _ => pk.GetSaneGender(),
        };

        if (!string.IsNullOrEmpty(nickname))
        {
            pk.Nickname = nickname;
            pk.IsNicknamed = true;
        }
        else
        {
            pk.ClearNickname();
        }

        if (isShiny)
            pk.SetShiny();
        else
            pk.SetUnshiny();

        pk.HealPP();
        pk.ResetPartyStats();
        pk.RefreshChecksum();

        return pk;
    }

    public static void SetReadOnlyMetadata(SaveFile sav, string path)
    {
        sav.Metadata.SetExtraInfo(path);
        if (!string.IsNullOrWhiteSpace(sav.Metadata.FilePath))
            return;

        var metaType = typeof(SaveFileMetadata);
        metaType.GetProperty(nameof(SaveFileMetadata.FilePath))?.SetValue(sav.Metadata, path);
        metaType.GetProperty(nameof(SaveFileMetadata.FileName))?.SetValue(sav.Metadata, Path.GetFileName(path));
        metaType.GetProperty(nameof(SaveFileMetadata.FileFolder))?.SetValue(sav.Metadata, Path.GetDirectoryName(path));
    }

    private static string NormalizeKey(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static string GetString(JsonElement obj, string prop, string fallback) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? fallback
            : fallback;

    private static int GetInt(JsonElement obj, string prop, int fallback) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v)
            ? v
            : fallback;

    private static double GetDouble(JsonElement obj, string prop, double fallback) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double v)
            ? v
            : fallback;

    private static bool GetBool(JsonElement obj, string prop, bool fallback) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? el.GetBoolean()
            : fallback;
}

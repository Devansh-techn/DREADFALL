#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Complete-game system tests (edit mode, every save on an InMemorySaveFileSystem; nothing on disk is read or written except
/// the report). Covers: schema 2 compatibility, items and loot, banking and loss of equipment, shards, idempotent settlement,
/// Lost Cache, equipment / attributes / Crystal upgrades, derived stats, the designed-level generator for all six realms,
/// the v2 extraction rule, realm unlocks and New Game archiving.
/// Menu: AI Quest Generator > Run Complete-Game System Tests. Report: TestResults/final-system-tests.txt
/// </summary>
public static class RogueliteFinalSystemTests
{
    private const string Root = "mem/FinalTests";
    private class Fail : Exception { public Fail(string m) : base(m) { } }
    private static void Check(bool c, string m) { if (!c) throw new Fail(m); }

    private class Env
    {
        public InMemorySaveFileSystem fs = new InMemorySaveFileSystem();
        public RogueliteSaveStore store;
        public RogueliteSession session;
        public List<string> notes = new List<string>();
        public Env() { Restart(); }
        public void Restart()
        {
            store = new RogueliteSaveStore(fs, Root);
            session = new RogueliteSession(store, t => notes.Add(t));
            session.Startup();
        }
    }

    private static string NewRunId() { return Guid.NewGuid().ToString("N"); }

    private static RunStateData StartV2(Env e, string biome = "LostKingdom", int seed = 12345)
    {
        Check(e.session.StartNewRun(biome, RogueliteLevelGen.DefaultRooms, seed, NewRunId(), 2), "v2 run did not start");
        return e.session.ActiveRun;
    }

    // ------------------------------------------------------------------ tests
    private static readonly List<KeyValuePair<string, Action>> Tests = new List<KeyValuePair<string, Action>>
    {
        T("F01 schema-1 profile loads with schema-2 defaults and is re-saved as schema 2", () =>
        {
            var e = new Env();
            var old = new PlayerProfileData { totalXp = 450, bankedGold = 77, ancientShards = 2 };
            string json = JsonUtility.ToJson(old);
            byte[] bytes = SaveCodec.Encode(SaveCodec.KindProfile, json);
            string env = System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(bytes), "\"schemaVersion\"\\s*:\\s*2", "\"schemaVersion\": 1");
            Check(System.Text.RegularExpressions.Regex.IsMatch(env, "\"schemaVersion\"\\s*:\\s*1"), "could not build a schema-1 envelope");
            e.fs.WriteAllBytesDurable(e.store.ProfilePath, Encoding.UTF8.GetBytes(env));
            e.Restart();
            Check(!e.session.ProfileFault, "schema-1 profile was not usable");
            var p = e.session.Profile;
            Check(p.totalXp == 450 && p.bankedGold == 77 && p.ancientShards == 2, "values changed while loading");
            Check(p.stash != null && p.stash.Count == 0 && p.upgrades != null && p.equippedWeapon == "", "schema-2 defaults missing");
            StartV2(e);
            Check(e.session.GrantReward("E:1:0", 10, 5) == RewardOutcome.Granted, "grant failed");
            var dec = SaveCodec.Decode(e.fs.ReadAllBytes(e.store.ProfilePath), SaveCodec.KindProfile);
            Check(dec.schemaVersion == 2, "profile was not re-saved as schema 2 (" + dec.schemaVersion + ")");
        }),
        T("F02 shards are permanent on grant, item loot is unbanked until extraction", () =>
        {
            var e = new Env();
            RunStateData r = StartV2(e);
            string code = RogueliteItems.EncodeCode("greataxe", 3, 6);
            Check(e.session.GrantReward("C:2:0", 40, 10, 0, code) == RewardOutcome.Granted, "chest grant failed");
            Check(e.session.GrantReward("E:3:0", 20, 30, 2, "") == RewardOutcome.Granted, "elite grant failed");
            Check(e.session.Profile.ancientShards == 2, "shards not credited immediately");
            Check(e.session.Profile.stash.Count == 0, "item banked before extraction");
            Check(r.itemsFound == 1 && r.temporaryGold == 60 && r.shardsEarned == 2, "run view wrong: items " + r.itemsFound + " gold " + r.temporaryGold);
            Check(e.session.GrantReward("C:2:0", 40, 10, 0, code) == RewardOutcome.Duplicate, "replayed chest was not a duplicate");
            e.Restart();
            Check(e.session.InRun && e.session.Profile.ancientShards == 2 && e.session.ActiveRun.itemsFound == 1, "state not restored after restart");
        }),
        T("F03 extraction banks gold and items exactly once, records the boss and unlocks the next realm", () =>
        {
            var e = new Env();
            RunStateData r = StartV2(e);
            string runId = r.runId;
            e.session.GrantReward("C:2:0", 40, 10, 0, RogueliteItems.EncodeCode("spear", 2, 5));
            for (int i = 0; i < 3; i++) e.session.GrantReward("O:" + (i + 1) + ":0", 30, 40, 1, "");
            e.session.GrantReward("B:7:0", 160, 220, 3, RogueliteItems.EncodeCode("warhammer", 4, 7));
            e.session.ReachRoom(r.roomsTotal - 1);
            Check(e.session.ActiveRun.extractionUnlocked, "extraction did not unlock with all conditions met");
            int goldBefore = e.session.Profile.bankedGold;
            Check(e.session.Extract() == SettleResult.Settled, "extraction failed");
            var p = e.session.Profile;
            Check(p.bankedGold == goldBefore + 40 + 90 + 160, "banked gold wrong: " + p.bankedGold);
            Check(p.stash.Count == 2, "items not banked: " + p.stash.Count);
            Check(RogueliteItems.FindItem(p, RogueliteSettlement.LootUid(runId, "B:7:0")) != null, "boss item uid not stable");
            Check(p.bossesDefeated.Contains("LostKingdom"), "boss not recorded");
            Check(p.unlockedWorlds.Contains("InfernalArena"), "next realm not unlocked");
            Check(e.session.LastSummary != null && e.session.LastSummary.extracted && e.session.LastSummary.itemsBanked == 2 && e.session.LastSummary.realmUnlocked == "InfernalArena", "summary wrong");
            // Idempotency: no second payout through any path.
            Check(e.session.Extract() == SettleResult.NotInRun, "second extraction did something");
            e.Restart();
            Check(!e.session.InRun && e.session.Profile.bankedGold == goldBefore + 290 && e.session.Profile.stash.Count == 2, "restart changed the settled result");
        }),
        T("F04 death loses unbanked gold and items, keeps XP and shards, creates a 25% Lost Cache once", () =>
        {
            var e = new Env();
            StartV2(e);
            e.session.GrantReward("C:1:0", 100, 10, 0, RogueliteItems.EncodeCode("plate", 1, 3));
            e.session.GrantReward("E:2:0", 20, 30, 1, "");
            int xp = e.session.Profile.totalXp;
            Check(e.session.Die() == SettleResult.Settled, "death not settled");
            var p = e.session.Profile;
            Check(p.bankedGold == 0 && p.stash.Count == 0, "unbanked loot survived death");
            Check(p.totalXp == xp && p.ancientShards == 1, "XP or shards lost on death");
            Check(p.lostCache.present && p.lostCache.gold == 30, "Lost Cache should hold 25% of 120 = 30, holds " + p.lostCache.gold);
            Check(p.itemsLost == 1, "lost item not recorded");
            // Second death with a cache waiting: the existing cache is preserved, no new one.
            StartV2(e, "LostKingdom", 999);
            e.session.GrantReward("C:1:0", 200, 10, 0, "");
            Check(e.session.Die() == SettleResult.Settled, "second death not settled");
            Check(e.session.Profile.lostCache.gold == 30, "existing Lost Cache was replaced");
            Check(e.session.LastSummary.cacheForfeited == 50, "forfeited cache gold not reported");
        }),
        T("F05 Lost Cache recovery pays once", () =>
        {
            var e = new Env();
            StartV2(e);
            e.session.GrantReward("C:1:0", 80, 10);
            e.session.Die();
            Check(e.session.RecoverLostCache(), "recovery failed");
            Check(e.session.Profile.bankedGold == 20 && !e.session.Profile.lostCache.present, "recovery amount wrong");
            Check(!e.session.RecoverLostCache(), "cache recovered twice");
            Check(e.session.Profile.bankedGold == 20, "second recovery paid");
        }),
        T("F06 a failed disk write grants nothing and changes nothing (items, shards, equipment)", () =>
        {
            var e = new Env();
            StartV2(e);
            var before = JsonUtility.ToJson(e.session.Profile);
            e.fs.FailEveryOp = true;
            Check(e.session.GrantReward("C:1:0", 50, 10, 2, RogueliteItems.EncodeCode("daggers", 1, 2)) == RewardOutcome.Failed, "grant reported success on a failed write");
            Check(JsonUtility.ToJson(e.session.Profile) == before, "profile changed after a failed write");
            e.fs.FailEveryOp = false;
            Check(e.session.GrantReward("C:1:0", 50, 10, 2, RogueliteItems.EncodeCode("daggers", 1, 2)) == RewardOutcome.Granted, "retry after recovery failed");
        }),
        T("F07 equipment: equip, unequip, salvage; refused during an expedition; validated", () =>
        {
            var e = new Env();
            RunStateData r = StartV2(e);
            e.session.GrantReward("C:1:0", 10, 10, 0, RogueliteItems.EncodeCode("greataxe", 2, 4));
            e.session.GrantReward("C:2:0", 10, 10, 0, RogueliteItems.EncodeCode("chain", 1, 4));
            for (int i = 0; i < 3; i++) e.session.GrantReward("O:" + (i + 1) + ":0", 1, 1, 0, "");
            e.session.GrantReward("B:7:0", 1, 1, 0, "");
            e.session.ReachRoom(r.roomsTotal - 1);
            string axe = RogueliteSettlement.LootUid(r.runId, "C:1:0"), chain = RogueliteSettlement.LootUid(r.runId, "C:2:0");
            Check(!e.session.EquipItem(axe), "equip allowed during an expedition");
            e.session.Extract();
            Check(e.session.EquipItem(axe) && e.session.Profile.equippedWeapon == axe, "equip weapon failed");
            Check(e.session.EquipItem(chain) && e.session.Profile.equippedArmor == chain, "equip armour failed");
            Check(!e.session.EquipItem("nope"), "equipped a missing item");
            PlayerStats st = RogueliteItems.ComputeStats(e.session.Profile);
            Check(st.weaponBaseId == "greataxe" && st.damageReduction > 0f && st.maxHealth > 100, "stats ignore equipment");
            Check(e.session.UnequipSlot(ItemSlot.Weapon) && e.session.Profile.equippedWeapon == "", "unequip failed");
            int gold = e.session.Profile.bankedGold;
            Check(e.session.SalvageItem(chain), "salvage failed");
            Check(e.session.Profile.equippedArmor == "" && e.session.Profile.stash.Count == 1 && e.session.Profile.bankedGold > gold, "salvage did not remove/unequip/pay");
            var bad = RogueliteSettlement.Clone(e.session.Profile);
            bad.equippedTrinket = axe; string reason;
            Check(!SaveValidator.ValidateProfile(bad, out reason), "validator accepted a weapon in the trinket slot");
            bad = RogueliteSettlement.Clone(e.session.Profile);
            bad.stash.Add(new ItemData { uid = bad.stash[0].uid, baseId = "spear", rarity = 0, level = 1 });
            Check(!SaveValidator.ValidateProfile(bad, out reason), "validator accepted a duplicate item uid");
        }),
        T("F08 attributes: one point per level, capped, refused without points", () =>
        {
            var e = new Env();
            Check(!e.session.SpendAttributePoint("might"), "spent a point at level 1");
            StartV2(e);
            e.session.GrantReward("E:1:0", 0, 300);   // 300 XP: level 3 (100 + 200)
            e.session.Die();
            Check(e.session.Profile.level == 3, "expected level 3, got " + e.session.Profile.level);
            Check(RogueliteItems.AttributePointsAvailable(e.session.Profile) == 2, "expected 2 points");
            Check(e.session.SpendAttributePoint("vitality") && e.session.SpendAttributePoint("might"), "spending failed");
            Check(!e.session.SpendAttributePoint("agility"), "spent more points than earned");
            PlayerStats st = RogueliteItems.ComputeStats(e.session.Profile);
            Check(st.maxHealth == 110 && Mathf.Abs(st.damage - 35f * 1.05f) < .01f, "attribute effects wrong: hp " + st.maxHealth + " dmg " + st.damage);
        }),
        T("F09 Crystal upgrades cost gold and shards, rank up, stop at max and refuse without funds", () =>
        {
            var e = new Env();
            Check(!e.session.BuyUpgrade("flask"), "bought without funds");
            var rich = RogueliteSettlement.Clone(e.session.Profile);
            rich.bankedGold = 10000; rich.ancientShards = 100;
            e.store.CommitProfile(rich);
            e.Restart();
            for (int i = 0; i < 3; i++) Check(e.session.BuyUpgrade("flask"), "flask rank " + (i + 1) + " failed");
            Check(!e.session.BuyUpgrade("flask"), "bought past max rank");
            Check(RogueliteItems.GetUpgradeRank(e.session.Profile, "flask") == 3, "rank not 3");
            Check(e.session.Profile.bankedGold == 10000 - 60 - 120 - 180 && e.session.Profile.ancientShards == 100 - 1 - 2 - 3, "costs wrong");
            Check(RogueliteItems.ComputeStats(e.session.Profile).flasks == 4, "flask count not derived");
        }),
        T("F10 starter weapon keeps the P1 combat numbers; weapons differ in speed, damage and reach", () =>
        {
            PlayerStats st = RogueliteItems.ComputeStats(new PlayerProfileData());
            Check(Mathf.Approximately(st.damage, 35f) && Mathf.Approximately(st.swingTime, .45f) && Mathf.Approximately(st.range, 2.4f), "starter numbers changed");
            Check(st.maxHealth == 100, "base health changed");
            ItemBase d = RogueliteItems.Bases["daggers"], h = RogueliteItems.Bases["warhammer"], s = RogueliteItems.Bases["spear"];
            Check(d.swingTime < st.swingTime && h.swingTime > st.swingTime && h.damage > st.damage && s.range > st.range, "weapon archetypes are not distinct");
        }),
        T("F11 loot rolls are deterministic and valid; guardians always drop Rare or better", () =>
        {
            for (int seed = 1; seed < 300; seed++)
            {
                string a = RogueliteItems.RollLootCode(seed, "C:3:0", 2, 3, false), b = RogueliteItems.RollLootCode(seed, "C:3:0", 2, 3, false);
                Check(a == b, "loot not deterministic for seed " + seed);
                string bb; int r, l;
                if (a.Length > 0) Check(RogueliteItems.TryDecodeCode(a, out bb, out r, out l), "invalid code " + a);
                string boss = RogueliteItems.RollLootCode(seed, "B:7:0", 3, 7, true);
                Check(RogueliteItems.TryDecodeCode(boss, out bb, out r, out l) && r >= 2, "boss loot below Rare: " + boss);
            }
        }),
        T("F12 designed levels: deterministic, unique ids, 3 objectives, 1 guardian, vault and hazards, all six realms x 60 seeds", () =>
        {
            foreach (string biome in RogueliteSettlement.RealmOrder)
                for (int seed = -30; seed < 30; seed++)
                {
                    LevelPlan p1 = RogueliteLevelGen.Plan(seed * 7919, biome, RogueliteLevelGen.DefaultRooms);
                    LevelPlan p2 = RogueliteLevelGen.Plan(seed * 7919, biome, RogueliteLevelGen.DefaultRooms);
                    List<string> a = p1.RewardIds(), b = p2.RewardIds();
                    Check(string.Join(",", a.ToArray()) == string.Join(",", b.ToArray()), biome + " plan not deterministic");
                    Check(new HashSet<string>(a).Count == a.Count, biome + " duplicate reward ids");
                    foreach (string id in a) Check(RogueliteSettlement.IsValidEventId(id), "invalid id " + id);
                    int objectives = 0, bosses = 0, vaults = 0, hazards = 0, enemies = 0;
                    foreach (RoomPlan r in p1.rooms)
                    {
                        objectives += r.objectives.Count; if (r.boss != null) bosses++; if (r.template == RoomTemplate.Vault) vaults++; hazards += r.hazards.Count; enemies += r.enemies.Count;
                        float z = r.index * RogueliteWorldBuilder.RoomSize;
                        foreach (EnemyPlan e in r.enemies) Check(Mathf.Abs(e.pos.x) <= 6.3f && Mathf.Abs(e.pos.z - z) <= 6.3f, biome + " enemy outside its room");
                        foreach (HazardPlan h in r.hazards) Check(h.kind == RogueliteLevelGen.BiomeHazard(biome, false) || h.kind == RogueliteLevelGen.BiomeHazard(biome, true) || h.kind == HazardKind.SpikeTrap, biome + " foreign hazard " + h.kind);
                    }
                    Check(objectives == RogueliteLevelGen.ObjectivesPerRun, biome + " objectives " + objectives);
                    Check(bosses == 1 && p1.rooms[p1.roomsTotal - 1].boss != null, biome + " guardian missing");
                    Check(vaults >= 1 && hazards >= 2 && enemies >= 8, biome + " missing vault/hazards/enemies (" + vaults + "/" + hazards + "/" + enemies + ")");
                    Check(p1.rooms[0].enemies.Count == 0, biome + " enemies at the spawn");
                }
            // Realms really differ: encounter mix and hazards.
            var mix = new HashSet<string>();
            foreach (string biome in RogueliteSettlement.RealmOrder) mix.Add(RogueliteLevelGen.BiomeHazard(biome, false) + "/" + RogueliteLevelGen.BossName(biome));
            Check(mix.Count == 6, "realms share hazard/guardian identity");
        }),
        T("F13 v2 extraction needs final chamber + guardian + all objectives; legacy runs keep the P1 rule", () =>
        {
            var e = new Env();
            RunStateData r = StartV2(e);
            e.session.ReachRoom(r.roomsTotal - 1);
            Check(!r.extractionUnlocked, "unlocked by reaching the final room alone");
            Check(e.session.Extract() == SettleResult.Locked, "extraction allowed while locked");
            e.session.GrantReward("B:7:0", 1, 1, 1, "");
            Check(!e.session.ActiveRun.extractionUnlocked, "unlocked without objectives");
            for (int i = 0; i < 2; i++) e.session.GrantReward("O:" + (i + 1) + ":0", 1, 1, 0, "");
            Check(!e.session.ActiveRun.extractionUnlocked, "unlocked with 2/3 objectives");
            e.session.GrantReward("O:5:0", 1, 1, 0, "");
            Check(e.session.ActiveRun.extractionUnlocked, "not unlocked with everything done");
            // Legacy
            var l = new Env();
            Check(l.session.StartNewRun("LostKingdom", 7, 5, NewRunId()), "legacy start");
            Check(l.session.ActiveRun.generatorVersion == 0, "legacy run flagged as v2");
            l.session.ReachRoom(6);
            Check(l.session.ActiveRun.extractionUnlocked, "legacy rule changed");
        }),
        T("F14 New Game archives (moves) the save; the old files survive and a fresh profile starts", () =>
        {
            var e = new Env();
            StartV2(e);
            e.session.GrantReward("E:1:0", 10, 150);
            e.session.Die();
            byte[] oldProfile = e.fs.ReadAllBytes(e.store.ProfilePath);
            string dir;
            Check(RogueliteSaveArchive.ArchiveForNewGame(e.store, new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), out dir), "archive failed");
            Check(!e.fs.FileExists(e.store.ProfilePath), "profile still in place");
            byte[] moved = e.fs.ReadAllBytes(Path.Combine(dir, "profile.json"));
            Check(Convert.ToBase64String(moved) == Convert.ToBase64String(oldProfile), "archived profile differs");
            e.Restart();
            Check(!e.session.ProfileFault && e.session.Profile.totalXp == 0 && e.session.Profile.lostCache.present == false, "fresh profile did not start");
        }),
        T("F15 health and stats: run starts at derived max health; flasks are run progress only", () =>
        {
            var e = new Env();
            var p = RogueliteSettlement.Clone(e.session.Profile);
            p.totalXp = 100; p.RefreshDerived(); p.vitality = 1;
            e.store.CommitProfile(p); e.Restart();
            RunStateData r = StartV2(e);
            Check(r.currentHealth == 110, "run did not start at derived max health: " + r.currentHealth);
            int gold = e.session.Profile.bankedGold;
            Check(e.session.UseFlask(1) && !e.session.UseFlask(1), "flask limit not enforced");
            Check(e.session.Profile.bankedGold == gold, "flask touched the economy");
            e.Restart();
            Check(e.session.ActiveRun.flasksUsed == 1, "flask use not checkpointed");
        }),
        T("F16 enemy and reward scaling: guardian > brute > grunt; deeper realms pay more", () =>
        {
            int hb, db, gb, xb, sb, hg, dg, gg, xg, sg, hboss, dboss, gboss, xboss, sboss; float spb, spg, spboss;
            RogueliteLevelGen.EnemyStats(EnemyArchetype.Brute, false, 0, 3, out hb, out db, out spb, out gb, out xb, out sb);
            RogueliteLevelGen.EnemyStats(EnemyArchetype.Grunt, false, 0, 3, out hg, out dg, out spg, out gg, out xg, out sg);
            RogueliteLevelGen.EnemyStats(EnemyArchetype.Boss, false, 0, 7, out hboss, out dboss, out spboss, out gboss, out xboss, out sboss);
            Check(hboss > hb && hb > hg && sboss >= 3, "health ordering wrong");
            int h5, d5, g5, x5, s5; float sp5;
            RogueliteLevelGen.EnemyStats(EnemyArchetype.Grunt, false, 5, 3, out h5, out d5, out sp5, out g5, out x5, out s5);
            Check(h5 > hg && g5 > gg && x5 > xg, "later realms do not scale");
        }),
    };

    private static KeyValuePair<string, Action> T(string name, Action a) { return new KeyValuePair<string, Action>(name, a); }

    [MenuItem("AI Quest Generator/Run Complete-Game System Tests", false, 31)]
    public static void RunFromMenu()
    {
        if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Complete-game system tests", "Stop Play mode first.", "OK"); return; }
        int pass, fail;
        string path = Run(out pass, out fail);
        EditorUtility.DisplayDialog("Complete-game system tests", pass + " passed, " + fail + " failed.\n\nReport written to:\n" + path, "OK");
    }

    public static string Run(out int pass, out int fail)
    {
        pass = 0; fail = 0;
        var sb = new StringBuilder();
        foreach (var t in Tests)
        {
            try { t.Value(); pass++; sb.AppendLine("PASS  " + t.Key); Debug.Log("[Final tests] PASS " + t.Key); }
            catch (Exception ex) { fail++; sb.AppendLine("FAIL  " + t.Key + "  ::  " + ex.GetType().Name + ": " + ex.Message); Debug.LogError("[Final tests] FAIL " + t.Key + " :: " + ex.Message); }
        }
        string header = "AI Quest Generator - complete-game system tests (edit mode, in-memory saves)\nUnity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                        + "\nPassed: " + pass + "   Failed: " + fail + "   Total: " + Tests.Count + "\n\n";
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "final-system-tests.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, header + sb);
        Debug.Log("[Final tests] " + pass + " passed, " + fail + " failed. Report: " + path);
        return path;
    }
}
#endif

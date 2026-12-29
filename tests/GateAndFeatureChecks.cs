using LuckyStar;
using System.Numerics;
using System.Text.Json;

internal static class GateAndFeatureChecks
{
    private static readonly BRankMark First = new(6002, 6851, "剑豪 刑具");
    private static readonly BRankMark Second = new(6003, 6852, "姑获鸟");
    private static readonly BRankMap Ruby = new(613, "红玉海", [First, Second], [new(160, 0), new(220, 0)]);

    public static int Run()
    {
        var count = 0;
        void Check(string name, Action test)
        {
            test();
            count++;
            Console.WriteLine("PASS feature/gate: " + name);
        }
        static void Assert(bool value, string message = "feature/gate assertion failed")
        {
            if (!value) throw new Exception(message);
        }

        Check("Navex build progress and termination diagnostics flow through NavigationRouter", () =>
        {
            var navex = new FakeNavProvider(NavigationBackend.Navex)
            {
                IsLoaded = true,
                IsReady = false,
                BuildProgress = 0.634f,
                LastTerminationReason = "检测到手动操作中断了 Navex 寻路",
                LosResult = true
            };
            var vnav = new FakeNavProvider(NavigationBackend.Vnavmesh) { IsLoaded = true, IsReady = true };
            var router = new NavigationRouter(navex, vnav);

            var status = router.GetStatus();
            Assert(status.Summary == "Navex · 网格加载 63%", status.Summary);
            Assert(status.LastTerminationReason == "检测到手动操作中断了 Navex 寻路");
            Assert(router.HasGroundLineOfSight(Vector3.Zero, new Vector3(1, 0, 0)) == true);
        });

        Check("CombatPositioning prefers ground LOS-clear sidestep point over blocked candidate", () =>
        {
            var host = new LosFarmHost
            {
                // Reject positive Z sidestep via LOS (from=candidate, to=enemy), accept negative Z sidestep.
                LosPredicate = (from, _) => from.Z < 0
            };
            var positioning = new CombatPositioning(host);
            var mob = new FarmMob(1, 5750, new Vector3(3, 0, 0), 100, 100);
            Assert(positioning.Tick(host.Context, mob, 3f, 0, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(positioning.Tick(host.Context, mob, 3f, 350, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(host.Moves.Count == 1 && host.Moves[0].Z < 0, $"expected LOS-clear Z<0, got {(host.Moves.Count > 0 ? host.Moves[0].ToString() : "none")}");

            // When LOS reports false for all candidates, fallback still picks a projected point.
            var fallbackHost = new LosFarmHost { LosPredicate = (_, _) => false };
            var fallbackPos = new CombatPositioning(fallbackHost);
            Assert(fallbackPos.Tick(fallbackHost.Context, mob, 3f, 0, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(fallbackPos.Tick(fallbackHost.Context, mob, 3f, 350, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(fallbackHost.Moves.Count == 1 && Math.Abs(fallbackHost.Moves[0].Z) >= 1f);
        });

        Check("BRankPatrol supports independent per-mark goals and restores kills after recovery", () =>
        {
            var host = new BRankHost();
            var patrol = new BRankPatrol(host);
            var goals = new Dictionary<uint, int> { [First.NameId] = 1, [Second.NameId] = 3 };
            Assert(patrol.Start(Ruby, goals));
            Assert(patrol.GoalFor(First.NameId) == 1 && patrol.GoalFor(Second.NameId) == 3);

            // Kill First once -> should complete First and immediately switch to Second.
            host.Seen = [Sighting(First, 1), Sighting(Second, 2)];
            patrol.Tick(0);
            host.Seen = [Sighting(First, 1, hp: 0), Sighting(Second, 2)];
            patrol.Tick(100);
            Assert(patrol.Running && patrol.Kills.GetValueOrDefault(First.NameId) == 1);
            Assert(host.Actions.Contains("focus:2"));

            // Simulate death recovery restoring First=1, Second=2; only 1 more Second kill needed.
            var resumed = new BRankPatrol(host);
            var restored = new Dictionary<uint, int> { [First.NameId] = 1, [Second.NameId] = 2 };
            Assert(resumed.Start(Ruby, goals, restored));
            Assert(resumed.Kills[First.NameId] == 1 && resumed.Kills[Second.NameId] == 2);

            host.Actions.Clear();
            host.Seen = [Sighting(First, 3), Sighting(Second, 4)];
            resumed.Tick(0);
            Assert(!host.Actions.Contains("focus:3") && host.Actions.Contains("focus:4"));
            host.Seen = [Sighting(First, 3), Sighting(Second, 4, hp: 0)];
            resumed.Tick(100);
            Assert(!resumed.Running && resumed.Kills[Second.NameId] == 3);
        });

        Check("FarmGateSpecs aligns 1:1 with all 7 FarmProfiles S-rank targets", () =>
        {
            Assert(FarmGateSpecs.All.Length == FarmProfiles.SRankNameIds.Length);
            for (var i = 0; i < FarmGateSpecs.All.Length; i++)
            {
                var spec = FarmGateSpecs.All[i];
                Assert(spec.FarmIndex == i);
                Assert(spec.NameId == FarmProfiles.SRankNameIds[i]);
                Assert(spec.TerritoryId == FarmProfiles.Territories[i]);
            }
            // Minhocao has distinct 57h/6h normal and 34.2h/4.8h maint windows.
            var minhocao = FarmGateSpecs.ByNameId[2961];
            Assert(Math.Abs(minhocao.CooldownHours - 57) < 0.01 && Math.Abs(minhocao.WindowHours - 6) < 0.01);
            Assert(Math.Abs(minhocao.MaintCooldownHours - 34.2) < 0.01 && Math.Abs(minhocao.MaintWindowHours - 4.8) < 0.01);
            Assert(FarmGateSpecs.DefaultCnWorlds.Length == 28 && FarmGateSpecs.DefaultCnWorlds.Select(w => w.Name).Distinct().Count() == 28);
        });

        Check("FarmGateParser.ParseNest filters strictly to the 7 farmable S-ranks and preserves multi-instance windows", () =>
        {
            const string json = """
            {
              "region": "cn",
              "rank": "S",
              "now": "2026-12-20T00:00:00Z",
              "worlds": [
                { "id": 1169, "name": "延夏", "label": "YanXia", "dc": "莫古力" },
                { "id": 1175, "name": "晨曦王座", "label": "ChenXiWangZuo", "dc": "陆行鸟" }
              ],
              "results": [
                {
                  "id": 99999,
                  "name": "无关S怪",
                  "names": { "en": "UnrelatedMob" },
                  "worlds": []
                },
                {
                  "id": 5984,
                  "name": "巨大鳐",
                  "names": { "en": "Okina" },
                  "worlds": [
                    {
                      "world": { "id": 1169, "name": "延夏", "label": "YanXia", "dc": "莫古力" },
                      "instance_count": 2,
                      "timers": [
                        {
                          "instance": 2,
                          "anchor": "reboot",
                          "anchor_at": "2026-12-17T00:00:00Z",
                          "last_killed_at": null,
                          "window_start": "2026-12-19T02:24:00Z",
                          "window_end": "2026-12-20T07:12:00Z"
                        },
                        {
                          "instance": 1,
                          "anchor": "kill",
                          "anchor_at": "2026-12-16T00:00:00Z",
                          "last_killed_at": "2026-12-16T00:00:00Z",
                          "window_start": "2026-12-19T12:00:00Z",
                          "window_end": "2026-12-21T12:00:00Z"
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            var nowUnix = DateTimeOffset.Parse("2026-12-20T00:00:00Z").ToUnixTimeSeconds();
            var parsed = FarmGateParser.ParseNest(doc.RootElement, nowUnix);

            Assert(parsed.Source == "雀巢公开源（备用）");
            Assert(parsed.Worlds.Count == 2);
            Assert(parsed.Mobs.Count == 1 && parsed.Mobs.ContainsKey(5984));
            var entry = parsed.Mobs[5984]["延夏"];
            Assert(entry.InstanceCount == 2 && entry.Timers.Count == 2);
            Assert(entry.Timers[0].Instance == 1 && entry.Timers[1].Instance == 2);

            var eval1 = FarmGateEvaluator.Evaluate(entry.Timers[0], nowUnix);
            Assert(eval1.Status == FarmGateStatus.Open && !eval1.IsReboot);
            Assert(Math.Abs(eval1.Percent - 25.0) < 0.2, $"expected ~25%, got {eval1.Percent}");

            var eval2 = FarmGateEvaluator.Evaluate(entry.Timers[1], nowUnix);
            Assert(eval2.Status == FarmGateStatus.Open && eval2.IsReboot);
        });

        Check("FarmGateParser.ParseBear computes normal/maint windows and preserves other cached worlds", () =>
        {
            var existing = new FarmGateCacheData
            {
                Worlds = [new FarmGateWorldInfo { Name = "延夏", Dc = "莫古力" }],
                Mobs = new Dictionary<uint, Dictionary<string, FarmGateMobWorldEntry>>
                {
                    [5984] = new() { ["延夏"] = new FarmGateMobWorldEntry { WorldName = "延夏", InstanceCount = 1 } }
                }
            };
            var deathTs = 1700000000L;
            var json = $$"""
            {
              "timers": [
                { "huntName": "Minhocao", "worldName": "银泪湖", "lastDeathTime": {{deathTs - 500}}.0, "isMaint": false },
                { "huntName": "Minhocao", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}.5, "isMaint": false },
                { "huntName": "Okina", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}, "isMaint": false },
                { "huntName": "Okina", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}, "isMaint": true },
                { "huntName": "NonFarmableMob", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}, "isMaint": false }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            var parsed = FarmGateParser.ParseBear(doc.RootElement, "银泪湖", deathTs + 100, existing);

            Assert(parsed.Source == "熊站公开源");
            // NonFarmableMob ignored; existing 延夏 preserved; newer Minhocao & isMaint Okina win.
            Assert(parsed.Mobs.Count == 2 && parsed.Mobs[5984].ContainsKey("延夏"));
            var minho = parsed.Mobs[2961]["银泪湖"].Timers.Single();
            Assert(minho.WindowStartUnix == deathTs + 57 * 3600);
            Assert(minho.WindowEndUnix == deathTs + (57 + 6) * 3600);

            var okina = parsed.Mobs[5984]["银泪湖"].Timers.Single();
            Assert(okina.Anchor == "reboot");
            Assert(okina.WindowStartUnix == deathTs + (long)Math.Round(50.4 * 3600));
            Assert(okina.WindowEndUnix == okina.WindowStartUnix + (long)Math.Round(28.8 * 3600));
        });

        Check("FarmGateEvaluator handles Cooldown, Open, OpenFull and Unknown states accurately", () =>
        {
            var rec = new FarmGateTimerRecord { Instance = 1, Anchor = "kill", WindowStartUnix = 1000, WindowEndUnix = 2000 };
            var unknown = FarmGateEvaluator.Evaluate(null, 1500);
            Assert(unknown.Status == FarmGateStatus.Unknown);

            var cd = FarmGateEvaluator.Evaluate(rec, 800);
            Assert(cd.Status == FarmGateStatus.Cooldown && cd.RemainingSeconds == 200);

            var open = FarmGateEvaluator.Evaluate(rec, 1500);
            Assert(open.Status == FarmGateStatus.Open && Math.Abs(open.Percent - 50.0) < 0.01 && open.RemainingSeconds == 500);

            var full = FarmGateEvaluator.Evaluate(rec, 9999);
            Assert(full.Status == FarmGateStatus.OpenFull && Math.Abs(full.Percent - 100.0) < 0.01 && full.RemainingSeconds == 0);
        });

        Check("FarmGateParser.ExtractBearCsrfToken handles both attribute orderings", () =>
        {
            Assert(FarmGateParser.ExtractBearCsrfToken("<input type='hidden' name='csrfmiddlewaretoken' value='abc123'>") == "abc123");
            Assert(FarmGateParser.ExtractBearCsrfToken("<input value=\"xyz789\" type=\"hidden\" name=\"csrfmiddlewaretoken\">") == "xyz789");
            Assert(FarmGateParser.ExtractBearCsrfToken("<html>no token</html>") == null);
        });

        Check("FarmGatePolicy enforces 5-minute manual cooldown, 25-minute cache TTL and Retry-After backoff", () =>
        {
            var policy = new FarmGatePolicy();
            Assert(FarmGatePolicy.MinCooldownSeconds == 300 && FarmGatePolicy.MinCooldownMinutes == 5);
            Assert(FarmGatePolicy.CacheTtlSeconds == 1500 && FarmGatePolicy.CacheTtlMinutes == 25);
            Assert(policy.CanRefresh(1000, out var wait) && wait == 0);
            Assert(!policy.IsCacheFresh(1000, out _));

            // Seeding from cache sets 25-minute cache freshness without blocking manual check.
            policy.SeedFromCache(900);
            Assert(policy.CanRefresh(1000, out _));
            Assert(policy.IsCacheFresh(1000, out var cacheRemain) && cacheRemain == 1400);
            Assert(!policy.IsCacheFresh(2400, out _));

            policy.RecordSuccess(2400);
            Assert(!policy.CanRefresh(2699, out wait) && wait == 1);
            Assert(policy.CanRefresh(2700, out _));
            Assert(policy.IsCacheFresh(2700, out cacheRemain) && cacheRemain == 1200);
            Assert(policy.IsCacheFresh(3899, out cacheRemain) && cacheRemain == 1);
            Assert(!policy.IsCacheFresh(3900, out _));

            policy.RecordFailure(3900, retryAfterSeconds: 60);
            Assert(!policy.CanRefresh(4199, out wait) && wait == 1); // clamped to min 300s

            policy.RecordFailure(4500, retryAfterSeconds: 99999);
            Assert(!policy.CanRefresh(8099, out wait) && wait == 1); // clamped to max 3600s

            // Validate User-Agent format accepted by HttpClient headers parser.
            using var client = new System.Net.Http.HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LuckyStarMOGAI/0.0.0.22 (+https://github.com/Laficia/LuckyStarMOGAI)");
            Assert(client.DefaultRequestHeaders.UserAgent.ToString().Contains("LuckyStarMOGAI/0.0.0.22", StringComparison.Ordinal));
            Assert(client.DefaultRequestHeaders.UserAgent.ToString().Contains("https://github.com/Laficia/LuckyStarMOGAI", StringComparison.Ordinal));
        });

        Check("VersionGateRules extracts feed version and enforces outdated blocking accurately", () =>
        {
            const string feed = """
            [
              { "InternalName": "RankA helper", "AssemblyVersion": "9.9.9.9" },
              { "InternalName": "LuckyStarMOGAI", "AssemblyVersion": "0.0.0.23" }
            ]
            """;
            using var doc = JsonDocument.Parse(feed);
            var raw = VersionGateRules.ExtractPluginVersion(doc.RootElement);
            Assert(raw == "0.0.0.23", $"expected 0.0.0.23, got {raw}");
            Assert(VersionGateRules.TryParseVersion(raw, out var latest));
            Assert(VersionGateRules.TryParseVersion("0.0.0.22", out var current));
            Assert(VersionGateRules.TryParseVersion("v0.0.0.23", out var sameWithPrefix));
            Assert(latest == sameWithPrefix);

            var outdated = VersionGateRules.Evaluate(current, latest, 1234);
            Assert(outdated.IsOutdated && outdated.State == VersionGateState.Outdated);

            var upToDate = VersionGateRules.Evaluate(latest, latest, 1234);
            Assert(!upToDate.IsOutdated && upToDate.State == VersionGateState.UpToDate);

            var unknown = VersionGateRules.Evaluate(current, null, 0, "network down");
            Assert(!unknown.IsOutdated && unknown.State == VersionGateState.Unknown);
        });

        Check("SonarRequirementRules matches known Sonar plugin names strictly when loaded", () =>
        {
            Assert(SonarRequirementRules.MatchesSonarPlugin("SonarPlugin"));
            Assert(SonarRequirementRules.MatchesSonarPlugin("SonarPlugin-preview"));
            Assert(SonarRequirementRules.MatchesSonarPlugin("sonarplugin-cn"));
            Assert(!SonarRequirementRules.MatchesSonarPlugin("MySonarHelper"));

            Assert(!SonarRequirementRules.IsSonarLoaded([("SonarPlugin-preview", false), ("Navex", true)], out _));
            Assert(SonarRequirementRules.IsSonarLoaded([("Navex", true), ("SonarPlugin-preview", true)], out var name) && name == "SonarPlugin-preview");
        });

        Check("FarmGateQuery supports All-DC and per-DC comparison, urgency sorting and 3h-soon counts", () =>
        {
            Assert(FarmGateSpecs.WorldNamesInScope(FarmGateSpecs.AllDcScope).Length == 28);
            Assert(FarmGateSpecs.WorldNamesInScope("陆行鸟").Length == 8);
            Assert(FarmGateSpecs.WorldNamesInScope("莫古力").Length == 8);
            Assert(FarmGateSpecs.WorldNamesInScope("猫小胖").Length == 7);
            Assert(FarmGateSpecs.WorldNamesInScope("豆豆柴").Length == 5);
            Assert(FarmGateSpecs.DcShortBadge("陆行鸟") == "鸟" && FarmGateSpecs.DcShortBadge("莫古力") == "猪" &&
                   FarmGateSpecs.DcShortBadge("猫小胖") == "猫" && FarmGateSpecs.DcShortBadge("豆豆柴") == "狗");

            var now = 2_000_000L;
            var cache = new FarmGateCacheData
            {
                Mobs = new Dictionary<uint, Dictionary<string, FarmGateMobWorldEntry>>
                {
                    [5984] = new()
                    {
                        ["红茶川"] = new() { WorldName = "红茶川", Timers = [new() { Instance = 1, WindowStartUnix = now - 5000, WindowEndUnix = now - 10 }] }, // FullOpen
                        ["延夏"]   = new() { WorldName = "延夏",   Timers = [new() { Instance = 1, WindowStartUnix = now - 3000, WindowEndUnix = now + 1000 }] }, // Open 75%
                        ["红玉海"] = new() { WorldName = "红玉海", Timers = [new() { Instance = 1, WindowStartUnix = now - 1000, WindowEndUnix = now + 3000 }] }, // Open 25%
                        ["白银乡"] = new() { WorldName = "白银乡", Timers = [new() { Instance = 1, WindowStartUnix = now + 3600, WindowEndUnix = now + 9000 }] }, // Soon 3h (1h)
                        ["银泪湖"] = new() { WorldName = "银泪湖", Timers = [new() { Instance = 1, WindowStartUnix = now + 20000, WindowEndUnix = now + 40000 }] } // Cooldown (>3h)
                    }
                }
            };

            var allRows = FarmGateQuery.BuildRows(cache, FarmGateSpecs.AllDcScope, 5984, now);
            Assert(allRows.Count == 28);
            var counts = FarmGateQuery.Summarize(allRows);
            Assert(counts.FullOpen == 1 && counts.Open == 2 && counts.Soon3h == 1 && counts.Cooldown == 1 && counts.Unknown == 23);

            FarmGateQuery.Sort(allRows, FarmGateSortMode.Urgency);
            Assert(allRows[0].WorldName == "红茶川"); // FullOpen
            Assert(allRows[1].WorldName == "延夏");   // Open 75%
            Assert(allRows[2].WorldName == "红玉海"); // Open 25%
            Assert(allRows[3].WorldName == "白银乡"); // Soon 3h
            Assert(allRows[4].WorldName == "银泪湖"); // Cooldown

            var dcRows = FarmGateQuery.BuildRows(cache, "豆豆柴", 5984, now);
            Assert(dcRows.Count == 5);
            var dcCounts = FarmGateQuery.Summarize(dcRows);
            Assert(dcCounts.FullOpen == 1 && dcCounts.Cooldown == 1 && dcCounts.Unknown == 3);

            FarmGateQuery.Sort(allRows, FarmGateSortMode.Server);
            Assert(allRows[0].Dc == "陆行鸟" && allRows[8].Dc == "莫古力" && allRows[16].Dc == "猫小胖" && allRows[23].Dc == "豆豆柴");
        });

        Check("CrossWorldTravelSession handles same-world direct teleport, cross-DC logout survival and arrival teleport", () =>
        {
            // 1) Same world, different map -> immediate native teleport without dispatching world travel.
            var gw1 = new FakeTravelGateway();
            var s1 = new CrossWorldTravelSession(gw1);
            var req1 = new TravelRequest(1, "红茶川", "豆豆柴", 957, "萨维奈岛", "颇胝迦", false);
            var obs1 = new TravelObservation(true, true, false, false, false, false, false, false, false, "红茶川", 129);
            Assert(s1.Start(req1, obs1, 0, out _));
            Assert(gw1.DispatchedWorlds.Count == 0 && gw1.Teleports.SequenceEqual([957u]));
            // Transition through loading -> arrive in territory 957 -> settle 500ms -> Arrived.
            Assert(s1.Tick(obs1 with { Loading = true, Ready = false }, 5000) == TravelStage.TeleportingToMap);
            Assert(s1.Tick(obs1 with { CurrentTerritory = 957 }, 7000) == TravelStage.TeleportingToMap);
            Assert(s1.Tick(obs1 with { CurrentTerritory = 957 }, 7600) == TravelStage.Arrived);
            Assert(!s1.IsActive);

            // 2) Cross-DC travel: survives logout/title-screen (!LoggedIn), waits for Lifestream idle & 1.2s world settle, then teleports.
            var gw2 = new FakeTravelGateway();
            var s2 = new CrossWorldTravelSession(gw2);
            var req2 = new TravelRequest(0, "白银乡", "莫古力", 613, "红玉海", "巨大鳐", true);
            Assert(s2.Start(req2, obs1, 0, out _));
            Assert(s2.Stage == TravelStage.WaitingWorldTravel && gw2.DispatchedWorlds.Single() == ("白银乡", true));
            // Character logs out for cross-DC transfer
            Assert(s2.Tick(obs1 with { LoggedIn = false, Ready = false, Loading = false, CurrentWorld = "", CurrentTerritory = 0 }, 30_000) == TravelStage.WaitingWorldTravel);
            // Logs back in on 白银乡, Lifestream still busy
            var arrivedWorld = obs1 with { CurrentWorld = "白银乡", CurrentTerritory = 128, LifestreamBusy = true };
            Assert(s2.Tick(arrivedWorld, 60_000) == TravelStage.WaitingWorldTravel);
            Assert(gw2.Teleports.Count == 0);
            // Lifestream finishes, wait 1.2s settle
            var settled = arrivedWorld with { LifestreamBusy = false };
            Assert(s2.Tick(settled, 61_000) == TravelStage.WaitingWorldTravel);
            Assert(gw2.Teleports.Count == 0);
            Assert(s2.Tick(settled, 62_300) == TravelStage.TeleportingToMap);
            Assert(gw2.Teleports.SequenceEqual([613u]));
            Assert(s2.Tick(settled with { Loading = true, Ready = false }, 67_000) == TravelStage.TeleportingToMap);
            Assert(s2.Tick(settled with { CurrentTerritory = 613 }, 70_000) == TravelStage.TeleportingToMap);
            Assert(s2.Tick(settled with { CurrentTerritory = 613 }, 70_600) == TravelStage.Arrived);

            // 3) Manual cancel aborts Lifestream cleanly; missing crystal fails immediately without useless retries.
            var gw3 = new FakeTravelGateway();
            var s3 = new CrossWorldTravelSession(gw3);
            Assert(s3.Start(req2, obs1, 0, out _));
            s3.Cancel();
            Assert(s3.Stage == TravelStage.Canceled && gw3.Aborts == 1);

            var gw4 = new FakeTravelGateway { TeleportError = "未解锁红玉海玉水村水晶" };
            var s4 = new CrossWorldTravelSession(gw4);
            Assert(!s4.Start(req1 with { TargetTerritory = 613 }, obs1, 0, out var errMsg));
            Assert(errMsg.Contains("未解锁") && gw4.Teleports.Count == 1);
        });

        Check("Configuration clamps MaxDeathRecoveries and DurabilityWarningThreshold safely", () =>
        {
            var cfg = new Configuration
            {
                Version = 2,
                MaxDeathRecoveries = 0,
                DurabilityWarningThreshold = 85,
                BRankPerMarkGoals = null!
            };
            cfg.Initialize(new ConfigurationStore());
            Assert(cfg.MaxDeathRecoveries == 3);
            Assert(cfg.DurabilityWarningThreshold == 50);
            Assert(cfg.BRankPerMarkGoals != null);
            Assert(!cfg.AutoStartFarmAfterTravel, "AutoStartFarmAfterTravel must default to false");

            var cfgHigh = new Configuration { Version = 2, MaxDeathRecoveries = 99, DurabilityWarningThreshold = -10, DelayTime = 9999 };
            cfgHigh.Initialize(new ConfigurationStore());
            Assert(cfgHigh.MaxDeathRecoveries == 10 && cfgHigh.DurabilityWarningThreshold == 0 && cfgHigh.DelayTime == 120);

            var cfgNegDelay = new Configuration { Version = 2, DelayTime = -5 };
            cfgNegDelay.Initialize(new ConfigurationStore());
            Assert(cfgNegDelay.DelayTime == 0);
        });

        Check("NavigationRouter.GetStatus reads active provider via a single GetSnapshot call", () =>
        {
            var navex = new FakeNavProvider(NavigationBackend.Navex) { IsLoaded = true, IsReady = true, IsBusy = true, IsPathRunning = true };
            var vnav = new FakeNavProvider(NavigationBackend.Vnavmesh) { IsLoaded = false };
            var router = new NavigationRouter(navex, vnav);

            var status = router.GetStatus();
            Assert(status.Active == NavigationBackend.Navex && status.Ready && status.Busy && status.PathRunning && status.MovementAllowed);
            Assert(navex.SnapshotCalls == 1, $"expected 1 GetSnapshot call, got {navex.SnapshotCalls}");
            Assert(navex.DirectStatePropertyCalls == 0, $"expected 0 direct state property calls on active provider, got {navex.DirectStatePropertyCalls}");
        });

        Check("FarmRoutePlanner keeps separated species contiguous, merges overlapping species, and cuts detours", () =>
        {
            static double CycleLength(List<Vector3> path)
            {
                double sum = 0;
                for (var i = 0; i < path.Count; i++) sum += Vector3.Distance(path[i], path[(i + 1) % path.Count]);
                return sum;
            }
            static int SpeciesSwitches(List<Vector3> path, Dictionary<Vector3, uint> types)
            {
                var sw = 0;
                for (var i = 0; i < path.Count; i++)
                    if (types[path[i]] != types[path[(i + 1) % path.Count]]) sw++;
                return sw;
            }
            static int LinearSpeciesSwitches(List<Vector3> path, Dictionary<Vector3, uint> types)
            {
                var sw = 0;
                for (var i = 0; i + 1 < path.Count; i++)
                    if (types[path[i]] != types[path[i + 1]]) sw++;
                return sw;
            }
            static void VerifyPermutation(List<Vector3> input, List<Vector3> output)
            {
                var expected = input.Distinct().ToHashSet();
                Assert(output.Count == expected.Count && output.ToHashSet().SetEquals(expected), "route changed point set");
            }

            // 1. 颇胝迦 (separated): exact 3-cluster cycle (~3019.42m), never split even linearly from any start
            var pzjFlags = new[] { true, true, true };
            var pzjPts = FarmProfiles.Preset(1, pzjFlags);
            var pzjTypes = FarmProfiles.PresetTypes(1, pzjFlags);
            foreach (var start in new[] { pzjPts[0], pzjPts[11], pzjPts[14], pzjPts[25], new Vector3(-470, 61, -89) })
            {
                var route = FarmRoutePlanner.PlanCycle(pzjPts, start, pzjTypes);
                VerifyPermutation(pzjPts, route);
                var len = CycleLength(route);
                var sw = SpeciesSwitches(route, pzjTypes);
                var linSw = LinearSpeciesSwitches(route, pzjTypes);
                Assert(sw == 3 && linSw == 2, $"pzj should stay strictly contiguous, cycleSw={sw}, linearSw={linSw}");
                Assert(len < 3025, $"pzj route should match exact 3019.42m, got {len:F2}m");
            }

            // 2. 沉思之物 (separated): 3 contiguous segments, never enter mid-cluster (e.g. near 思4 / 思1 / 思8)
            var txFlags = new[] { true, true, true };
            var txPts = FarmProfiles.Preset(2, txFlags);
            var txTypes = FarmProfiles.PresetTypes(2, txFlags);
            foreach (var start in new[] { txPts[0], txPts[3], txPts[7], txPts[9], txPts[24], new Vector3(-120, 60, 100) })
            {
                var txRoute = FarmRoutePlanner.PlanCycle(txPts, start, txTypes);
                VerifyPermutation(txPts, txRoute);
                var sw = SpeciesSwitches(txRoute, txTypes);
                var linSw = LinearSpeciesSwitches(txRoute, txTypes);
                Assert(sw == 3 && linSw == 2, $"tanxi must finish each species before moving on, cycleSw={sw}, linearSw={linSw}");
                Assert(CycleLength(txRoute) < 2600, $"tanxi route too long: {CycleLength(txRoute):F1}m");
            }

            // 3. 优昙婆罗花 (separated): 2 contiguous segments even from arbitrary start
            var udFlags = new[] { true, true };
            var udPts = FarmProfiles.Preset(4, udFlags);
            var udTypes = FarmProfiles.PresetTypes(4, udFlags);
            foreach (var start in new[] { udPts[0], udPts[5], udPts[20] })
            {
                var udRoute = FarmRoutePlanner.PlanCycle(udPts, start, udTypes);
                VerifyPermutation(udPts, udRoute);
                Assert(SpeciesSwitches(udRoute, udTypes) == 2 && LinearSpeciesSwitches(udRoute, udTypes) == 1,
                    $"udumbara should stay strictly contiguous");
                Assert(CycleLength(udRoute) < 3550, $"udumbara route too long: {CycleLength(udRoute):F1}m");
            }

            // 4. 伊休妲 (overlapping): merged into single cluster -> < 2000m
            var yxdFlags = new[] { true, true, true };
            var yxdPts = FarmProfiles.Preset(3, yxdFlags);
            var yxdTypes = FarmProfiles.PresetTypes(3, yxdFlags);
            var yxdRoute = FarmRoutePlanner.PlanCycle(yxdPts, yxdPts[0], yxdTypes);
            VerifyPermutation(yxdPts, yxdRoute);
            Assert(CycleLength(yxdRoute) < 2000, $"yixiuda route too long: {CycleLength(yxdRoute):F1}m");

            // 5. 卢克洛塔 (mixed): 奇美拉 stays contiguous (visited once), total < 5000m
            var lklFlags = new[] { true, true, true };
            var lklPts = FarmProfiles.Preset(5, lklFlags);
            var lklTypes = FarmProfiles.PresetTypes(5, lklFlags);
            var lklRoute = FarmRoutePlanner.PlanCycle(lklPts, lklPts[0], lklTypes);
            VerifyPermutation(lklPts, lklRoute);
            var chimeraId = FarmProfiles.NameIds[5][0];
            var chimeraEntries = 0;
            for (var i = 0; i < lklRoute.Count; i++)
            {
                var prev = lklTypes[lklRoute[(i - 1 + lklRoute.Count) % lklRoute.Count]] == chimeraId;
                var curr = lklTypes[lklRoute[i]] == chimeraId;
                if (!prev && curr) chimeraEntries++;
            }
            Assert(chimeraEntries == 1, $"chimera must stay contiguous, entries={chimeraEntries}");
            Assert(CycleLength(lklRoute) < 4900, $"leucrotta route too long: {CycleLength(lklRoute):F1}m");

            // 6. 蚓螈巨虫 (single species)
            var minFlags = new[] { true };
            var minPts = FarmProfiles.Preset(6, minFlags);
            var minTypes = FarmProfiles.PresetTypes(6, minFlags);
            var minRoute = FarmRoutePlanner.PlanCycle(minPts, minPts[0], minTypes);
            VerifyPermutation(minPts, minRoute);
            Assert(CycleLength(minRoute) < 2450, $"minhocao route too long: {CycleLength(minRoute):F1}m");
        });

        Check("FarmRoutePlanner and LegacyFarmController guard against hangs, NaN, timeouts and wrap overflow", () =>
        {
            // Degenerate inputs terminate cleanly
            Assert(FarmRoutePlanner.PlanCycle([], Vector3.Zero).Count == 0);
            Assert(FarmRoutePlanner.PlanCycle([new(float.NaN, 0, 0), new(float.PositiveInfinity, 1, 2)], Vector3.Zero).Count == 0);
            Assert(FarmRoutePlanner.PlanCycle([new(1, 2, 3), new(1, 2, 3)], Vector3.Zero).Count == 1);
            Assert(FarmRoutePlanner.PlanCycle([new(10, 0, 0), new(2, 0, 0)], Vector3.Zero)[0] == new Vector3(2, 0, 0));

            // 80-point synthetic loop completes quickly and keeps all points
            var synth = new List<Vector3>(80);
            for (var i = 0; i < 80; i++) synth.Add(new((i * 37) % 500, (i % 5) * 3f, (i * 53) % 500));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var synthRoute = FarmRoutePlanner.PlanCycle(synth, Vector3.Zero);
            sw.Stop();
            Assert(synthRoute.Count == 80 && sw.ElapsedMilliseconds < 2000, $"80-point plan took {sw.ElapsedMilliseconds}ms");

            // LegacyFarmController mount timeout stops cleanly instead of spinning forever
            LegacyRuntime.Reset();
            ECommons.DalamudServices.Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] = false;
            ECommons.DalamudServices.Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight] = false;
            using (var mountPatrol = new LegacyFarmController(false))
            {
                mountPatrol.Start([(50, 0, 0)]);
                for (var t = 0; t <= 16000 && mountPatrol.IsRunning; t += 500) mountPatrol.Tick(t);
                Assert(!mountPatrol.IsRunning && mountPatrol.State.Contains("上坐骑超时"), $"unexpected mount timeout state: {mountPatrol.State}");
            }

            // LegacyFarmController takeoff timeout stops cleanly
            LegacyRuntime.Reset();
            ECommons.DalamudServices.Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] = true;
            ECommons.DalamudServices.Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight] = false;
            using (var takeoffPatrol = new LegacyFarmController(false))
            {
                takeoffPatrol.Start([(50, 0, 0)]);
                for (var t = 0; t <= 16000 && takeoffPatrol.IsRunning; t += 500) takeoffPatrol.Tick(t);
                Assert(!takeoffPatrol.IsRunning && takeoffPatrol.State.Contains("起飞超时"), $"unexpected takeoff timeout state: {takeoffPatrol.State}");
            }

            // Unexpectedly grounded mid-flight (> 2s while >= 5m away) re-enters takeoff automatically
            LegacyRuntime.Reset();
            using (var dropPatrol = new LegacyFarmController(false))
            {
                dropPatrol.Start([(100, 0, 0)]);
                dropPatrol.Tick(0);
                dropPatrol.Tick(100);
                Assert(!dropPatrol.NeedToTakeOff && !dropPatrol.ReadyToTheNextPos);
                ECommons.DalamudServices.Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight] = false;
                dropPatrol.Tick(200);
                Assert(!dropPatrol.NeedToTakeOff);
                dropPatrol.Tick(2300);
                Assert(dropPatrol.NeedToTakeOff && dropPatrol.ReadyToTheNextPos, "dropped mid-flight should re-enter takeoff");
            }

            // Last empty point wraps straight to index 0 without passing through Count
            LegacyRuntime.Reset();
            using (var wrapPatrol = new LegacyFarmController(false))
            {
                wrapPatrol.Start([(10, 0, 0), (30, 0, 0)]);
                wrapPatrol.Tick(0);
                wrapPatrol.Tick(1);
                ECommons.DalamudServices.Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
                wrapPatrol.Tick(2);
                Assert(wrapPatrol.DataIndex == 1);
                wrapPatrol.Tick(3);
                wrapPatrol.Tick(4);
                ECommons.DalamudServices.Svc.Objects.LocalPlayer!.Position = new(30, 0, 0);
                wrapPatrol.Tick(5);
                Assert(wrapPatrol.DataIndex == 0 && wrapPatrol.WaitingFirst, $"expected immediate wrap to 0, got idx={wrapPatrol.DataIndex}");
            }
        });

        Check("RubyPatrol approaches portals on ground first, then delegates portal crossing to Navex ModeHybrid", () =>
        {
            var host = new HybridRubyHost
            {
                Ctx = new(true, new(1, 613, 0), RubyCaves.Tamamizu.ScanPoint, false, false, false, true, false, false)
            };
            var patrol = new RubyPatrol(host);
            var profile = FarmProfiles.Profile(0, [true, true]);
            Assert(patrol.Start(profile, [true, true, true], 0));
            Assert(patrol.Phase == RubyPhase.TownExitApproach);
            patrol.Tick(0);
            Assert(host.NormalMoves.Count == 1 && !host.NormalMoves[0].Fly &&
                   Vector3.Distance(host.NormalMoves[0].Dest, RubyCaves.Tamamizu.Interior) < 0.01f,
                "TownExitApproach must walk/ride on ground to Tamamizu.Interior first");

            // Arrive at Tamamizu.Interior -> switch to TownExit and use ModeHybrid to Tamamizu.Exterior
            host.Busy = false;
            host.Ctx = host.Ctx with { Position = RubyCaves.Tamamizu.Interior, Mounted = true };
            patrol.Tick(50);
            Assert(patrol.Phase == RubyPhase.TownExit, $"expected TownExit, got {patrol.Phase}");
            patrol.Tick(100);
            Assert(host.DirectMoves.Count == 1 && host.DirectMoves[0].Fly &&
                   Vector3.Distance(host.DirectMoves[0].Dest, RubyCaves.Tamamizu.Exterior) < 0.01f,
                "TownExit with Navex must use ModeHybrid directly to Tamamizu.Exterior");

            // Simulate transition completing underwater at Tamamizu.Exterior -> Approach
            host.Busy = false;
            host.Ctx = host.Ctx with { Position = RubyCaves.Tamamizu.Exterior, Diving = true };
            patrol.Tick(150);
            Assert(patrol.Phase == RubyPhase.Approach);

            // Simulate arriving at cave exterior -> Enter uses ModeHybrid directly to cave.Interior
            var cave = RubyCaves.All[patrol.CaveIndex];
            host.Ctx = host.Ctx with { Position = cave.Exterior, Diving = true };
            patrol.Tick(200);
            Assert(patrol.Phase == RubyPhase.Enter);
            patrol.Tick(250);
            Assert(host.DirectMoves.Count == 2 && host.DirectMoves[1].Fly &&
                   Vector3.Distance(host.DirectMoves[1].Dest, cave.Interior) < 0.01f,
                "Enter with Navex must use ModeHybrid directly to cave.Interior");
        });

        Check("Clock rollback, Bear multi-instance preservation, brief nav replanning and Lifestream failure recovery", () =>
        {
            // 1) FarmGatePolicy clears stale future lockouts when system clock moves backwards
            var policy = new FarmGatePolicy();
            policy.RecordSuccess(10_000);
            Assert(policy.CanRefresh(10_000 - 4_000, out var waitRollback) && waitRollback == 0);
            Assert(!policy.IsCacheFresh(10_000 - 4_000, out var cacheRollback) && cacheRollback == 0);

            // 2) ParseBear preserves existing multi-instance Nest entry on older/equal timestamp and preserves old world FetchedAtUnix
            var oldTime = 1_700_000_000L;
            var newTime = 1_700_001_000L;
            var existing = new FarmGateCacheData
            {
                Source = "雀巢公开源（备用）",
                FetchedAtUnix = oldTime,
                Mobs = new()
                {
                    [5984] = new()
                    {
                        ["红玉海"] = new()
                        {
                            WorldName = "红玉海",
                            InstanceCount = 2,
                            FetchedAtUnix = oldTime,
                            Timers =
                            [
                                new() { Instance = 1, Anchor = "kill", AnchorAtUnix = 1_699_900_000L, LastKilledAtUnix = 1_699_900_000L, WindowStartUnix = 1_700_202_400L, WindowEndUnix = 1_700_375_200L },
                                new() { Instance = 2, Anchor = "kill", AnchorAtUnix = 1_699_910_000L, LastKilledAtUnix = 1_699_910_000L, WindowStartUnix = 1_700_212_400L, WindowEndUnix = 1_700_385_200L }
                            ]
                        },
                        ["延夏"] = new()
                        {
                            WorldName = "延夏",
                            InstanceCount = 1,
                            FetchedAtUnix = oldTime,
                            Timers = [new() { Instance = 1, Anchor = "kill", AnchorAtUnix = 1_699_800_000L, LastKilledAtUnix = 1_699_800_000L, WindowStartUnix = 1_700_102_400L, WindowEndUnix = 1_700_275_200L }]
                        }
                    }
                }
            };
            using var bearDoc = JsonDocument.Parse("""{"timers":[{"huntName":"Okina","worldName":"红玉海","lastDeathTime":1699905000,"isMaint":false}]}""");
            var merged = FarmGateParser.ParseBear(bearDoc.RootElement, ["红玉海"], newTime, existing);
            Assert(merged.Mobs[5984]["红玉海"].InstanceCount == 2 && merged.Mobs[5984]["红玉海"].Timers.Count == 2);
            var rows = FarmGateQuery.BuildRows(merged, FarmGateSpecs.AllDcScope, 5984, newTime);
            Assert(rows.First(r => r.WorldName == "延夏").EntryFetchedAtUnix == oldTime);

            // 3) FarmNavigationRecovery tolerates short (<1.5s) internal re-planning before declaring external switch
            var navHost = new FakeNavRecoveryHost();
            var rec = new FarmNavigationRecovery(navHost);
            var ctx = new FarmContext(true, new(1, 957, 0), Vector3.Zero, false, false, false, true, true, false);
            rec.Begin(Vector3.Zero, new(100, 0, 0), true, 0);
            navHost.Running = true;
            navHost.Busy = true;
            Assert(rec.Tick(ctx, 100) == NavigationStep.Travelling);
            navHost.Running = false;
            navHost.Busy = true;
            Assert(rec.Tick(ctx, 1000) == NavigationStep.Travelling);
            Assert(rec.Tick(ctx, 2000) == NavigationStep.Travelling);
            Assert(rec.Tick(ctx, 2600) == NavigationStep.Cancelled);

            // 4) CrossWorldTravelSession fails fast if Lifestream goes idle while still on origin world
            var gw = new FakeTravelGateway();
            var session = new CrossWorldTravelSession(gw);
            var startObs = new TravelObservation(true, true, false, false, false, false, false, false, false, "红茶川", 129);
            var req = new TravelRequest(0, "白银乡", "莫古力", 613, "红玉海", "巨大鳐", true);
            Assert(session.Start(req, startObs, 0, out _));
            Assert(session.Tick(startObs with { LifestreamBusy = true }, 1000) == TravelStage.WaitingWorldTravel);
            Assert(session.Tick(startObs with { LifestreamBusy = false }, 2000) == TravelStage.WaitingWorldTravel);
            Assert(session.Tick(startObs with { LifestreamBusy = false }, 7100) == TravelStage.Failed);
        });

        return count;
    }

    private static BRankSighting Sighting(BRankMark mark, ulong id, uint hp = 100)
        => new(new(id, mark.NameId, Vector3.Zero, hp, 100), mark.BaseId, hp > 0);

    private sealed class FakeNavProvider(NavigationBackend kind) : INavigationProvider
    {
        private bool isReady;
        private bool isPathRunning;
        private bool isBusy;
        private bool isMovementAllowed = true;
        public int SnapshotCalls { get; private set; }
        public int DirectStatePropertyCalls { get; private set; }

        public NavigationBackend Kind => kind;
        public bool IsLoaded { get; set; }
        public bool IsReady { get { DirectStatePropertyCalls++; return isReady; } set => isReady = value; }
        public bool IsPathRunning { get { DirectStatePropertyCalls++; return isPathRunning; } set => isPathRunning = value; }
        public bool IsBusy { get { DirectStatePropertyCalls++; return isBusy; } set => isBusy = value; }
        public bool IsMovementAllowed { get { DirectStatePropertyCalls++; return isMovementAllowed; } set => isMovementAllowed = value; }
        public NavigationPlanSnapshot GetSnapshot()
        {
            SnapshotCalls++;
            return new(isReady, isBusy, isPathRunning, isMovementAllowed);
        }
        public float? BuildProgress { get; set; }
        public string? LastTerminationReason { get; set; }
        public bool? LosResult { get; set; }
        public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => LosResult;
        public bool Move(Vector3 destination, bool fly) => true;
        public bool MoveDirect(Vector3 destination, bool fly) => true;
        public void Stop() { }
        public Vector3? GroundPoint(Vector3 position) => position;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => candidate;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) => new(point.X, playerHeight, point.Y);
    }

    private sealed class FakeNavRecoveryHost : IFarmHost
    {
        public bool Running;
        public bool Busy;
        public FarmContext Context => new(true, new(1, 957, 0), Vector3.Zero, false, false, false, true, true, false);
        public IReadOnlyList<FarmMob> Mobs => [];
        public bool NavigationReady => true;
        public bool PathRunning => Running;
        public bool NavigationBusy => Busy;
        public bool MovementAllowed => true;
        public bool Move(Vector3 position, bool fly) => true;
        public bool MoveDirect(Vector3 position, bool fly) => true;
        public void StopMovement() { Running = false; Busy = false; }
        public void SetCombat(bool enabled) { }
        public void Focus(ulong id) { }
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }

    private sealed class HybridRubyHost : IFarmHost
    {
        public FarmContext Ctx;
        public bool Busy;
        public List<(Vector3 Dest, bool Fly)> NormalMoves = [];
        public List<(Vector3 Dest, bool Fly)> DirectMoves = [];
        public FarmContext Context => Ctx;
        public IReadOnlyList<FarmMob> Mobs => [];
        public bool NavigationReady => true;
        public bool NavigationBusy => Busy;
        public bool MovementAllowed => true;
        public bool PreferHostFlight => true;
        public string NavigationEngineName => "Navex";
        public bool Move(Vector3 position, bool fly) { NormalMoves.Add((position, fly)); Busy = true; return true; }
        public bool MoveDirect(Vector3 position, bool fly) { DirectMoves.Add((position, fly)); Busy = true; return true; }
        public void StopMovement() => Busy = false;
        public void SetCombat(bool enabled) { }
        public void Focus(ulong id) { }
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }

    private sealed class LosFarmHost : IFarmHost
    {
        public Func<Vector3, Vector3, bool>? LosPredicate;
        public List<Vector3> Moves = [];
        public FarmContext Context => new(true, new(1, 613, 0), Vector3.Zero, false, false, false, false, false, false);
        public IReadOnlyList<FarmMob> Mobs => [];
        public bool NavigationReady => true;
        public bool NavigationBusy => false;
        public bool MovementAllowed => true;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => candidate;
        public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => LosPredicate?.Invoke(from, to);
        public bool Move(Vector3 position, bool fly) { Moves.Add(position); return true; }
        public bool MoveDirect(Vector3 position, bool fly) { Moves.Add(position); return true; }
        public void StopMovement() { }
        public void SetCombat(bool enabled) { }
        public void Focus(ulong id) { }
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }

    private sealed class FakeTravelGateway : ICrossWorldTravelGateway
    {
        public bool HasLifestream => true;
        public bool HasDailyRoutinesWorldTravel => true;
        public string? TeleportError;
        public int Aborts;
        public List<(string World, bool CrossDc)> DispatchedWorlds = [];
        public List<uint> Teleports = [];
        public bool IsLifestreamBusy() => false;
        public TravelDispatchResult DispatchWorldTravel(string targetWorld, bool isCrossDc)
        {
            DispatchedWorlds.Add((targetWorld, isCrossDc));
            return new(true, true, "ok");
        }
        public void AbortLifestream() => Aborts++;
        public string? TryNativeTeleport(uint territory)
        {
            Teleports.Add(territory);
            return TeleportError;
        }
    }

    private sealed class BRankHost : IBRankHost
    {
        public FarmContext Ctx = new(true, new(1, 613, 0), Vector3.Zero, false, false, false, false, false, false);
        public List<BRankSighting> Seen = [];
        public List<string> Actions = [];
        public FarmContext Context => Ctx;
        public IReadOnlyList<FarmMob> Mobs => [];
        public void CollectHuntSightings(ReadOnlySpan<BRankMark> marks, List<BRankSighting> results) => results.AddRange(Seen);
        public bool NavigationReady => true;
        public bool NavigationBusy => false;
        public bool PathRunning => false;
        public bool MovementAllowed => true;
        public float HuntAttackRange => 2.8f;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) => new(point.X, 5, point.Y);
        public bool Move(Vector3 position, bool fly) => true;
        public bool MoveDirect(Vector3 position, bool fly) => true;
        public void StopMovement() => Actions.Add("stop");
        public void SetCombat(bool enabled) => Actions.Add(enabled ? "fight:on" : "fight:off");
        public void Focus(ulong id) => Actions.Add($"focus:{id}");
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;
using CodeStep = Astrolabe.Course.ShareCode.CodeStep;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests share codes as text: what <see cref="ShareCode.Export"/> writes reads back the same through
    /// <see cref="ShareCode.Read"/>, codes from older versions still read, and damaged codes are reported. Looking the
    /// ids up in the game (<see cref="ShareCode.Import"/>) needs the game running, so it is not tested here.
    /// </summary>
    public sealed class ShareCodeTests
    {
        /// <summary>A step read back with every optional field at its default; tests change the fields they set.</summary>
        static readonly CodeStep Plain = new(Action: "", Goal: Goal.UntilStops, Amount: 0, Funding: Funding.Bank, SellOutput: true,
            UseRewardMode: false, Area: "", Item: "", Skill: "", Group: "", GroupName: "", Opens: "", OpensArea: "");

        static Step Make(string entity, string target, Goal goal, int amount, string area = "") =>
            new() { Action = new ActionRef { Entity = entity, Target = target, Area = area }, Goal = goal, Amount = amount };

        static CodeStep RoundTrip(Step step)
        {
            var (steps, problem) = ShareCode.Read(ShareCode.Export(new QueueState { Steps = new List<Step> { step } }));
            Assert.Null(problem);
            return Assert.Single(steps)!;
        }

        static string Code(string json) => "CRS1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        [Fact]
        public void Export_writes_a_CRS1_code()
        {
            Assert.StartsWith("CRS1:", ShareCode.Export(new QueueState()));
        }

        [Fact]
        public void Export_leaves_out_optional_fields_at_their_defaults()
        {
            string code = ShareCode.Export(new QueueState { Steps = new List<Step> { Make("melvor2:Fishing", "melvor2:Shrimp", Goal.Minutes, 90) } });

            string json = Encoding.UTF8.GetString(Convert.FromBase64String(code["CRS1:".Length..]));

            Assert.Equal("""{"loop":false,"steps":[{"a":"Fishing:Shrimp","g":"Minutes","n":90}]}""", json);
        }

        [Fact]
        public void A_skill_action_reads_back_without_namespaces()
        {
            Step tree = Make("melvor2:Woodcutting", "melvor2:MahoganyTree", Goal.BankCount, 100);
            tree.Item = "melvor2:MahoganyLogs";

            Assert.Equal(Plain with { Action = "Woodcutting:MahoganyTree", Goal = Goal.BankCount, Amount = 100, Item = "MahoganyLogs" }, RoundTrip(tree));
        }

        [Fact]
        public void A_monster_reads_back_with_its_area()
        {
            Step chicken = Make("melvor2:Attack", "melvor2:Chicken", Goal.Times, 50, area: "melvor2:Farm");

            Assert.Equal(Plain with { Action = "Attack:Chicken", Goal = Goal.Times, Amount = 50, Area = "Farm" }, RoundTrip(chicken));
        }

        [Fact]
        public void A_dungeon_reads_back_with_its_area_as_its_target()
        {
            Step crypt = Make("melvor2:Attack", "melvor2:Crypt", Goal.Times, 10, area: "melvor2:Crypt");

            Assert.Equal(Plain with { Action = "Attack:Crypt", Goal = Goal.Times, Amount = 10, Area = "Crypt" }, RoundTrip(crypt));
        }

        [Fact]
        public void Training_a_skill_reads_back_with_the_skill_to_level()
        {
            Step best = Make("melvor2:Mining", Starter.BestTarget, Goal.Level, 60);
            best.Skill = "melvor2:Mining";

            Assert.Equal(Plain with { Action = "Mining:*best", Goal = Goal.Level, Amount = 60, Skill = "Mining" }, RoundTrip(best));
        }

        [Fact]
        public void Most_GP_reads_back_with_its_funding_and_selling()
        {
            Step gold = Make(Starter.AnyEntity, Starter.GoldTarget, Goal.Gold, 5000);
            gold.Funding = Funding.Self;
            gold.SellOutput = false;

            Assert.Equal(Plain with { Action = "*any:*gold", Goal = Goal.Gold, Amount = 5000, Funding = Funding.Self, SellOutput = false }, RoundTrip(gold));
        }

        [Fact]
        public void A_step_that_uses_the_bank_then_gathers_reads_back_with_its_funding()
        {
            Step best = Make("melvor2:Smithing", Starter.BestTarget, Goal.UntilStops, 0);
            best.Funding = Funding.BankThenSelf;

            Assert.Equal(Plain with { Action = "Smithing:*best", Funding = Funding.BankThenSelf }, RoundTrip(best));
            // An older Course would read it as "what's in the bank", so it is made to refuse the code.
            Assert.StartsWith("CRS2:", ShareCode.Export(new QueueState { Steps = new List<Step> { best } }));
        }

        [Fact]
        public void Slayer_tasks_read_back_and_load_in_any_Course()
        {
            Step tasks = Make("melvor2:Attack", Slayer.Target, Goal.Times, 5);

            Assert.Equal(Plain with { Action = "Attack:*slayer", Goal = Goal.Times, Amount = 5 }, RoundTrip(tasks));
            Assert.StartsWith("CRS1:", ShareCode.Export(new QueueState { Steps = new List<Step> { tasks } }));
            Assert.Equal("", ShareCode.Needs(new[] { tasks }));
        }

        [Fact]
        public void Slayer_tasks_for_one_master_read_back_with_the_master()
        {
            Step galan = Make("melvor2:Attack", Slayer.MasterPrefix + "melvor2:Galan", Goal.Times, 5);

            // The whole target, not a plain "*slayer" with the master beside it: Course 0.17.0 would drop the master and
            // fight the highest one's task.
            Assert.Equal(Plain with { Action = "Attack:*slayer:melvor2:Galan", Goal = Goal.Times, Amount = 5 }, RoundTrip(galan));
            // An older Course leaves out a step whose action it doesn't know and says so, so it may read the rest.
            Assert.StartsWith("CRS1:", ShareCode.Export(new QueueState { Steps = new List<Step> { galan } }));
        }

        [Fact]
        public void What_a_code_needs_goes_by_its_newest_part()
        {
            Step galan = Make("melvor2:Attack", Slayer.MasterPrefix + "melvor2:Galan", Goal.Times, 5);
            Step gather = Make("melvor2:Smithing", Starter.BestTarget, Goal.UntilStops, 0);
            gather.Funding = Funding.BankThenSelf;

            Assert.Equal(ShareCode.NeedsNewer, ShareCode.Needs(new[] { gather }));
            Assert.Equal(ShareCode.NeedsNewerMaster, ShareCode.Needs(new[] { galan }));
            Assert.Equal(ShareCode.NeedsNewerMaster, ShareCode.Needs(new[] { gather, galan }));
        }

        [Fact]
        public void Selling_from_the_bank_reads_back_with_its_item()
        {
            Step sell = Make(Starter.SellEntity, "", Goal.UntilStops, 10);
            sell.Item = "melvor2:Logs";

            Assert.Equal(Plain with { Action = "*sell", Amount = 10, Item = "Logs" }, RoundTrip(sell));
        }

        [Fact]
        public void Opening_from_the_bank_reads_back_with_its_item()
        {
            Step open = Make(Starter.OpenEntity, "", Goal.UntilStops, 0);
            open.Item = "melvor2:BirdNest";

            Assert.Equal(Plain with { Action = "*open", Item = "BirdNest" }, RoundTrip(open));
        }

        [Fact]
        public void A_shop_purchase_reads_back_as_shop_and_purchase()
        {
            Step buy = Make(ShopSource.Entity, "melvor2:IronAxe", Goal.BankCount, 1);
            buy.Item = "melvor2:IronAxe";

            Assert.Equal(Plain with { Action = "*shop:IronAxe", Goal = Goal.BankCount, Amount = 1, Item = "IronAxe" }, RoundTrip(buy));
        }

        [Fact]
        public void A_grouped_step_reads_back_with_its_group()
        {
            Step planned = Make("melvor2:Smithing", "melvor2:IronBar", Goal.MoreItems, 20);
            planned.Group = "ab12cd34";
            planned.GroupName = "Plan: Iron Bar";
            planned.UseRewardMode = true;

            Assert.Equal(Plain with { Action = "Smithing:IronBar", Goal = Goal.MoreItems, Amount = 20, Group = "ab12cd34", GroupName = "Plan: Iron Bar", UseRewardMode = true },
                RoundTrip(planned));
        }

        [Fact]
        public void An_observation_reads_back_with_the_action_it_opens()
        {
            Step observe = Make("melvor2:Astrology", "melvor2:Deedree", Goal.Observed, 1);
            observe.Item = "melvor2:AmeriaSighting";
            observe.Opens = new ActionRef { Entity = "melvor2:Fishing", Target = "melvor2:MoonlitStream", Area = "melvor2:Lake" };

            Assert.Equal(Plain with { Action = "Astrology:Deedree", Goal = Goal.Observed, Amount = 1, Item = "AmeriaSighting", Opens = "Fishing:MoonlitStream", OpensArea = "Lake" },
                RoundTrip(observe));
        }

        [Fact]
        public void Steps_read_back_in_order()
        {
            var queue = new QueueState { Steps = new List<Step> { Make("melvor2:Fishing", "melvor2:Shrimp", Goal.Minutes, 90), Make("melvor2:Mining", "melvor2:Copper", Goal.Times, 5) } };

            var (steps, _) = ShareCode.Read(ShareCode.Export(queue));

            Assert.Equal(new[] { "Fishing:Shrimp", "Mining:Copper" }, steps.Select(s => s!.Action));
        }

        [Fact]
        public void An_AQ1_code_from_Action_Queue_still_reads()
        {
            // {"lanes":2,"loop":true,"steps":[{"a":"Woodcutting:MahoganyTree","g":"BankCount","n":100,"i":"MahoganyLogs"},
            //  {"a":"Attack:Chicken","g":"Times","n":50,"area":"Farm","l":2},{"a":"Mining:*best","g":"Level","n":60,"s":"Mining"},
            //  {"a":"*sell","g":"UntilStops","n":10,"i":"Logs"}]}, as Action Queue 0.5 wrote it (lanes since dropped).
            const string code = "AQ1:eyJsYW5lcyI6MiwibG9vcCI6dHJ1ZSwic3RlcHMiOlt7ImEiOiJXb29kY3V0dGluZzpNYWhvZ2FueVRyZWUiLCJnIjoiQmFua0NvdW50IiwibiI6MTAwLCJpIjoiTWFob2dhbnlMb2dzIn0seyJhIjoiQXR0YWNrOkNoaWNrZW4iLCJnIjoiVGltZXMiLCJuIjo1MCwiYXJlYSI6IkZhcm0iLCJsIjoyfSx7ImEiOiJNaW5pbmc6KmJlc3QiLCJnIjoiTGV2ZWwiLCJuIjo2MCwicyI6Ik1pbmluZyJ9LHsiYSI6IipzZWxsIiwiZyI6IlVudGlsU3RvcHMiLCJuIjoxMCwiaSI6IkxvZ3MifV19";

            var (steps, problem) = ShareCode.Read(code);

            Assert.Null(problem);
            Assert.Equal(new CodeStep?[]
            {
                Plain with { Action = "Woodcutting:MahoganyTree", Goal = Goal.BankCount, Amount = 100, Item = "MahoganyLogs" },
                Plain with { Action = "Attack:Chicken", Goal = Goal.Times, Amount = 50, Area = "Farm" },
                Plain with { Action = "Mining:*best", Goal = Goal.Level, Amount = 60, Skill = "Mining" },
                Plain with { Action = "*sell", Amount = 10, Item = "Logs" },
            }, steps);
        }

        [Fact]
        public void A_CRS1_code_from_before_funding_and_groups_still_reads()
        {
            // {"loop":false,"steps":[{"a":"*shop:IronAxe","g":"BankCount","n":1,"i":"IronAxe"},{"a":"Fishing:Shrimp","g":"Minutes","n":90}]},
            // as the first Course versions wrote it: no "f", "sell", "rm" or groups, so each reads as its default.
            const string code = "CRS1:eyJsb29wIjpmYWxzZSwic3RlcHMiOlt7ImEiOiIqc2hvcDpJcm9uQXhlIiwiZyI6IkJhbmtDb3VudCIsIm4iOjEsImkiOiJJcm9uQXhlIn0seyJhIjoiRmlzaGluZzpTaHJpbXAiLCJnIjoiTWludXRlcyIsIm4iOjkwfV19";

            var (steps, problem) = ShareCode.Read(code);

            Assert.Null(problem);
            Assert.Equal(new CodeStep?[]
            {
                Plain with { Action = "*shop:IronAxe", Goal = Goal.BankCount, Amount = 1, Item = "IronAxe" },
                Plain with { Action = "Fishing:Shrimp", Goal = Goal.Minutes, Amount = 90 },
            }, steps);
        }

        [Fact]
        public void Space_around_a_pasted_code_is_ignored()
        {
            var (steps, problem) = ShareCode.Read("  " + Code("""{"steps":[{"a":"*sell","n":5,"i":"Logs"}]}""") + "\n");

            Assert.Null(problem);
            Assert.Single(steps);
        }

        [Theory]
        [InlineData("hello", "That is not a Course code (they start with CRS1: or CRS2:).")]
        [InlineData("CRS1:not base64!", "The code is damaged or incomplete.")]
        [InlineData("CRS1:eyJzdGVwcyI6", "The code is damaged or incomplete.")]
        [InlineData("CRS1:e30=", "The code has no steps.")]
        public void A_code_that_cannot_be_read_says_why(string code, string expected)
        {
            var (steps, problem) = ShareCode.Read(code);

            Assert.Equal(expected, problem);
            Assert.Empty(steps);
        }

        [Fact]
        public void A_step_that_is_not_an_object_is_left_out_and_the_rest_still_read()
        {
            var (steps, problem) = ShareCode.Read(Code("""{"steps":[7,{"a":"*sell","g":"UntilStops","n":5,"i":"Logs"}]}"""));

            Assert.Null(problem);
            Assert.Equal(new CodeStep?[] { null, Plain with { Action = "*sell", Amount = 5, Item = "Logs" } }, steps);
        }

        [Fact]
        public void Fields_written_as_text_or_out_of_range_read_as_meant_or_default()
        {
            var (steps, _) = ShareCode.Read(Code("""{"steps":[{"a":"Attack:Chicken","g":"NoSuchGoal","n":"12","f":"7","sell":"false","rm":"true","gp":7}]}"""));

            Assert.Equal(Plain with { Action = "Attack:Chicken", Amount = 12, SellOutput = false, UseRewardMode = true, Group = "7" }, Assert.Single(steps));
        }

        [Fact]
        public void A_combat_steps_prayers_food_and_light_read_back_without_namespaces()
        {
            Step fight = Make("melvor2:Attack", "melvor2:Wraith", Goal.Times, 20, area: "melvor2:Mausoleum");
            fight.Prayers = PrayerCare.Best;
            fight.Food = "*heal";
            fight.Light = "*only:melvor2:LitLantern,prayer:melvor2:Radiance";

            Assert.Equal(Plain with { Action = "Attack:Wraith", Goal = Goal.Times, Amount = 20, Area = "Mausoleum", Prayers = "*best", Food = "*heal", Light = "*only:LitLantern,prayer:Radiance" }, RoundTrip(fight));
        }

        [Fact]
        public void No_light_and_no_prayers_read_back()
        {
            Step fight = Make("melvor2:Attack", "melvor2:Chicken", Goal.Minutes, 5, area: "melvor2:Farm");
            fight.Prayers = PrayerCare.None;
            fight.Light = CombatSetup.NoLight;

            Assert.Equal(Plain with { Action = "Attack:Chicken", Goal = Goal.Minutes, Amount = 5, Area = "Farm", Prayers = "*off", Light = "*off" }, RoundTrip(fight));
        }

        [Fact]
        public void A_steps_loadout_weapon_stance_and_toolbelt_set_read_back()
        {
            Step fight = Make("melvor2:Attack", "melvor2:StoneGargoyle", Goal.BankCount, 1, area: "melvor2:Mausoleum");
            fight.Gear = "melvor2:Loadout2";
            fight.Weapon = CombatSetup.Best;
            fight.Stance = CombatSetup.Best;
            Step tree = Make("melvor2:Woodcutting", "melvor2:OakTree", Goal.Minutes, 30);
            tree.Belt = "ab12cd34";
            tree.Gear = Gear.Keep;
            var q = new QueueState { Steps = new List<Step> { fight, tree }, Belts = new List<BeltSet> { new() { Id = "ab12cd34", Name = "Axes", Skill = "melvor2:Woodcutting" } } };

            var (steps, problem) = ShareCode.Read(ShareCode.Export(q));

            Assert.Null(problem);
            Assert.Equal(new CodeStep?[]
            {
                Plain with { Action = "Attack:StoneGargoyle", Goal = Goal.BankCount, Amount = 1, Area = "Mausoleum", Gear = "Loadout2", Weapon = "*best", Stance = "*best" },
                Plain with { Action = "Woodcutting:OakTree", Goal = Goal.Minutes, Amount = 30, Gear = "*keep", Belt = "ab12cd34", BeltName = "Axes" },
            }, steps);
        }

        [Fact]
        public void A_bury_bones_step_reads_back_with_any_bones()
        {
            Step bury = Make(PrayerCare.Entity, "", Goal.BankCount, 500);
            bury.Item = PrayerCare.AnyBones;

            Assert.Equal(Plain with { Action = "*bury", Goal = Goal.BankCount, Amount = 500, Item = "*bones" }, RoundTrip(bury));
        }

        [Fact]
        public void Unknown_prayer_and_food_settings_read_as_the_default()
        {
            var (steps, _) = ShareCode.Read(Code("""{"steps":[{"a":"Attack:Chicken","pr":"*all","fo":"cake"}]}"""));

            Assert.Equal(Plain with { Action = "Attack:Chicken", Amount = 1 }, Assert.Single(steps));
        }

        [Fact]
        public void A_codes_loop_reads_back()
        {
            Assert.True(ShareCode.Loops(ShareCode.Export(new QueueState { Loop = true })));
            Assert.False(ShareCode.Loops(ShareCode.Export(new QueueState())));
            Assert.False(ShareCode.Loops("not a code"));
        }

        [Fact]
        public void More_goals_and_conditions_read_back_as_a_CRS2_code()
        {
            Step fish = Make("melvor2:Fishing", "melvor2:Shrimp", Goal.Minutes, 90);
            fish.Or.Add(new StepGoal { Goal = Goal.BankCount, Amount = 500, Item = "melvor2:Shrimp" });
            fish.Or.Add(new StepGoal { Goal = Goal.Level, Amount = 40, Skill = "melvor2:Fishing" });
            fish.OnlyIf.Add(new StepCondition { Kind = ConditionKind.ItemVsItem, Below = true, Id = "melvor2:Shrimp", Other = "melvor2:Trout" });
            fish.OnlyIf.Add(new StepCondition { Kind = ConditionKind.Currency, Amount = 50, Id = "MelvorBase:SlayerCoins" });
            fish.IfNot = IfNot.Wait;

            string code = ShareCode.Export(new QueueState { Steps = new List<Step> { fish } });
            CodeStep read = Assert.Single(ShareCode.Read(code).Steps)!;

            Assert.StartsWith("CRS2:", code);
            Assert.Equal((Goal.Minutes, 90), (read.Goal, read.Amount));
            Assert.Equal(new[] { new ShareCode.CodeGoal(Goal.BankCount, 500, "Shrimp", ""), new ShareCode.CodeGoal(Goal.Level, 40, "", "Fishing") }, read.Or);
            Assert.Equal(new[] { new ShareCode.CodeCondition(ConditionKind.ItemVsItem, true, 0, "Shrimp", "Trout"), new ShareCode.CodeCondition(ConditionKind.Currency, false, 50, "SlayerCoins", "") }, read.OnlyIf);
            Assert.True(read.Wait);
        }

        [Theory]
        [InlineData(Goal.ItemLeft)]
        [InlineData(Goal.Currency)]
        public void A_goal_older_versions_dont_know_makes_a_CRS2_code(Goal goal)
        {
            Assert.StartsWith("CRS2:", ShareCode.Export(new QueueState { Steps = new List<Step> { Make("melvor2:Fishing", "melvor2:Shrimp", goal, 5) } }));
        }

        [Theory]
        [InlineData("""{"a":"Fishing:Shrimp","g":"NoSuchGoal"}""")]
        [InlineData("""{"a":"Fishing:Shrimp","g":"Minutes","or":[{"g":"NoSuchGoal","n":5}]}""")]
        [InlineData("""{"a":"Fishing:Shrimp","g":"Minutes","or":[{"g":"MasteryRank","i":"Bronze"}]}""")]
        [InlineData("""{"a":"Fishing:Shrimp","g":"Minutes","if":[{"k":"NoSuchKind","n":5}]}""")]
        [InlineData("""{"a":"Fishing:Shrimp","g":"Minutes","if":"level"}""")]
        public void A_CRS2_step_with_a_part_that_cannot_be_read_is_left_out(string step)
        {
            string code = "CRS2:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"steps\":[" + step + "]}"));

            Assert.Null(Assert.Single(ShareCode.Read(code).Steps));
        }

        [Fact]
        public void A_code_from_a_newer_Course_says_to_update()
        {
            Assert.Equal("This code is from a newer Course. Update Astrolabe to load it.", ShareCode.Read("CRS3:e30=").Problem);
        }

        [Theory]
        [InlineData("2.6", 3)]
        [InlineData("1e12", int.MaxValue)]
        [InlineData("\"lots\"", 1)]
        public void An_amount_is_rounded_and_kept_within_range(string written, int expected)
        {
            var (steps, _) = ShareCode.Read(Code($$"""{"steps":[{"a":"*sell","n":{{written}}}]}"""));

            Assert.Equal(expected, Assert.Single(steps)!.Amount);
        }
    }
}

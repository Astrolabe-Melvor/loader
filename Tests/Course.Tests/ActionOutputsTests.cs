using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests that the items an action gives (<see cref="Catalog.Outputs"/>) are kept for one game only. Each opened
    /// character has item objects of its own, so another's never match. The games are made with no skills, as only
    /// whether the list is worked out again counts.
    /// </summary>
    public sealed class ActionOutputsTests
    {
        static Game NewGame()
        {
            var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            typeof(Game).GetField("<Entities>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(game, new DataRegistry<GameEntity>());
            return game;
        }

        [Fact]
        public void Items_are_worked_out_again_for_another_character()
        {
            var action = new ActionRef { Entity = "MelvorBase:Fishing", Target = "MelvorBase:RawShrimp" };
            Game first = NewGame();
            List<Item> firsts = Catalog.Outputs(first, action);

            Assert.Same(firsts, Catalog.Outputs(first, action));
            Assert.NotSame(firsts, Catalog.Outputs(NewGame(), action));
        }
    }
}

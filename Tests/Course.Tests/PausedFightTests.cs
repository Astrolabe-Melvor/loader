using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Core.TickTimer;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Combat;
using Xunit;

namespace Astrolabe.Course.Tests
{
    /// <summary>
    /// Tests what a queue paused together with its fight does when that fight changes: unpausing it resumes the queue,
    /// while leaving it for something else does not. The fight is the game's own type, made empty but for the parts
    /// its Pause, Unpause and TryStop use, so its events come as they do in the game.
    /// </summary>
    public sealed class PausedFightTests
    {
        const string CombatId = "melvor2:Attack";

        readonly CombatActionComponent _fight = Empty<CombatActionComponent>();
        readonly Queue _queue = new("", _ => { });

        public PausedFightTests()
        {
            Player(_fight) = Character<PlayerComponent>();
            Enemy(_fight) = Character<EnemyComponent>();
            Areas(_fight) = Empty<CombatAreasComponent>();
            IsStarted(_fight) = true;
            FightAnother();

            var combat = Empty<CombatEntity>();
            Id(combat) = CombatId;
            Namespace(combat) = Empty<DataNamespace>();
            Action(combat) = _fight;
            var entities = new DataRegistry<GameEntity>();
            entities.RegisterObject(combat);
            var game = Empty<Game>();
            Entities(game) = entities;
            CurrentGame(_queue) = game;
            _fight.IsPausedChanged += (_, e) => _queue.FightPausedChanged(_fight, e.NewValue);

            _queue.State.Steps.Add(new Step
            {
                Action = new ActionRef { Entity = CombatId, Target = "melvor2:Harpy" },
                Goal = Goal.Times, Amount = 5, Begun = true,
            });
            _queue.State.Running = true;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Unpausing_the_fight_resumes_the_queue(bool pausedInCourse)
        {
            Pause(pausedInCourse);

            _fight.Unpause();

            Assert.True(_queue.State.Running);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Stopping_the_fight_for_another_action_leaves_the_queue_paused(bool pausedInCourse)
        {
            Pause(pausedInCourse);

            _fight.TryStop();   // what the game does to the running action when another starts

            Assert.False(_fight.IsPaused);
            Assert.False(_queue.State.Running);
            Assert.True(_queue.CanResume);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Unpausing_a_fight_with_another_monster_leaves_the_queue_paused(bool pausedInCourse)
        {
            Pause(pausedInCourse);

            FightAnother();   // picking a monster while paused swaps it and stays paused
            _fight.Unpause();

            Assert.False(_queue.State.Running);
            Assert.True(_queue.CanResume);
        }

        [Fact]
        public void A_later_fight_of_your_own_does_not_resume_the_queue()
        {
            Pause(true);
            IDescribedObject? monster = _fight.CurrentDescription;
            _fight.TryStop();

            IsStarted(_fight) = true;
            Description(_fight) = monster;
            _fight.Pause();
            _fight.Unpause();

            Assert.False(_queue.State.Running);
        }

        void Pause(bool inCourse)
        {
            if (inCourse) _queue.Pause(); else _fight.Pause();
            Assert.True(_fight.IsPaused);
            Assert.False(_queue.State.Running);
        }

        // An item stands in for the monster: making an Enemy calls into Godot.
        void FightAnother() => Description(_fight) = Empty<Item>();

        static T Character<T>() where T : CharacterComponent
        {
            var c = Empty<T>();
            TurnTimer(c) = Empty<TickTimer>();   // its constructor calls into Godot
            return c;
        }

        static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

        // The fields behind properties without a public setter.
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<TurnTimer>k__BackingField")]
        static extern ref TickTimer TurnTimer(CharacterComponent c);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Player>k__BackingField")]
        static extern ref PlayerComponent Player(CombatActionComponent c);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Enemy>k__BackingField")]
        static extern ref EnemyComponent Enemy(CombatActionComponent c);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Areas>k__BackingField")]
        static extern ref CombatAreasComponent Areas(CombatActionComponent c);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<IsStarted>k__BackingField")]
        static extern ref bool IsStarted(ActionComponent c);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_currentDescription")]
        static extern ref IDescribedObject? Description(ActionComponent c);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Id>k__BackingField")]
        static extern ref string Id(GameEntity e);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Namespace>k__BackingField")]
        static extern ref DataNamespace Namespace(GameEntity e);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Action>k__BackingField")]
        static extern ref CombatActionComponent Action(CombatEntity e);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Entities>k__BackingField")]
        static extern ref DataRegistry<GameEntity> Entities(Game g);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_game")]
        static extern ref Game? CurrentGame(Queue q);
    }
}

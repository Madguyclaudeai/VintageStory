using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Alchemy;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Trait = Magic.Alchemy.Trait;

namespace MagicTest
{
    /// <summary><c>/magictest potions</c>: brews over a fire and on a leyline tap's network, then drinks.</summary>
    public partial class MagicTestSystem
    {
        void Potions()
        {
            failed = passed = 0;
            const int cs = GlobalConstants.ChunkSize;
            int cx = (int)sapi.World.DefaultSpawnPosition.X / cs, cz = (int)sapi.World.DefaultSpawnPosition.Z / cs;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Later(500, Brewing) });
        }

        Item I(string code) => sapi.World.GetItem(new AssetLocation(code));

        void Brewing()
        {
            var acc = sapi.World.BlockAccessor;
            var cal = sapi.World.Calendar;
            var pos = sapi.World.DefaultSpawnPosition.AsBlockPos;
            pos.Y = sapi.WorldManager.MapSizeY - 60;
            int stone = sapi.World.GetBlock(new AssetLocation("game:rock-granite")).Id;
            for (int x = -4; x <= 4; x++) for (int z = -4; z <= 4; z++) acc.SetBlock(stone, pos.AddCopy(x, -2, z));
            var pit = pos.DownCopy();
            acc.SetBlock(sapi.World.GetBlock(new AssetLocation("game:firepit-cold")).Id, pit);
            acc.SetBlock(B("cauldron-empty").Id, pos);
            var pot = acc.GetBlockEntity(pos) as BlockEntityCauldron;
            var fake = new FakePlayer("brewer").In(sapi.World);
            string State() => acc.GetBlock(pos).Code.Path;
            string Info() { var text = new System.Text.StringBuilder(); pot.GetBlockInfo(fake.Player, text); return text.ToString(); }
            int Use(string code, int amount) { fake.Hand.Itemstack = code == null ? null : new ItemStack(I(code), amount); pot.OnInteract(fake.Player); return fake.Hand.Itemstack?.StackSize ?? 0; }

            Check("shards need water first", Use("magic:leyshard-fire", 8) == 8 && State() == "cauldron-empty");
            var bucket = sapi.World.GetBlock(new AssetLocation("game:woodbucket")) as BlockLiquidContainerBase;
            var full = new ItemStack(bucket);
            bucket.TryPutLiquid(full, new ItemStack(I("game:waterportion"), 1000), 10);
            fake.Hand.Itemstack = full;
            pot.OnInteract(fake.Player);
            Check("a bucket fills it with 4 litres", State() == "cauldron-plain" && Math.Abs(bucket.GetCurrentLitres(fake.Hand.Itemstack) - 6) < 0.01, bucket.GetCurrentLitres(fake.Hand.Itemstack));
            Check("the block entity outlives the change of look", acc.GetBlockEntity(pos) == pot);
            Check("it takes four shards of a kind", Use("magic:leyshard-fire", 8) == 4 && Use("magic:leyshard-fire", 8) == 8 && Use("magic:leyshard-life", 3) == 3);
            Check("two kinds, not three", Use("magic:leyshard-air", 4) == 0 && Use("magic:leyshard-life", 4) == 4);
            Check("and two colours of petals", Use("magic:glowpetal-teal", 5) == 3 && Use("magic:glowpetal-amber", 2) == 0 && Use("magic:glowpetal-ice", 2) == 2);
            fake.Given.Clear();
            Use(null, 0);
            Check("an empty hand takes everything back", string.Join(", ", fake.Given.Select(s => s.StackSize + " " + s.Collectible.Code.Path)) == "4 leyshard-fire, 4 leyshard-air, 2 glowpetal-amber, 2 glowpetal-teal", fake.Given.Count);
            Use("magic:leyshard-fire", 4); Use("magic:leyshard-air", 4); Use("magic:glowpetal-teal", 2);

            pot.Update(); cal.Add(5); pot.Update();
            Check("nothing brews in the cold", pot.Servings == 0 && Info().Contains("Cold"), Info().Trim().Replace("\n", " | "));
            var fire = acc.GetBlockEntity(pit) as BlockEntityFirepit;
            fire.fuelSlot.Itemstack = new ItemStack(I("game:firewood"), 4);
            fire.igniteFuel();
            // It notices the fire the next time it looks.
            cal.Add(0.01f); pot.Update();
            cal.Add(1); pot.Update();
            Check("half done after an hour over a fire", pot.Servings == 0 && Info().Contains("50%"), Info().Trim().Replace("\n", " | "));

            // Saved half way.
            var tree = new TreeAttribute();
            pot.ToTreeAttributes(tree);
            var copy = new BlockEntityCauldron { Pos = pos.Copy() };
            copy.CreateBehaviors(B("cauldron-plain"), sapi.World);
            copy.FromTreeAttributes(tree, sapi.World);
            var again = new TreeAttribute();
            copy.ToTreeAttributes(again);
            Check("a brew is saved", again.ToJsonToken() == tree.ToJsonToken());

            cal.Add(1.1f); pot.Update();
            Check("a brew with teal petals fills six vials", pot.Servings == 6 && State() == "cauldron-fire", Info().Trim());
            Check("a finished brew takes nothing more", Use("magic:leyshard-water", 4) == 4);
            fake.Given.Clear();
            Check("vials are filled", Use("magic:vial", 4) == 0 && fake.Given.Single().StackSize == 4 && pot.Servings == 2, fake.Given.FirstOrDefault()?.GetName());
            Check("the potion says what it is", fake.Given[0].GetName() == "Potion of hearth and feather" && ItemPotion.Of(fake.Given[0]).Strength == 0.7f, fake.Given[0].GetName());
            Check("the last vials empty it", Use("magic:vial", 5) == 3 && State() == "cauldron-empty");
            var back = new ItemStack(fake.Given[0].ToBytes()); back.ResolveBlockOrItem(sapi.World);
            Check("a potion is saved, and stacks with its like", back.Equals(sapi.World, fake.Given[1], GlobalConstants.IgnoredStackAttributes) && ItemPotion.Of(back).Effects.Length == 2);
            var plain = new ItemStack(I("magic:potion-shadow"));
            Check("a potion without a brew is the plain one", ItemPotion.Of(plain).Effects.SequenceEqual(new[] { 7 }) && plain.GetName() == "Dusk potion", plain.GetName());

            acc.SetBlock(0, pit);
            pot.Update();
            foreach (int e in Enumerable.Range(0, 8)) Check("there is a look for " + Aspects.Codes[e], B("cauldron-" + Aspects.Codes[e]) != null && I("magic:potion-" + Aspects.Codes[e]) != null);
            Check("other cauldron states drop an empty one", B("cauldron-fire").GetDrops(sapi.World, pos, null).Single().Collectible.Code.Path == "cauldron-empty");

            var animal = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(sapi.World.EntityTypes.First(e => e.Code.Path.StartsWith("bear")));
            animal.Pos.SetPos(pos.ToVec3d().Add(2.5, -1, 2.5));
            sapi.World.SpawnEntity(animal);
            Later(1500, () => OnTap(animal, pos));
        }

        /// <summary>A cauldron without a fire runs on energy. The rig stands on the nearest minor nexus.</summary>
        void OnTap(EntityAgent animal, BlockPos at)
        {
            Drinking(animal);
            var gen = sapi.ModLoader.GetModSystem<Magic.Worldgen.MagicWorldgen>();
            double x0 = at.X, z0 = at.Z;
            var n = gen.Planner.NexusesBetween(x0 - 9000, z0 - 9000, x0 + 9000, z0 + 9000).Where(k => k.Tier == NexusTier.Minor).OrderBy(k => (k.X - x0) * (k.X - x0) + (k.Z - z0) * (k.Z - z0)).First();
            const int cs = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority((int)n.X / cs - 1, (int)n.Z / cs - 1, (int)n.X / cs + 1, (int)n.Z / cs + 1, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Later(4000, () =>
            {
                var acc = sapi.World.BlockAccessor;
                var tap = new BlockPos((int)n.X, sapi.WorldManager.MapSizeY - 12, (int)n.Z, 0);
                acc.SetBlock(B("leycrystal-dim-fire").Id, tap.DownCopy());
                acc.SetBlock(B("leytap-steel").Id, tap);
                acc.SetBlock(B("leyconduit-none").Id, tap.EastCopy());
                acc.SetBlock(B("cauldron-empty").Id, tap.EastCopy(2));
                var pot = acc.GetBlockEntity(tap.EastCopy(2)) as BlockEntityCauldron;
                var fake = new FakePlayer("tapper").In(sapi.World);
                var bucket = sapi.World.GetBlock(new AssetLocation("game:woodbucket")) as BlockLiquidContainerBase;
                var full = new ItemStack(bucket);
                bucket.TryPutLiquid(full, new ItemStack(I("game:waterportion"), 1000), 10);
                fake.Hand.Itemstack = full; pot.OnInteract(fake.Player);
                Check("an idle cauldron draws nothing", pot.Demand == 0);
                fake.Hand.Itemstack = new ItemStack(I("magic:leyshard-water"), 4); pot.OnInteract(fake.Player);
                pot.Update();
                Check("ley energy heats it", pot.Demand == 60 && pot.Fed > 0.9, pot.Fed);
                sapi.World.Calendar.Add(2.3f); pot.Update();
                Check("and brews without a fire", pot.Servings == 4 && pot.Demand == 0, pot.Servings);
                Mod.Logger.Notification("Potion test: {0} passed, {1} failed", passed, failed);
            }) });
        }

        void Drinking(EntityAgent who)
        {
            who.GetBehavior<EntityBehaviorTaskAI>()?.TaskManager.StopTasks();
            var keeper = sapi.ModLoader.GetModSystem<PotionKeeper>();
            var health = who.GetBehavior<EntityBehaviorHealth>();
            PotionDesign P(string effects, Trait traits = Trait.None) => new PotionDesign(effects.Split(' ').Select(Aspects.IndexOf), traits);
            float Stat(string stat) => who.Stats.GetBlended(stat);
            float Hurt(EnumDamageType type, Entity by)
            {
                health.Health = health.MaxHealth;
                who.SetActivityRunning("invulnerable", 0);
                who.ReceiveDamage(new DamageSource { Source = by == null ? EnumDamageSource.Internal : EnumDamageSource.Entity, SourceEntity = by, Type = type }, 8);
                return health.MaxHealth - health.Health;
            }
            var enemy = sapi.World.ClassRegistry.CreateEntity(sapi.World.EntityTypes.First(e => e.Code.Path.StartsWith("wolf")));
            enemy.Pos.SetPos(who.Pos.XYZ);
            enemy.Initialize(sapi.World.EntityTypes.First(e => e.Code.Path.StartsWith("wolf")).Clone(), sapi, 0);
            float blow = Hurt(EnumDamageType.Injury, enemy), burn = Hurt(EnumDamageType.Fire, null);

            float walk = Stat("walkspeed");
            var vial = new DummySlot(ItemPotion.Make(sapi.World, P("air"), 2));
            vial.Itemstack.Item.OnHeldInteractStop(0.4f, vial, who, null, null);
            Check("a sip isn't enough", vial.StackSize == 2 && keeper.SecondsLeft(who, false) == 0);
            vial.Itemstack.Item.OnHeldInteractStop(1.2f, vial, who, null, null);
            Check("drinking works and uses one", vial.StackSize == 1 && Math.Abs(Stat("walkspeed") - walk - 0.15) < 0.001, Stat("walkspeed"));
            Check("it lasts 15 minutes", Math.Abs(keeper.SecondsLeft(who, false) - 900) < 2, keeper.SecondsLeft(who, false));

            keeper.Drink(who, P("earth", Trait.Strong));
            Check("the next potion takes its place", Math.Abs(Stat("walkspeed") - walk) < 0.001);
            float stone = Hurt(EnumDamageType.Injury, enemy);
            Check("a strong stone potion softens blows", Math.Abs(stone / blow - 0.625) < 0.01, stone + " instead of " + blow);

            keeper.Drink(who, P("fire frost", Trait.Clear | Trait.Lasting));
            float warm = Hurt(EnumDamageType.Fire, null);
            Check("a clear one works beside it", Math.Abs(Hurt(EnumDamageType.Injury, enemy) - stone) < 0.01 && Math.Abs(warm / burn - 0.72) < 0.01, warm + " instead of " + burn);
            Check("two effects are each weaker, and lasting ones last", Math.Abs(Stat("hungerrate") - 0.79) < 0.001 && keeper.SecondsLeft(who, true) > 1790, Stat("hungerrate"));

            // Gone and back: the state lives in the entity's saved data.
            var saved = who.WatchedAttributes.GetTreeAttribute(PotionKeeper.Tree).Clone();
            Check("what is left is saved", saved.GetTreeAttribute("main").GetDouble("left") > 890);

            keeper.Drink(who, P("water shadow"));
            var breath = who.GetBehavior<EntityBehaviorBreathe>();
            if (breath != null) breath.Oxygen = 100;
            keeper.Tick(1);
            Check("gills fill the lungs", breath != null && breath.Oxygen == breath.MaxOxygen, breath?.Oxygen);
            Check("dusk hides", Math.Abs(Stat("animalSeekingRange") - 0.72) < 0.001, Stat("animalSeekingRange"));

            keeper.Drink(who, P("life"));
            health.Health = 5;
            for (int i = 0; i < 60; i++) keeper.Tick(1);
            Check("mending heals 4 in a minute", Math.Abs(health.Health - 9) < 0.5, health.Health);
            keeper.Tick(2000);
            Check("everything wears off", keeper.SecondsLeft(who, false) == 0 && keeper.SecondsLeft(who, true) == 0 && Stat("hungerrate") == 1 && Math.Abs(Hurt(EnumDamageType.Injury, enemy) - blow) < 0.01);
            keeper.Drink(who, P("light", Trait.Shared));
            Check("night sight is known to the client's side", PotionKeeper.Power(who, Aspects.IndexOf("light")) == 1);
            who.Die(EnumDespawnReason.Death);
            keeper.Tick(1);
            Check("death ends it", PotionKeeper.Power(who, Aspects.IndexOf("light")) == 0);
        }
    }
}

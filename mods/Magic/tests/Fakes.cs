using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace MagicTest
{
    public delegate object Answer(object[] args);

    /// <summary>Stands in for a game interface: answers what the test sets up and hands everything else to the real thing, if there is one.</summary>
    public class Stub : DispatchProxy
    {
        object real;
        Dictionary<string, Answer> answers;

        /// <summary>IPlayer has internal members. Making a stub of one of the game's internal interfaces first gives the generated code access to them.</summary>
        static Stub()
        {
            var hidden = Array.Find(typeof(Cuboidi).GetInterfaces(), i => i.Name.StartsWith("ICuboid", StringComparison.Ordinal));
            typeof(DispatchProxy).GetMethod("Create", 2, Type.EmptyTypes).MakeGenericMethod(hidden, typeof(Stub)).Invoke(null, null);
        }

        public static T Make<T>(object real, Dictionary<string, Answer> answers) where T : class
        {
            var made = Create<T, Stub>();
            var stub = (Stub)(object)made;
            stub.real = real;
            stub.answers = answers;
            return made;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (answers.TryGetValue(method.Name, out var answer)) return answer(args);
            if (real != null)
            {
                try { return method.Invoke(real, args); }
                catch (TargetInvocationException e) { throw e.InnerException; }
            }
            return method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }

    /// <summary>A player who exists only for the mod: collects the messages and items they are given.</summary>
    public class FakePlayer
    {
        public readonly List<string> Messages = new List<string>();
        public readonly List<ItemStack> Given = new List<ItemStack>();
        public readonly DummySlot Hand = new DummySlot();
        public readonly EntityPlayer Entity = new EntityPlayer();
        public readonly IServerPlayer Player;
        public List<InventoryBase> Bags = new List<InventoryBase>();
        /// <summary>0 is a visitor who may do nothing special.</summary>
        public int Level = 99999;
        public PlayerGroupMembership[] Groups = Array.Empty<PlayerGroupMembership>();

        public FakePlayer(string name)
        {
            var inventory = Stub.Make<IPlayerInventoryManager>(null, new Dictionary<string, Answer>
            {
                ["get_ActiveHotbarSlot"] = _ => Hand,
                ["get_InventoriesOrdered"] = _ => Bags,
                ["TryGiveItemstack"] = a => { Given.Add((ItemStack)a[0]); return true; }
            });
            var mode = Stub.Make<IWorldPlayerData>(null, new Dictionary<string, Answer> { ["get_CurrentGameMode"] = _ => EnumGameMode.Survival });
            var role = Stub.Make<IPlayerRole>(null, new Dictionary<string, Answer> { ["get_PrivilegeLevel"] = _ => Level, ["get_Code"] = _ => "admin" });
            Entity.WatchedAttributes.SetString("playerUID", "test-" + name);
            Player = Stub.Make<IServerPlayer>(null, new Dictionary<string, Answer>
            {
                ["get_PlayerUID"] = _ => "test-" + name,
                ["get_PlayerName"] = _ => name,
                ["HasPrivilege"] = a => Level > 0 || !((string)a[0]).Contains("everywhere"),
                ["get_Role"] = _ => role,
                ["get_LanguageCode"] = _ => "en",
                ["get_Groups"] = _ => Groups,
                ["GetGroups"] = _ => Groups,
                ["get_ConnectionState"] = _ => EnumClientState.Playing,
                ["get_WorldData"] = _ => mode,
                ["get_Entity"] = _ => Entity,
                ["get_InventoryManager"] = _ => inventory,
                ["SendMessage"] = a => { foreach (var x in a) if (x is string s) { Messages.Add(s); break; } return null; }
            });
        }

        /// <summary>Lets the entity find its player, as the game's own code does.</summary>
        public FakePlayer In(IWorldAccessor world)
        {
            Entity.World = Stub.Make<IServerWorldAccessor>(world, new Dictionary<string, Answer> { ["PlayerByUid"] = _ => Player });
            return this;
        }

        public void InGroup(int uid) => Groups = new[] { new PlayerGroupMembership { GroupUid = uid, Level = EnumPlayerGroupMemberShip.Member } };

        /// <summary>All messages since the last call.</summary>
        public string Heard()
        {
            string text = string.Join("\n", Messages);
            Messages.Clear();
            return text;
        }
    }
}

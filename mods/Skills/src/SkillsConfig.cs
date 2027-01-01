using ProtoBuf;

namespace Skills
{
    /// <summary>ModConfig/skills.json on the server. Clients get a copy when they join.</summary>
    [ProtoContract(SkipConstructor = true)]
    public class SkillsConfig
    {
        /// <summary>General experience earned on top, as a share of the skill's experience.</summary>
        [ProtoMember(1)] public double GeneralShare = 0.2;
        /// <summary>Extra experience for making or doing something for the first time, as a multiple of its normal amount.</summary>
        [ProtoMember(2)] public double FirstTimeBonus = 2;
        /// <summary>Repeating one thing never earns less than this share of its normal experience.</summary>
        [ProtoMember(3)] public double RepeatFloor = 0.2;
        /// <summary>How quickly a repeated task becomes worth full experience again: 1 means one full allowance per game day.</summary>
        [ProtoMember(4)] public double RepeatRecovery = 1;
        /// <summary>Extra experience in the skills that fit the player's class.</summary>
        [ProtoMember(5)] public double ClassBonus = 0.25;
        /// <summary>Share of the spent experience returned when unlearning a skill's perks.</summary>
        [ProtoMember(6)] public double RefundShare = 1;
        /// <summary>Multiplies all experience.</summary>
        [ProtoMember(7)] public double XpRate = 1;
    }

    /// <summary>ModConfig/skills-client.json.</summary>
    public class SkillsClientConfig
    {
        public bool ShowXpGains = true;
        public bool ShowPerkReady = true;
    }
}

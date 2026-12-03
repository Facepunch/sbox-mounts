using GoldSrc.HalfLife;

namespace GoldSrc.BlueShift;

[Title( "Dr. Rosenberg" ), Category( "Blue Shift" )]
[NpcDefinition( "monster_rosenberg", "scientist", MonsterClass.HumanPassive, 20, 16, 72, 105,
	Mount = "bshift", Gibs = GibSet.Human, Blood = Npc.BloodColor.Red )]
public sealed class Rosenberg : Scientist
{
	internal override string SentencePrefix => "RO";
	internal override float VoicePitch => 1;

	internal override NpcSounds Sounds { get; } = new( "!RO_IDLE", "!RO_FEAR", "rosenberg/ro_pain", null,
		Follow: "!RO_OK", Wait: "!RO_WAIT" );
}

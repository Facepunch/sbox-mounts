using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Faceless (Valve)" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_facelessv", "twisterv", MonsterClass.AlienMonster, 40, 4, 72, 159.26f,
	Mount = "cof", Attack = NpcAttack.Melee, Damage = 7, Range = 64, Blood = Npc.BloodColor.Red )]
public sealed class FacelessValve : RushingMeleeNpc
{
	internal override string ChaseSequence => "walk";
	internal override string SwingSounds => "faceless/fist_miss";
	internal override string HitSounds => "faceless/fist_strike";
	internal override string StrikeVoice => "faceless/faceless_attack";
	internal override float VoicePitch => Game.Random.Int( 95, 104 ) / 100f;
	internal override NpcSounds Sounds { get; } = new( Alert: "faceless/faceless_alert", Pain: "faceless/faceless_pain" );

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		if ( HitStudioModel( hit.DamageInfo ) && HitGroups( hit.DamageInfo ).Has( "hitgroup_1" ) )
		{
			hit.AcceptedDamage = 0;
			ArmorRicochet.Show( hit.DamageInfo.Position, 1 );
			EmitSound( "faster/faster_headhit", WorldPosition, pitch: VoicePitch );
			return;
		}
		base.ModifyDamage( hit );
	}

	internal override void PainSound()
	{
		if ( Game.Random.Int( 0, 5 ) < 2 ) EmitSound( Sounds.Pain, WorldPosition, pitch: VoicePitch, speaker: this );
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		var origin = Renderer?.GetAttachment( "attachment1" )?.Position ?? EyePosition;
		var velocity = GetVelocity( GameObject ) + WorldRotation.Forward * 50 + WorldRotation.Right * 10;
		ValvePickup.Drop( origin, Rotation.FromYaw( WorldRotation.Angles().yaw ), velocity );
		base.OnDeath( death );
	}
}

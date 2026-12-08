using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Sewer Boss" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_sewerboss", "sewer_boss", MonsterClass.AlienMonster, 130, 4, 100, 56.61f,
	Mount = "cof", Attack = NpcAttack.Melee, Damage = 100, Range = 64, Blood = Npc.BloodColor.Red )]
public sealed class SewerBoss : CryOfFearMeleeNpc
{
	const int ShockDamage = 1 << 8;
	const float ShockDuration = 2.5f;
	const float StrikeReach = 70;
	const string ShockSequence = "electrocute";

	TimeUntil _shockEnds;

	internal override IEnumerable<StudioSequence> ExtraSequences => [..base.ExtraSequences, Find( ShockSequence )];

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	internal override void OnEnemySpotted( GameObject target ) =>
		PlayVoice( $"slower/slower_alert{Game.Random.Int( 1, 3 )}0.wav" );

	internal override void PainSound()
	{
		if ( Game.Random.Int( 0, 5 ) < 2 )
			PlayVoice( $"slower/slower_pain{Game.Random.Int( 1, 2 )}.wav" );
	}

	void PlayVoice( string sample ) =>
		EmitSound( sample, WorldPosition, pitch: Game.Random.Int( 95, 104 ) / 100f, speaker: this, attenuation: 0.8f );

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		var shock = hit.DamageInfo is Maps.EntityDamage mapHit ? mapHit.Types == ShockDamage : hit.DamageInfo.Tags.Has( "shock" );
		hit.Cancelled = !shock;
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		if ( hit.AcceptedDamage <= 0 || Health <= 0 || Find( ShockSequence ) is not { } shock ) return;
		Movement?.Stop();
		_shockEnds = ShockDuration;
		PlayAction( shock );
	}

	protected override void Think()
	{
		if ( Action == ShockSequence && _shockEnds > 0 ) return;
		base.Think();
	}

	internal override void HandleActionEvent( int id )
	{
		if ( id != 1 ) return;
		var ray = new Ray( HullCenter, WorldRotation.Forward );
		var victim = TraceMelee( ray, StrikeReach, Definition.Damage, "club", out var contact, "nevergib", useHitboxes: false );
		if ( victim?.GameObject.GetComponent<PlayerController>() is { } player )
			PunchPlayer( player, -WorldRotation.Forward * 100, new Angles( -15, 60, 60 ) );
		else if ( victim is Sandbox.Npcs.BaseNpc )
			PushVictim( victim, -WorldRotation.Forward * 100 );

		var sample = !contact ? "mace_swing"
			: victim.IsValid() && ClassOf( victim.GameObject ) is not (MonsterClass.None or MonsterClass.Machine) ? "mace_hitflesh"
			: "mace_hitwall";
		EmitSound( $"boss/sewer/{sample}.wav", WorldPosition, attenuation: 0.8f );
		if ( Game.Random.Int( 0, 1 ) == 1 ) PlayVoice( $"slower/slower_attack{Game.Random.Int( 1, 2 )}.wav" );
	}
}

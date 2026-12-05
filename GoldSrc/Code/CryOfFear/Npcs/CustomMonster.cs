using System;
using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Custom Monster" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_custom", "slower", MonsterClass.AlienMonster, 40, 4, 72, 96,
	Mount = "cof", ShowInSpawnMenu = false, Attack = NpcAttack.Melee, Range = 64, Blood = Npc.BloodColor.Red )]
public sealed class CustomMonster : CryOfFearMeleeNpc
{
	const float StrikeReach = 55;
	const int SecondaryMelee = 31;
	const int MapDamageFlag = 1 << 26;

	[Property, Hide] public Vector3 StrikeDamage { get; set; }
	[Property, Hide] public int DamageFilter { get; set; }
	[Property, Hide] public string[] AttackSamples { get; set; } = [];
	[Property, Hide] public string[] AlertSamples { get; set; } = [];
	[Property, Hide] public string[] PainSamples { get; set; } = [];
	[Property, Hide] public string[] DeathSamples { get; set; } = [];
	[Property, Hide] public string[] BodyHitSamples { get; set; } = [];
	[Property, Hide] public string[] WallHitSamples { get; set; } = [];
	[Property, Hide] public string[] MissSamples { get; set; } = [];

	[Sync( SyncFlags.FromHost )] string Gait { get; set; }
	TimeUntil _nextFlinch;

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		StrikeDamage = new Vector3( entity.GetInt( "iuser1" ), entity.GetInt( "iuser2" ), entity.GetInt( "iuser3" ) );
		DamageFilter = (int)entity.GetFloat( "fuser1" );
		AttackSamples = ReadPair( entity, "attacksound" );
		AlertSamples = ReadPair( entity, "alertsound" );
		PainSamples = ReadPair( entity, "painsound" );
		DeathSamples = ReadPair( entity, "deathsound" );
		BodyHitSamples = ReadPair( entity, "attackhitsound" );
		WallHitSamples = ReadPair( entity, "attackhitwallsound" );
		MissSamples = ReadPair( entity, "attackmisssound" );
	}

	static string[] ReadPair( Bsp.Entity entity, string key ) =>
		[entity.GetString( key + "1" ) ?? "", entity.GetString( key + "2" ) ?? ""];

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	internal override IEnumerable<StudioSequence> ExtraSequences =>
		[..base.ExtraSequences, ..Activities( SecondaryMelee ), ..Activities( Walk ), ..Activities( Run )];

	internal override StudioSequence SelectMeleeSequence( GameObject target )
	{
		var grounded = target.GetComponent<PlayerController>()?.IsOnGround
			?? target.GetComponent<Sandbox.Npcs.BaseNpc>()?.IsOnGround ?? true;
		return (grounded ? null : WeightedActivity( SecondaryMelee )) ?? base.SelectMeleeSequence( target );
	}

	internal override StudioSequence MovementSequence( float speed ) =>
		speed > 12 ? Find( Gait ) ?? base.MovementSequence( speed ) : null;

	internal override bool Pursue( Vector3 goal )
	{
		var gait = Find( Gait ) ?? WeightedActivity( Run ) ?? WeightedActivity( Walk );
		Gait = gait?.Name;
		var pace = gait is { GroundSpeed: > 0 } ? gait.GroundSpeed / Definition.Speed : 1;
		return MoveToward( goal, AttackRange * 0.5f, pace );
	}

	internal override void IdleMovement()
	{
		Gait = null;
		base.IdleMovement();
	}

	internal override void BeginAttack( GameObject target )
	{
		base.BeginAttack( target );
		if ( Action is not null ) Gait = null;
	}

	internal override void OnEnemySpotted( GameObject target ) => PlayVoice( AlertSamples );
	internal override void PainSound()
	{
		if ( Game.Random.Int( 0, 5 ) < 2 ) PlayVoice( PainSamples );
	}

	internal override void DeathSound() => PlayVoice( DeathSamples );

	void PlayVoice( string[] samples ) =>
		EmitSound( Pick( samples ), WorldPosition, pitch: Game.Random.Int( 95, 104 ) / 100f, speaker: this, attenuation: 0.8f );

	static string Pick( string[] samples ) => samples.Length == 0 ? null : samples[Game.Random.Int( 0, samples.Length - 1 )];

	internal override void HandleActionEvent( int id )
	{
		var damage = id switch
		{
			1 => StrikeDamage.x,
			2 => StrikeDamage.y,
			3 => StrikeDamage.z,
			_ => -1
		};
		if ( damage < 0 ) return;

		var ray = new Ray( HullCenter, WorldRotation.Forward );
		var victim = TraceMelee( ray, StrikeReach, damage, "slash", out var contact, useHitboxes: false );
		if ( victim?.GameObject.GetComponent<PlayerController>() is { } player )
			PunchPlayer( player, -WorldRotation.Right * 100, new Angles( 5, 0, -18 ) );
		else if ( victim is Sandbox.Npcs.BaseNpc )
			PushVictim( victim, -WorldRotation.Right * 100 );

		var samples = !contact ? MissSamples
			: victim.IsValid() && ClassOf( victim.GameObject ) is not (MonsterClass.None or MonsterClass.Machine) ? BodyHitSamples
			: WallHitSamples;
		EmitSound( Pick( samples ), WorldPosition, attenuation: 0.8f );
		if ( Game.Random.Int( 0, 1 ) == 1 ) PlayVoice( AttackSamples );
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		var info = hit.DamageInfo;
		var bullet = info.Tags.Has( "bullet" );
		if ( bullet ) ApplyBulletPush( info, hit.AcceptedDamage );
		if ( (DamageFilter == 2 && bullet) || (DamageFilter == 1 && info is Maps.EntityDamage mapHit && (mapHit.Types & MapDamageFlag) != 0) )
		{
			hit.Cancelled = true;
			return;
		}

		base.ModifyDamage( hit );
		if ( bullet ) hit.AcceptedDamage *= 0.3f;
	}

	void ApplyBulletPush( DamageInfo info, float damage )
	{
		if ( damage <= 0 || GetComponent<Rigidbody>() is not { } body ) return;
		var inflictor = info.Weapon.IsValid() ? info.Weapon : info.Attacker;
		var source = inflictor.IsValid() ? inflictor.GetBounds().Center : info.Origin;
		var direction = (WorldPosition - source).Normal;
		if ( direction.IsNearlyZero() ) return;
		var width = Definition.Radius * 2;
		var force = MathF.Min( damage * (32 * 32 * 72) / (width * width * Definition.Height) * 5, 1000 );
		Launch( body.Velocity + direction * force );
	}

	internal override StudioSequence SelectFlinch( Component.IDamageable.DamageEvent hit )
	{
		if ( hit.AcceptedDamage <= 0 || _nextFlinch > 0 || SmallFlinch( hit.DamageInfo ) is not { } flinch ) return null;
		if ( Action is not null && Find( Action )?.Description.Activity is not (Melee or SecondaryMelee) ) return null;
		_nextFlinch = 2;
		return flinch;
	}
}

using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.BrutalHalfLife;

[Title( "Zombie" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_zombie", "zombie", MonsterClass.AlienMonster, 70, 16, 72, 90.7f, Mount = "bhl",
	Attack = NpcAttack.Melee, Damage = 20, Range = 40, Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class BrutalZombie : VoicedNpc
{
	const float BulletDamageScale = 0.3f;
	TimeUntil _nextFlinch;

	internal override NpcSounds Sounds { get; } = new( "zombie/zo_idle", "zombie/zo_alert", "zombie/zo_pain", null,
		"zombie/zo_attack", "zombie/claw_strike" );
	internal override float VoicePitch => Game.Random.Int( 95, 104 ) * 0.01f;
	internal override IEnumerable<StudioSequence> ExtraSequences => Activities( Melee ).Append( Find( "attack3" ) );

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	internal override void IdleMovement()
	{
		if ( Movement?.MoveTarget.HasValue == true ) Movement.Stop();
	}

	void Call( string sample ) => EmitSound( sample, WorldPosition, pitch: VoicePitch, speaker: this );

	internal override void OnEnemySpotted( GameObject target ) => Call( Sounds.Alert );
	internal override void IdleSound() => Call( Sounds.Idle );

	internal override void PainSound()
	{
		if ( Game.Random.Int( 0, 5 ) < 2 || Game.Random.Int( 0, 5 ) < 2 ) Call( Sounds.Pain );
	}

	internal override bool InAttackRange( GameObject target, Vector3 aim ) =>
		WorldPosition.DistanceSquared( target.WorldPosition ) <= AttackRange * AttackRange;

	internal override void BeginAttack( GameObject target )
	{
		if ( Find( "attack1" ) is null ) return;
		var direction = (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		if ( !direction.IsNearlyZero() && WorldRotation.Forward.Dot( direction ) < 0.7f ) return;
		if ( target.GetComponent<BaseNpc>() is { IsOnGround: false } || target.GetComponent<PlayerController>() is { IsOnGround: false } ) return;

		// v3 selects attack3 when both arm bodygroups are over 1.
		var alternate = Renderer.GetBodyGroup( "leftarm" ) > 1 && Renderer.GetBodyGroup( "rightarm" ) > 1;
		if ( (alternate ? Find( "attack3" ) : WeightedActivity( Melee )) is { } attack ) PlayAction( attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || Health <= 0 || !LastHostile.IsValid() ) return;
		if ( Action is null )
		{
			if ( !InAttackRange( LastHostile, LastHostile.WorldPosition ) ) return;
		}
		else if ( Action != "attack3" && Find( Action )?.Description.Activity != Melee ) return;

		var direction = (LastHostile.WorldPosition - WorldPosition).WithZ( 0 );
		if ( direction.IsNearlyZero() ) return;
		var facing = Rotation.LookAt( direction.Normal );
		var remaining = WorldRotation.Distance( facing );
		if ( remaining > 0.01f )
			WorldRotation = Rotation.Slerp( WorldRotation, facing, System.MathF.Min( 1, 240 * Time.Delta / remaining ) );
	}

	internal override StudioSequence SelectFlinch( Component.IDamageable.DamageEvent damage )
	{
		var attacking = Action == "attack3" || Find( Action )?.Description.Activity == Melee;
		if ( Action is not null && (!attacking || _nextFlinch > 0) ) return null;
		var flinch = SmallFlinch( damage.DamageInfo );
		if ( flinch is not null ) _nextFlinch = 2;
		return flinch;
	}

	internal override void HandleActionEvent( int id )
	{
		if ( id is < 1 or > 3 ) return;
		var alternate = Action == "attack3";
		var damage = id == 3 ? (alternate ? 40f / 3 : 40) : Definition.Damage;
		var victim = TraceClaw( 70, damage, "slash", VoicePitch );
		var push = alternate ? -WorldRotation.Forward * 20
			: (id == 3 ? -WorldRotation.Forward : id == 2 ? WorldRotation.Right : -WorldRotation.Right) * 100;
		if ( victim.IsValid() && victim.GameObject.GetComponent<PlayerController>() is { } player )
			PunchPlayer( player, push, new Angles( alternate ? 4 : id == 3 ? 10 : 5, 0, id == 1 ? -18 : id == 2 ? 18 : 0 ) );
		else if ( victim.IsValid() ) PushVictim( victim, push );

		if ( Game.Random.Int( 0, 99 ) < 40 ) Call( Sounds.Attack );
	}

	static bool IsPlainBullet( DamageInfo info ) => info.Tags.Has( "bullet" ) && info.Tags.TryGetAll().All( tag =>
		tag is "bullet" or "head" or "studio_hitbox" || tag.StartsWith( "hitgroup_", System.StringComparison.Ordinal ) );

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		base.ModifyDamage( damage );
		if ( IsPlainBullet( damage.DamageInfo ) ) damage.AcceptedDamage *= BulletDamageScale;
	}

	internal override void ShowWound( Component.IDamageable.DamageEvent hit )
	{
		var amount = IsPlainBullet( hit.DamageInfo ) ? hit.AcceptedDamage / BulletDamageScale : hit.AcceptedDamage;
		BloodEffects.Wound( GameObject, Definition.Blood, hit.DamageInfo, amount, Definition.Mount );
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		var info = damage.DamageInfo;
		if ( damage.AcceptedDamage <= 0 || !IsPlainBullet( info ) ) return;
		var force = System.MathF.Min( damage.AcceptedDamage / BulletDamageScale * 5, 1000 );
		var inflictor = info.Weapon.IsValid() ? info.Weapon : damage.Instigator;
		var origin = inflictor.IsValid() ? inflictor.GetBounds().Center : info.Origin;
		PushVictim( this, (WorldPosition - origin).Normal * force );
	}
}

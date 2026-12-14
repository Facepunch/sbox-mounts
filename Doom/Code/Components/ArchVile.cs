using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Doom;

public sealed class ArchVile : Beast
{
	[Property] public float Reach { get; set; }
	[Property] public SoundEvent RaiseSound { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil healing { get; set; }
	private TimeUntil search;
	internal bool Busy => PainUntil > 0 || healing > 0;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || Busy || Health <= 0 || search > 0 || ActiveSchedule is not CombatEngageSchedule ) return;
		search = 4f / 35;
		if ( AttackStarted is { } elapsed && elapsed < 94f / 35 ) return;
		var next = WorldPosition + WorldRotation.Forward * (Movement.RunSpeed / 35f);
		foreach ( var corpse in Scene.GetAllComponents<Corpse>() )
		{
			if ( corpse.GetComponent<BoxCollider>() is not { } hull ) continue;
			var nearest = hull.GetWorldBounds().ClosestPoint( next );
			if ( next.DistanceSquared( nearest ) > Reach * Reach || !corpse.TryRaise( this ) ) continue;
			var delta = (corpse.WorldPosition - WorldPosition).WithZ( 0 );
			if ( delta.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( delta.Normal );
			healing = 30f / 35;
			break;
		}
	}
	internal Vector3 AimPoint( GameObject target ) => CalculateAimPoint( target );
	protected override int PainTics => 10;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 16;
		if ( healing > 0 ) return 17 + System.Math.Clamp( (int)((30f / 35 - healing) * 35) / 10, 0, 2 );
		if ( AttackStarted is { } elapsed && elapsed < 94f / 35 )
		{
			int attack = (int)(elapsed * 35);
			return attack < 10 ? 6 : System.Math.Min( 15, 7 + (attack - 10) / 8 );
		}
		return moving ? tic / 4 % 6 : tic / 10 % 2;
	}
}

public sealed class FlameAttack : MonsterAttack
{
	internal static readonly ThingType Flame = new( -17, "arch_vile_fire", ThingCategory.Effect, "FIRE",
		"ABABCBCBCDCDCDEDEDEFEFEFGHGHGH", 2, Flags: ThingTypeFlags.Bright );
	[Property] public string FirePath { get; set; }
	[Property] public SoundEvent IgniteSound { get; set; }
	[Property] public SoundEvent CrackleSound { get; set; }
	[Property] public SoundEvent BlastSound { get; set; }
	[Property] public float UnitScale { get; set; }
	private GameObject target, fire;
	private int lastTic;

	public override void PrimaryAttack()
	{
		if ( !Networking.IsHost || Holder is not ArchVile { Health: > 0 } vile || vile.Busy ) return;
		target = vile.Enemy;
		if ( !target.IsValid() ) return;
		vile.AttackStarted = 0;
		lastTic = -1;
		MapAudio.Play( AttackSound, vile.WorldPosition );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !target.IsValid() || Holder is not ArchVile { Health: > 0, AttackStarted: { } elapsed } vile ) return;
		int tic = (int)(elapsed * 35);
		if ( tic < 10 || tic / 2 == lastTic / 2 ) return;
		var visible = !Scene.Trace.Ray( vile.EyePosition, vile.AimPoint( target ) )
			.IgnoreGameObjectHierarchy( vile.GameObject ).IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger" ).Run().Hit;
		var point = target.WorldPosition + target.WorldRotation.Forward * (24 * UnitScale);
		if ( lastTic < 10 && FirePath is not null && GameObject.GetPrefab( FirePath ) is { } prefab )
		{
			fire = prefab.Clone( point );
			if ( Networking.IsActive ) fire.NetworkSpawn();
			MapAudio.Play( IgniteSound, point );
		}
		if ( fire.IsValid() )
		{
			if ( visible ) fire.WorldPosition = point;
			if ( lastTic < 18 && tic >= 18 || lastTic < 46 && tic >= 46 ) MapAudio.Play( CrackleSound, fire.WorldPosition );
		}
		lastTic = tic;
		if ( tic < 66 ) return;
		var victim = target;
		target = null;
		if ( !visible ) return;
		MapAudio.Play( BlastSound, vile.WorldPosition );
		var direction = (victim.WorldPosition - vile.WorldPosition).WithZ( 0 ).Normal;
		point = victim.WorldPosition - direction * (24 * UnitScale);
		var damage = new DamageInfo { Attacker = vile.GameObject, Weapon = GameObject, Position = victim.WorldPosition, Origin = vile.WorldPosition, Damage = 20 };
		if ( victim.GetComponent<Rigidbody>() is { } body )
		{
			var velocity = body.Velocity.WithZ( 350 * UnitScale );
			if ( victim.GetComponent<BaseNpc>() is { } npc ) npc.Launch( velocity );
			else body.Velocity = velocity;
		}
		victim.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		if ( !fire.IsValid() ) return;
		fire.WorldPosition = point;
		damage.Damage = 70;
		damage.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( point, 70 * UnitScale ), damage, 0, ignore: fire );
	}
}

using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace Doom;

public sealed class LostSoul : Beast
{
	[Property] public float ChargeSpeed { get; set; }
	[Property] public SoundEvent ChargeSound { get; set; }
	protected override int PainTics => 6;
	protected override float CorpseLifetime => 36f / 35;
	private Vector3 velocity;
	private GameObject target;

	internal void WindUp( GameObject enemy )
	{
		if ( AttackStarted.HasValue || PainUntil > 0 || !enemy.IsValid() ) return;
		AttackStarted = 0;
		target = enemy;
	}

	internal void Charge( GameObject enemy )
	{
		if ( !Networking.IsHost || !enemy.IsValid() || Health <= 0 ) return;
		var delta = enemy.GetBounds().Center - WorldPosition;
		var horizontal = PartialInvisibility.Scatter( enemy, delta.WithZ( 0 ), 360f / 2048 );
		velocity = (horizontal.Normal * ChargeSpeed).WithZ( delta.z * ChargeSpeed / System.MathF.Max( horizontal.Length, ChargeSpeed / 35 ) );
		if ( horizontal.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( horizontal.Normal );
		AttackStarted = 10f / 35;
		target = null;
		if ( ChargeSound is not null ) MapAudio.Play( ChargeSound, WorldPosition );
	}

	internal bool AdvanceCharge()
	{
		if ( !Networking.IsHost || AttackStarted is not { } elapsed || Health <= 0 ) return false;
		if ( velocity.LengthSquared == 0 )
		{
			if ( elapsed < 10f / 35 ) return true;
			if ( !target.IsValid() ) { StopCharge(); return false; }
			Charge( target );
		}

		var hull = GetComponent<BoxCollider>();
		if ( !hull.IsValid() ) { StopCharge(); return false; }
		var hit = Scene.Trace.Box( hull.LocalBounds.Grow( -0.1f ), WorldPosition, WorldPosition + velocity * Time.Delta )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.StartedSolid ) WorldPosition = hit.EndPosition;
		if ( !hit.Hit && !hit.StartedSolid ) return true;
		StopCharge();
		if ( hit.GameObject.IsValid() ) hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo
		{
			Attacker = GameObject, Weapon = GameObject, Origin = WorldPosition, Position = hit.HitPosition, Damage = 3 * Game.Random.Int( 1, 8 )
		} );
		return true;
	}

	protected override void OnPain() => StopCharge();

	private void StopCharge()
	{
		AttackStarted = null;
		velocity = default;
		target = null;
	}

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 4;
		if ( AttackStarted is { } elapsed )
		{
			int attack = (int)(elapsed * 35);
			return attack < 10 ? 2 : 3 - (attack - 10) / 4 % 2;
		}
		return tic / (moving ? 6 : 10) % 2;
	}
}

public sealed class LostSoulFlight : FlyingLayer
{
	protected override void OnUpdate()
	{
		if ( Npc is LostSoul soul && soul.AdvanceCharge() ) return;
		base.OnUpdate();
	}
}

public sealed class SkullCharge : MonsterAttack
{
	public override void PrimaryAttack()
	{
		if ( Networking.IsHost && Holder is LostSoul soul && soul.ActiveSchedule is CombatEngageSchedule fight )
			soul.WindUp( fight.Target );
	}
}

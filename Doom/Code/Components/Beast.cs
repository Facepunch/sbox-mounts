using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Doom;

public abstract class Beast : Monster
{
	[Sync( SyncFlags.FromHost )] internal TimeSince? AttackStarted { get; set; }
	internal Ray AimAt( GameObject target, Ray fallback ) => target.IsValid()
		? new Ray( fallback.Position, (CalculateAimPoint( target ) - fallback.Position).Normal ) : fallback;

	protected virtual int WalkTics => 4;
	protected virtual int AttackTics => 24;
	protected override int PainTics => 4;
	protected override void OnPain() => AttackStarted = null;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 7;
		if ( AttackStarted is { } elapsed && elapsed < AttackTics / 35f )
			return elapsed < 8f / 35 ? 4 : elapsed < 16f / 35 ? 5 : 6;
		return moving ? tic / WalkTics % 4 : tic / 10 % 2;
	}
}

public sealed class BiteNavigation : NavigationLayer
{
	public override void MoveTo( Vector3 target, float stopDistance = 10f, float? speed = null, GameObject faceTarget = null )
	{
		// Close to within one body radius of the target's bounds before biting.
		if ( faceTarget.IsValid() ) stopDistance = System.Math.Min( stopDistance, Agent.Radius );
		base.MoveTo( target, stopDistance, speed, faceTarget );
	}
}

public class Demon : Beast { }
public sealed class Spectre : Demon { }

public sealed class Cacodemon : Beast
{
	protected override int PainTics => 12;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return PainUntil > 6f / 35 ? 4 : 5;
		return AttackStarted is { } elapsed && elapsed < 15f / 35 ? 1 + (int)(elapsed * 35) / 5 : 0;
	}
}

public abstract class FloorBoss : Beast
{
	[Property] public int ActorId { get; set; }
	protected abstract int DeathTics { get; }
	[Property] public BossFloor BossFloor { get; set; }

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		if ( BossFloor.IsValid() ) BossFloor.BossDied( DeathTics, ActorId );
		base.OnDeath( death );
	}

}

public sealed class Baron : FloorBoss
{
	protected override int DeathTics => 48;
	protected override int WalkTics => 6;
}

public sealed class Imp : Beast
{
	protected override int WalkTics => 6;
	protected override int AttackTics => 22;
}

public sealed class BeastAttack : MonsterAttack
{
	[Property] public string ProjectilePath { get; set; }
	[Property] public SoundEvent ClawSound { get; set; }
	[Property] public int DamageStep { get; set; }
	[Property] public int DamageRolls { get; set; }
	[Property] public int StrikeTic { get; set; }
	[Property] public float MuzzleHeight { get; set; }
	private GameObject target;
	private bool pending;

	public override Transform GetMuzzleTransform() => ProjectilePath is not null && Holder is Beast beast
		? new Transform( beast.WorldPosition + Vector3.Up * MuzzleHeight, beast.WorldRotation )
		: base.GetMuzzleTransform();

	public override void PrimaryAttack()
	{
		if ( !Networking.IsHost || Holder is not Beast beast ) return;
		target = beast.Enemy;
		beast.AttackStarted = 0;
		pending = true;
		if ( AttackSound is not null ) MapAudio.Play( AttackSound, beast.WorldPosition );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !pending ) return;
		if ( Holder is Beast beast && beast.Health > 0 && beast.AttackStarted is { } elapsed )
		{
			if ( elapsed < StrikeTic / 35f ) return;
			var ray = beast.AimAt( target, AimRay );
			var hit = DamageRolls > 0 ? BulletTrace( ray, Ballistics.Range, 0 ).Run() : default;
			if ( hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is not null )
			{
				if ( ClawSound is not null ) MapAudio.Play( ClawSound, beast.WorldPosition );
				ShootBullet( hit, Game.Random.Int( 1, DamageRolls ) * DamageStep, 0, hitboxTags: false );
			}
			else if ( ProjectilePath is not null )
				Projectile.Launch( ProjectilePath, beast.GameObject, ray, target );
		}
		pending = false;
		target = null;
	}
}

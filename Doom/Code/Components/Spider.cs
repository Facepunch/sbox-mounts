using Sandbox.Npcs.Schedules;

namespace Doom;

public abstract class Spider : FloorBoss
{
	protected override int PainTics => 6;
	[Sync( SyncFlags.FromHost )] internal bool WindingUp { get; set; }

	[Sync( SyncFlags.FromHost )] internal bool SecondShot { get; set; }

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 8;
		if ( AttackStarted is { } elapsed && !WindingUp && elapsed < 9f / 35 )
			return SecondShot || elapsed >= 4f / 35 ? 7 : 6;
		if ( WindingUp && AttackStarted is { } windup && windup < 20f / 35 ) return 0;
		return moving ? tic / 6 % 6 : tic / 10 % 2;
	}
}

public sealed class Arachnotron : Spider
{
	protected override int DeathTics => 55;
}

public sealed class SpiderMastermind : Spider
{
	protected override int DeathTics => 130;
	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		if ( e.DamageInfo.Tags.Has( "explosion" ) ) e.Cancelled = true;
	}
}

public sealed class SpiderGun : CannonAttack
{
	[Property] public bool Hitscan { get; set; }
	private BaseSchedule firingSchedule;

	public override void PrimaryAttack()
	{
		if ( !Networking.IsHost || Holder is not Spider { Health: > 0 } monster ) return;
		if ( monster.AttackStarted is null || firingSchedule != monster.ActiveSchedule )
		{
			firingSchedule = monster.ActiveSchedule;
			monster.WindingUp = true;
			monster.SecondShot = true;
			monster.AttackStarted = 0;
			SetNextPrimaryFire( 20f / 35 );
			return;
		}

		monster.WindingUp = false;
		monster.AttackStarted = 0;
		if ( Hitscan )
		{
			monster.SecondShot = !monster.SecondShot;
			SetNextPrimaryFire( (monster.SecondShot ? 5f : 4f) / 35 );
			Fire();
		}
		else if ( ProjectilePath is not null )
		{
			monster.SecondShot = false;
			Projectile.Launch( ProjectilePath, monster.GameObject, AimRay );
		}
	}
}

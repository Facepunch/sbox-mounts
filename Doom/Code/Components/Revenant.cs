using Sandbox.Npcs.Schedules;

namespace Doom;

public sealed class Revenant : Beast
{
	[Sync( SyncFlags.FromHost )] internal bool Punching { get; set; }
	protected override int PainTics => 10;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 11;
		if ( AttackStarted is { } elapsed )
		{
			int attack = (int)(elapsed * 35);
			if ( Punching && attack < 18 ) return 6 + attack / 6;
			if ( !Punching && attack < 30 ) return attack < 10 ? 9 : 10;
		}
		return moving ? tic / 4 % 6 : tic / 10 % 2;
	}
}

public sealed class RevenantAttack : CannonAttack
{
	[Property] public SoundEvent SwingSound { get; set; }
	[Property] public SoundEvent ContactSound { get; set; }
	private GameObject target;
	private bool pending;

	public override void PrimaryAttack()
	{
		if ( !Networking.IsHost || Holder is not Revenant { Health: > 0 } monster ) return;
		target = (monster.ActiveSchedule as CombatEngageSchedule)?.Target;
		var hit = BulletTrace( monster.AimAt( target, AimRay ), Ballistics.Range, 0 ).Run();
		monster.Punching = hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is not null;
		monster.AttackStarted = 0;
		pending = true;
		if ( !monster.Punching ) return;
		SetNextPrimaryFire( 18f / 35 );
		if ( SwingSound is not null ) MapAudio.Play( SwingSound, monster.WorldPosition );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !pending ) return;
		if ( Holder is Revenant { Health: > 0, AttackStarted: { } elapsed } monster )
		{
			if ( elapsed < (monster.Punching ? 12f : 10f) / 35 ) return;
			var ray = monster.AimAt( target, AimRay );
			if ( monster.Punching )
			{
				var hit = BulletTrace( ray, Ballistics.Range, 0 ).Run();
				if ( hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is not null )
				{
					if ( ContactSound is not null ) MapAudio.Play( ContactSound, monster.WorldPosition );
					ShootBullet( hit, 6 * Game.Random.Int( 1, 10 ), 0, hitboxTags: false );
				}
			}
			else if ( ProjectilePath is not null ) Projectile.Launch( ProjectilePath, monster.GameObject, ray, target );
		}
		pending = false;
		target = null;
	}
}

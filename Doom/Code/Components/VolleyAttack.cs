namespace Doom;

public abstract class VolleyAttack : CannonAttack
{
	protected abstract int FirstTic { get; }
	protected abstract int Interval { get; }
	protected virtual void Fire( Beast monster, Ray ray, int volley ) => Projectile.Launch( ProjectilePath, monster.GameObject, ray );
	private int volleys;

	public override void PrimaryAttack()
	{
		if ( !Networking.IsHost || Holder is not Beast monster || ProjectilePath is null ) return;
		monster.AttackStarted = 0;
		volleys = 0;
		if ( AttackSound is not null ) MapAudio.Play( AttackSound, monster.WorldPosition );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || volleys >= 3 || Holder is not Beast { Health: > 0 } monster || monster.AttackStarted is not { } elapsed ) return;
		while ( volleys < 3 && elapsed >= (FirstTic + volleys * Interval) / 35f )
		{
			Fire( monster, AimRay, volleys );
			volleys++;
		}
	}
}

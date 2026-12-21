namespace Doom;

public sealed class Mancubus : FloorBoss
{
	protected override int DeathTics => 54;
	protected override int PainTics => 6;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 9;
		if ( AttackStarted is { } elapsed && elapsed < 80f / 35 )
		{
			int attack = (int)(elapsed * 35);
			if ( attack < 20 ) return 6;
			return (attack % 20) switch { < 10 => 7, < 15 => 8, _ => 6 };
		}
		return moving ? tic / 8 % 6 : tic / 15 % 2;
	}
}

public sealed class MancubusCannons : VolleyAttack
{
	protected override int FirstTic => 20;
	protected override int Interval => 20;

	protected override void Fire( Beast monster, Ray ray, int volley )
	{
		var (first, second) = volley switch { 0 => (0f, 11.25f), 1 => (0f, -22.5f), _ => (-5.625f, 5.625f) };
		Projectile.Launch( ProjectilePath, monster.GameObject, new Ray( ray.Position, Rotation.FromYaw( first ) * ray.Forward ) );
		Projectile.Launch( ProjectilePath, monster.GameObject, new Ray( ray.Position, Rotation.FromYaw( second ) * ray.Forward ) );
	}
}

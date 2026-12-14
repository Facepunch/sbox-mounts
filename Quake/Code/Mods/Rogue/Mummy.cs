namespace Quake.Mods.Rogue;

internal sealed class MummyPrefab( string game ) : ZombiePrefab( game, "progs/mummy.mdl", "Mummy", 96 / 1.8f, 23 / 1.9f, 500 )
{
	protected override Zombie CreateMonster( GameObject go ) => go.AddComponent<Mummy>();
}

public sealed class Mummy : Zombie
{
	[Property] public bool StartsLying { get; set; }
	private bool sleeping;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsHost && StartsLying )
		{
			sleeping = true;
			LieDown();
		}
	}

	protected override bool StayDown => sleeping && !(Patrol is { Length: > 0 } || Senses.IsValid() && Senses.FindBestTarget().IsValid());
	internal override float ThrowDamage() => Game.Random.Float( 15, 30 );

	protected override void OnPain( float damage )
	{
		sleeping = false;
		if ( Action >= Activity.Fall || NextPain > 0 ) return;
		float roll = Game.Random.Float();
		if ( roll > 0.24f ) return;
		NextPain = 2.5f;
		Flinch( System.Math.Min( 3, (int)(roll / 0.06f) ) );
	}
}

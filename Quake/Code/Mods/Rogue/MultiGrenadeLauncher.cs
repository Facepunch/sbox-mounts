namespace Quake.Mods.Rogue;

public sealed class MultiGrenadeLauncher : Launcher
{
	[Property] public Color32[] Colors { get; set; }

	protected override LauncherProjectile CreateProjectile( GameObject go )
	{
		var cluster = go.AddComponent<ClusterGrenade>();
		cluster.Fuse = 1;
		cluster.Colors = Colors;
		return cluster;
	}
}

[Hide]
public sealed class ClusterGrenade : LauncherProjectile
{
	internal Color32[] Colors;

	protected override void OnFuse()
	{
		var model = GetComponent<TrailModelRenderer>().Model;
		for ( int angle = 0; angle < 360; angle += 72 )
		{
			var rotation = Rotation.FromYaw( angle );
			var velocity = rotation.Forward * Game.Random.Float( 10, 130 )
				+ rotation.Right * Game.Random.Float( -60, 20 ) + Vector3.Up * Game.Random.Float( 310, 430 );
			var go = new GameObject( false, "Mini-grenade" ) { WorldPosition = WorldPosition, WorldRotation = Rotation.LookAt( velocity ) };
			go.Tags.Add( "projectile" );
			go.AddComponent<TrailModelRenderer>().Model = model;
			var child = go.AddComponent<MiniGrenade>();
			child.Colors = Colors;
			child.Attacker = Attacker;
			child.Launcher = Launcher;
			child.Grenade = true;
			child.BlastDamage = 90;
			child.BounceSound = BounceSound;
			child.ExplosionSound = ExplosionSound;
			child.Fuse = Game.Random.Float( 0.5f, 1.5f );
			child.StartFlight( velocity );
		}
		GameObject.Destroy();
	}
}

[Hide]
public sealed class MiniGrenade : LauncherProjectile
{
	internal Color32[] Colors;

	protected override void ShowExplosion( Vector3 position ) => PaletteBurst.Show( position, Colors );
}

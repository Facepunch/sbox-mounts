namespace Quake.Mods.Rogue;

public sealed class MultiRocketLauncher : Launcher
{
	[Property] public Model MultiplayerMissile { get; set; }
	private static readonly int[] Spread = [-10, -5, 5, 10];

	protected override LauncherProjectile CreateProjectile( GameObject go ) => go.AddComponent<MultiRocket>();

	protected override void FireVolley( Vector3 origin, Rotation rotation )
	{
		bool multiplayer = CampaignLoadout.IsMultiplayer;
		var muzzle = origin + Vector3.Up * 16 + rotation.Forward * 8;
		foreach ( int offset in Spread )
		{
			var velocity = multiplayer ? Rotation.FromYaw( offset * 0.66f ) * rotation.Forward * 1000
				: rotation.Forward * 1000 - rotation.Right * offset * 8;
			var shot = (MultiRocket)SpawnProjectile( Attacker, muzzle, Rotation.LookAt( velocity ), velocity, 75, multiplayer ? MultiplayerMissile : Missile );
			shot.Speed = velocity.Length;
			shot.Lifetime = 4;
			shot.Homing = !multiplayer;
		}
	}
}

[Hide]
public sealed class MultiRocket : LauncherProjectile
{
	internal bool Homing;
	private Sandbox.Npcs.BaseNpc target;
	private TimeUntil nextSearch;

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && Homing && nextSearch <= 0 )
		{
			if ( target is null )
			{
				var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + WorldRotation.Forward * 1000 )
					.IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "projectile", "trigger", "playerclip" ).UseHitboxes().Run();
				target = hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>();
			}
			if ( target is not null )
			{
				if ( !target.IsValid() || target.Health < 1 ) { GameObject.Destroy(); return; }
				var direction = target.WorldPosition - WorldPosition;
				if ( direction.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( direction );
				Lifetime = float.PositiveInfinity;
				Speed = 1000;
			}
			nextSearch = target.IsValid() ? 0.1f : 0.2f;
		}
		base.OnFixedUpdate();
	}

	protected override float DirectDamage( Component actor )
	{
		float amount = Game.Random.Float( 60, 75 );
		return actor is Dragon ? amount * 0.5f : Blast.ScaleDamage( actor, amount );
	}
	protected override void Expire() => Explode( WorldPosition );
}

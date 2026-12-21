namespace Doom;

public sealed class MissileTrail : Component
{
	[Property] public string SmokePath { get; set; }
	[Property] public float UnitScale { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Tracking { get; internal set; }
	internal GameObject Target { get; set; }
	private Projectile projectile;
	private GameObject smoke;
	private int lastTick = -1;

	protected override void OnStart()
	{
		projectile = GetComponent<Projectile>();
		if ( !Application.IsHeadless && SmokePath is not null ) smoke = GameObject.GetPrefab( SmokePath );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Tracking || !projectile.IsValid() || projectile.Impacted ) return;
		int tick = (int)(Time.Now * 35) / 4;
		if ( tick == lastTick ) return;
		lastTick = tick;

		if ( smoke.IsValid() )
		{
			var puff = smoke.Clone( WorldPosition - WorldRotation.Forward * (projectile.Speed / 35) );
			puff.NetworkMode = NetworkMode.Never;
		}
		if ( !Networking.IsHost || !Target.IsValid() || Target.GetComponentInChildren<IDamageable>() is not { Health: > 0 } ) return;

		var delta = Target.WorldPosition + Vector3.Up * (40 * UnitScale) - WorldPosition;
		var yaw = WorldRotation.Angles().yaw;
		var turn = new Angles( 0, delta.EulerAngles.yaw - yaw, 0 ).Normal.yaw.Clamp( -16.875f, 16.875f );
		var desiredZ = delta.z * projectile.Speed / System.MathF.Max( delta.WithZ( 0 ).Length, projectile.Speed / 35 );
		var vertical = projectile.Velocity.z.Approach( desiredZ, 35 * UnitScale / 8 );
		projectile.Velocity = (Rotation.FromYaw( yaw + turn ).Forward * projectile.Speed).WithZ( vertical );
		WorldRotation = Rotation.LookAt( projectile.Velocity.Normal );
	}
}

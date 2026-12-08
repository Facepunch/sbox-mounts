namespace GoldSrc.HalfLife;

public sealed partial class RocketLauncher
{
	[Sync( SyncFlags.FromHost )] bool LaserEnabled { get; set; } = true;
	[Sync( SyncFlags.FromHost )] internal int ActiveRockets { get; set; }
	TimeUntil _nextToggle;
	[Sync( SyncFlags.FromHost )] TimeUntil SpotSuspended { get; set; }
	LaserSpot _spot;

	bool GuidingRocket => LaserEnabled && ActiveRockets > 0;

	public override bool CanReload() => !GuidingRocket && base.CanReload();
	protected override bool OnHolstering( BaseInventoryItem next ) => !GuidingRocket && base.OnHolstering( next );

	public override void SecondaryAttack() => ToggleLaser();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ToggleLaser()
	{
		if ( !IsActive || IsReloading || _nextToggle > 0 || SpotSuspended > 0 ) return;
		LaserEnabled = !LaserEnabled;
		_nextToggle = SecondaryDelay;
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( LaserEnabled && Networking.IsHost ) SpotSuspended = 2.1f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || !Owner.IsValid() || !LaserEnabled )
		{
			if ( _spot.IsValid() ) _spot.GameObject.Destroy();
			return;
		}

		var sight = Owner.EyeTransform.ForwardRay;
		var hit = BulletTrace( sight, 8192, 0 ).Run();
		if ( !_spot.IsValid() )
		{
			var go = new GameObject( GameObject, true, "RPG laser spot" ) { NetworkMode = NetworkMode.Never };
			_spot = go.AddComponent<LaserSpot>();
		}
		_spot.WorldPosition = hit.EndPosition;
		if ( !_spot.Dot.IsValid() ) return;
		_spot.Dot.Enabled = hit.Hit && SpotSuspended <= 0;
		_spot.Dot.WorldPosition = hit.EndPosition - sight.Forward * 0.5f;
	}
}

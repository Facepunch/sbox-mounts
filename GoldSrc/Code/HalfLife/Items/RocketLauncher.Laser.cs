namespace GoldSrc.HalfLife;

public abstract partial class GuidedRocketLauncher
{
	[Sync( SyncFlags.FromHost )] protected bool LaserEnabled { get; private set; } = true;
	[Sync( SyncFlags.FromHost )] internal int ActiveRockets { get; set; }
	TimeUntil _nextToggle;
	[Sync( SyncFlags.FromHost )] TimeUntil SpotSuspended { get; set; }
	LaserSpot _spot;

	internal Vector3? SpotPosition { get; private set; }
	internal virtual bool HasDesignator => LaserEnabled;
	protected bool GuidingRocket => HasDesignator && ActiveRockets > 0;

	public override bool CanReload() => !GuidingRocket && base.CanReload();
	protected override bool OnHolstering( BaseInventoryItem next ) => !GuidingRocket && base.OnHolstering( next );

	public override void SecondaryAttack() => ToggleLaser();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ToggleLaser()
	{
		if ( !IsActive || IsReloading || _nextToggle > 0 || SpotSuspended > 0 ) return;
		LaserEnabled = !LaserEnabled;
		_nextToggle = SecondaryDelay;
		OnLaserToggled();
	}

	internal virtual void OnLaserToggled() { }

	internal virtual float LaserReloadDelay => 2.1f;

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( HasDesignator && Networking.IsHost ) SpotSuspended = LaserReloadDelay;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || !Owner.IsValid() || !HasDesignator )
		{
			if ( _spot.IsValid() ) _spot.GameObject.Destroy();
			SpotPosition = null;
			return;
		}

		var sight = Owner.EyeTransform.ForwardRay;
		var hit = BulletTrace( sight, 8192, 0 ).Run();
		SpotPosition = hit.EndPosition;
		if ( !_spot.IsValid() )
		{
			var go = new GameObject( GameObject, false, "RPG laser spot" ) { NetworkMode = NetworkMode.Never };
			_spot = go.AddComponent<LaserSpot>();
			_spot.EffectMountId = ContentMount?.Ident;
			go.Enabled = true;
		}
		_spot.WorldPosition = hit.EndPosition;
		if ( !_spot.Dot.IsValid() ) return;
		_spot.Dot.Enabled = hit.Hit && SpotSuspended <= 0;
		_spot.Dot.WorldPosition = hit.EndPosition - sight.Forward * 0.5f;
	}
}

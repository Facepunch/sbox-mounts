namespace EvolutionEngine;

/// <summary>The laser of a sight, which points at what the player aims at.</summary>
partial class GunEffects
{
	FxPlayer _laser, _laserEnd;
	GameObject _spot;
	GameObject _laserModel;

	/// <summary>The Sandbox game's own weapon class knows it, on every computer.</summary>
	bool IsAiming => _weapon.IsValid() && !_weapon.IsReloading && _weapon.Owner.IsValid() && Game.TypeLibrary.GetType( _weapon.GetType() )?.GetValue( _weapon, "IsAiming" ) is true;

	protected override void OnUpdate()
	{
		if ( !Active || _effects?.Laser is not { } laser ) return;
		if ( !IsAiming || FindModel() is null )
		{
			StopLaser();
			return;
		}
		// The player can change the view while aiming.
		if ( _laserModel != _model ) StopLaser();

		var ray = _weapon.AimRay;
		float reach = laser.Reach * ModelLoader.InchesPerMeter;
		var trace = Scene.Trace.Ray( ray, reach ).UseHitboxes().IgnoreGameObjectHierarchy( _weapon.Owner.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		if ( !_laser.IsValid() )
		{
			_laserModel = _model;
			_laser = FxPlayer.Attach( _anchor, laser.Beam.Path, null, laser.Beam.Place, trace.EndPosition, laser.Beam.Scale, _isFirstPerson );
			if ( IsOwn && laser.Sound is { } path && (Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount)?.Sounds?.Find( path ) is { } sound ) Sound.Play( sound.Event, WorldPosition );
		}
		if ( _laser.IsValid() ) _laser.PointAt( trace.EndPosition );

		// There is nothing to light at the end of its reach.
		if ( !trace.Hit || laser.End is null )
		{
			StopEnd();
			return;
		}
		if ( !_spot.IsValid() )
		{
			_spot = new GameObject( true, "laser_end" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden };
			_laserEnd = null;
		}
		_spot.WorldTransform = new( trace.EndPosition + trace.Normal * 0.5f, Rotation.LookAt( trace.Normal ) );
		if ( !_laserEnd.IsValid() ) _laserEnd = FxPlayer.Attach( new( _spot ), laser.End );
	}

	void StopLaser()
	{
		if ( _laser.IsValid() ) _laser.Finish();
		(_laser, _laserModel) = (null, null);
		StopEnd();
	}

	void StopEnd()
	{
		if ( _laserEnd.IsValid() ) _laserEnd.Finish();
		if ( _spot.IsValid() ) _spot.Destroy();
		(_laserEnd, _spot) = (null, null);
	}
}

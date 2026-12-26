using System;

namespace EvolutionEngine;

partial class WarframeVehicle
{
	/// <summary>The entry in Packages.bin that lists the sounds of the vehicle.</summary>
	[Property] public string SoundsPath { get; set; }

	/// <summary>Null when Warframe isn't there, and on a dedicated server.</summary>
	private protected SoundLibrary Library { get; private set; }
	private protected SoundSource Source { get; private set; }
	/// <summary>Whether the player at this computer drives. The game has other sounds for them than for everyone else.</summary>
	protected bool IsOwn { get; private set; }
	/// <summary>In metres per second. Taken from what is on screen, so that it is right for every player.</summary>
	protected float ShownSpeed { get; private set; }
	protected bool IsTurning { get; private set; }

	Vector3 _lastPosition;
	float _lastYaw, _turnSpeed;
	TimeSince _turned = 100;
	bool? _hasDriver;

	private protected void Play( string path ) => Play( Library?.Find( path ) );
	private protected void Play( WarframeSound sound ) => Source?.Play( sound?.For( IsOwn ), IsOwn );

	protected virtual void PlayEnter() { }
	protected virtual void PlayLeave() { }
	/// <summary>Runs every frame while there are sounds to play.</summary>
	protected virtual void UpdateSounds( bool hasDriver ) { }
	/// <summary>Ends everything that would go on forever.</summary>
	protected virtual void StopSounds() { }

	void ShowPresence()
	{
		if ( Application.IsDedicatedServer || Time.Delta <= 0 ) return;
		var library = Mount?.Sounds;
		if ( library != Library )
		{
			StopSounds();
			StopEffects();
			(Library, Source) = (library, library is null ? null : new SoundSource( GameObject ));
		}
		MeasureMotion();
		if ( Library is null ) return;

		var driver = GetOccupant();
		bool hasDriver = driver.IsValid();
		if ( hasDriver ) IsOwn = !driver.IsProxy;
		if ( _hasDriver is { } before && before != hasDriver )
		{
			if ( hasDriver ) PlayEnter();
			else PlayLeave();
		}
		_hasDriver = hasDriver;
		UpdateSounds( hasDriver );
		UpdateEffects( hasDriver );
		// Only after the end of what the driver heard and saw.
		if ( !hasDriver ) IsOwn = false;
	}

	void MeasureMotion()
	{
		float smooth = 1 - MathF.Exp( -Time.Delta * 10 );
		float speed = WorldPosition.Distance( _lastPosition ) / Time.Delta / ModelLoader.InchesPerMeter;
		// Faster than any of them can go, so it was put somewhere else.
		if ( speed < 100 ) ShownSpeed = ShownSpeed.LerpTo( speed, smooth );
		_lastPosition = WorldPosition;

		float yaw = Visuals.IsValid() ? Visuals.WorldRotation.Yaw() : 0;
		_turnSpeed = _turnSpeed.LerpTo( MathF.Abs( Angles.NormalizeAngle( yaw - _lastYaw ) ) / Time.Delta, smooth );
		_lastYaw = yaw;
		if ( _turnSpeed > 60 ) _turned = 0;
		IsTurning = _turned < 0.3f;
	}
}

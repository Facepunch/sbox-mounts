using System;

namespace Source1.Hl2;

public abstract partial class Vehicle
{
	SpotLight _lamp;
	bool _started;
	SoundHandle _transition;

	protected abstract Vector3 EnginePosition { get; }
	protected abstract string HeadlightAttachment { get; }
	protected abstract SoundHandle EngineSound( bool started );
	protected abstract void UpdateSounds( float speed );
	protected abstract void StopSounds();
	protected abstract string ImpactSound( float speed, float speedChange );

	void UpdateEffects()
	{
		if ( Headlights && !_lamp.IsValid() && Renderer.GetAttachmentObject( HeadlightAttachment ) is { IsValid: true } anchor )
		{
			_lamp = anchor.AddComponent<SpotLight>();
			_lamp.LightColor = new Color( 1, 0.94f, 0.84f ) * 14;
			_lamp.Radius = 1800;
			_lamp.ConeOuter = 31;
			_lamp.ConeInner = 24;
			_lamp.Shadows = false;
		}
		if ( _lamp.IsValid() ) _lamp.Enabled = Headlights;

		if ( Running != _started )
		{
			_started = Running;
			Stop( ref _transition );
			_transition = EngineSound( Running );
			if ( !Running ) StopSounds();
		}
		if ( Running ) UpdateSounds( Body.Velocity.Dot( WorldRotation.Forward ) / Mph );
	}

	void StopEffects()
	{
		_started = false;
		Stop( ref _transition );
		StopSounds();
		if ( _lamp.IsValid() ) _lamp.Enabled = false;
	}

	protected SoundHandle PlaySound( string name, Vector3 offset = default )
	{
		if ( Sounds.Sound( name, "hl2" ) is not { } sound ) return null;
		var handle = GameObject.PlaySound( sound, offset );
		if ( !handle.IsValid() || !_localDriver.IsValid() ) return handle;

		// The driver's listener moves with the camera, sometimes behind the car's own hull.
		// Keep the driver's mix stable. Outside listeners still hear the moving world source.
		handle.OcclusionEnabled = false;
		handle.DistanceAttenuation = false;
		handle.SpacialBlend = 0;
		handle.DopplerScale = 0;
		return handle;
	}

	// Source sound envelopes multiply the original sound script level.
	protected struct SoundLoop
	{
		SoundHandle _sound;
		float _volume;
		public readonly bool Playing => _sound.IsValid();

		public void Play( Vehicle vehicle, string name, float gain, float pitch = 1, Vector3 offset = default )
		{
			if ( gain <= 0 )
			{
				Stop();
				return;
			}

			if ( !Playing )
			{
				_sound = vehicle.PlaySound( name, offset );
				if ( !Playing ) return;
				_volume = _sound.Volume;
			}
			_sound.Volume = _volume * gain;
			_sound.Pitch = pitch;
		}

		public void Stop( float fade = 0.08f )
		{
			_sound?.Stop( fade );
			_sound = null;
		}
	}

	protected static void Stop( ref SoundHandle loop )
	{
		loop?.Stop( 0.08f );
		loop = null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Impact( float speed, float speedChange )
	{
		if ( !Application.IsDedicatedServer && ImpactSound( speed, speedChange ) is { } cue )
			PlaySound( cue );
	}
}

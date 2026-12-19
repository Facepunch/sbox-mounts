using System;

namespace SithEngine;

[Title( "Sith Ambient Sound" )]
[Category( "Sith Engine" )]
[Icon( "volume_up" )]
[Library( "sith_ambient_sound" )]
public sealed class SithAmbientSound : Component
{
	[Property] public string SoundUrl { get; set; }
	[Property] public float BaseVolume { get; set; } = 1f;
	[Property] public float MinRadius { get; set; } = 0f;
	[Property] public float MaxRadius { get; set; } = 2400f;
	[Property] public bool Directionless { get; set; } = true;

	private SoundFile _soundFile;
	private SoundHandle _handle;

	protected override void OnStart()
	{
		if ( string.IsNullOrWhiteSpace( SoundUrl ) )
			return;

		_soundFile = SoundFile.Load( SoundUrl );
		UpdatePlayback();
	}

	protected override void OnUpdate() => UpdatePlayback();

	protected override void OnDisabled() => StopLoop();

	protected override void OnDestroy() => StopLoop();

	private void UpdatePlayback()
	{
		if ( _soundFile is null )
			return;

		float targetVol = ComputeTargetVolume();
		if ( targetVol <= 0.01f )
		{
			StopLoop();
			return;
		}

		if ( _handle is null || !_handle.IsValid() || _handle.IsStopped )
		{
			_handle = Sound.PlayFile( _soundFile, targetVol );
			if ( _handle.IsValid() )
			{
				_handle.Position = WorldPosition;
				_handle.Distance = MathF.Max( 128f, MaxRadius );
				if ( Directionless )
				{
					_handle.SpacialBlend = 0f;
					_handle.DistanceAttenuation = false;
				}
			}
		}
		else
		{
			_handle.Position = WorldPosition;
			_handle.Volume = targetVol;
		}
	}

	private float ComputeTargetVolume()
	{
		var baseVol = Math.Clamp( BaseVolume, 0f, 1f );
		var listenerPos = Scene.Camera?.WorldPosition;
		if ( listenerPos is null )
			return baseVol;

		// A submerged camera only hears the underwater sector loop, not the wind and other ambients above the surface.
		if ( SithUnderwaterView.CameraUnderwater && !SithWaterVolume.IsUnderwater( Scene, WorldPosition ) )
			return 0f;

		float dist = listenerPos.Value.Distance( WorldPosition );
		float range = MathF.Max( 1f, MaxRadius - MinRadius );
		return baseVol * Math.Clamp( 1f - (dist - MinRadius) / range, 0f, 1f );
	}

	private void StopLoop()
	{
		if ( _handle is not null && _handle.IsValid() )
			_handle.Stop( 0.1f );
		_handle = null;
	}
}

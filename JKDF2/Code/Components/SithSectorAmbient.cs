using System;

namespace SithEngine;

public struct SectorAudioZone
{
	public BBox Bounds { get; set; }
	public string SoundUrl { get; set; }
	public float Volume { get; set; }
}

[Title( "Sith Sector Ambient" )]
[Category( "Sith Engine" )]
[Icon( "graphic_eq" )]
[Library( "sith_sector_ambient" )]
public sealed class SithSectorAmbient : Component
{
	private sealed class ChannelState
	{
		public string SoundUrl;
		public SoundFile SoundFile;
		public SoundHandle Handle;
		public float CurrentVolume;
	}

	[Property] public List<SectorAudioZone> Zones { get; set; } = [];
	[Property] public float FalloffDistance { get; set; } = 256f;
	[Property] public float FadeSpeed { get; set; } = 1.5f;

	private readonly Dictionary<string, ChannelState> _channels = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, float> _targets = new( StringComparer.OrdinalIgnoreCase );

	protected override void OnUpdate()
	{
		if ( Zones.Count == 0 )
			return;

		if ( !Scene.Camera.IsValid() )
			return;

		Vector3? camPos = SithUnderwaterView.ViewPosition( Scene.Camera );

		_targets.Clear();
		float falloff = MathF.Max( 1f, FalloffDistance );

		foreach ( var zone in Zones )
		{
			if ( string.IsNullOrWhiteSpace( zone.SoundUrl ) || zone.Volume <= 0f )
				continue;

			float factor;
			if ( zone.Bounds.Contains( camPos.Value ) )
			{
				factor = 1f;
			}
			else
			{
				var closest = zone.Bounds.ClosestPoint( camPos.Value );
				float dist = closest.Distance( camPos.Value );
				if ( dist >= falloff )
					continue;
				factor = 1f - (dist / falloff);
			}

			float vol = Math.Clamp( zone.Volume, 0f, 1f ) * factor;
			if ( !_targets.TryGetValue( zone.SoundUrl, out float existing ) || vol > existing )
				_targets[zone.SoundUrl] = vol;
		}

		// Ensure channels exist for active targets.
		foreach ( var url in _targets.Keys )
		{
			if ( !_channels.ContainsKey( url ) )
			{
				_channels[url] = new ChannelState
				{
					SoundUrl = url,
					SoundFile = SoundFile.Load( url )
				};
			}
		}

		float step = MathF.Max( 0.1f, FadeSpeed ) * Time.Delta;
		foreach ( var ch in _channels.Values )
		{
			float target = _targets.GetValueOrDefault( ch.SoundUrl, 0f );
			ch.CurrentVolume = MoveTowards( ch.CurrentVolume, target, step );

			if ( ch.CurrentVolume <= 0.005f )
			{
				if ( ch.Handle is not null && ch.Handle.IsValid() )
					ch.Handle.Stop( 0.05f );
				ch.Handle = null;
				continue;
			}

			if ( ch.SoundFile is null )
				continue;

			if ( ch.Handle is null || !ch.Handle.IsValid() || ch.Handle.IsStopped )
			{
				ch.Handle = Sound.PlayFile( ch.SoundFile, ch.CurrentVolume );
				if ( ch.Handle.IsValid() )
				{
					ch.Handle.SpacialBlend = 0f;
					ch.Handle.DistanceAttenuation = false;
					ch.Handle.OcclusionEnabled = false;
					ch.Handle.ReverbEnabled = false;
				}
			}
			else
			{
				ch.Handle.Volume = ch.CurrentVolume;
			}
		}
	}

	protected override void OnDisabled() => StopAll();

	protected override void OnDestroy() => StopAll();

	private void StopAll()
	{
		foreach ( var ch in _channels.Values )
		{
			if ( ch.Handle is not null && ch.Handle.IsValid() )
				ch.Handle.Stop( 0.05f );
			ch.Handle = null;
			ch.CurrentVolume = 0f;
		}
	}

	private static float MoveTowards( float current, float target, float maxDelta )
	{
		if ( MathF.Abs( target - current ) <= maxDelta )
			return target;
		return current + MathF.Sign( target - current ) * maxDelta;
	}
}

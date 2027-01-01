namespace Unity;

/// <summary>
/// SCP: Secret Laboratory's <c>SpatialWaterfall</c>: a waterfall heard as it is inside a box around it, and fading out
/// towards a larger box beyond which it's silent. Past the room's doors the game hears it through them, muffled while
/// they're shut; the doors here are always shut. Each source's volume moves towards its target, and a silent source is
/// switched off, as the game does it.
/// </summary>
[Title( "SCP:SL Spatial Waterfall" ), Category( "Unity" ), Icon( "water" )]
public sealed class SpatialWaterfall : Component
{
	/// <summary>Width of the box the waterfall is heard as it is in, in metres. Both boxes are 30 metres tall.</summary>
	[Property] public float FullVolumeArea { get; set; }
	/// <summary>Width of the box beyond which it's silent, in metres.</summary>
	[Property] public float SilentArea { get; set; }
	[Property] public List<SoundPointComponent> Normal { get; set; } = [];
	[Property] public List<SoundPointComponent> Muffled { get; set; } = [];

	const float Height = 30, VolumeSpeed = 10;

	readonly Dictionary<SoundPointComponent, float> baseVolumes = [];
	float normalVolume, muffledVolume;

	protected override void OnStart()
	{
		foreach ( var sound in Normal.Concat( Muffled ).Where( s => s.IsValid() ) )
		{
			// The component's volume replaces the sound's while it overrides it, as do its pitch and whether it's 2D.
			var played = sound.SoundEvent;
			baseVolumes[sound] = played?.Volume.FixedValue ?? 1;
			sound.SoundOverride = true;
			sound.Pitch = played?.Pitch.FixedValue ?? 1;
			sound.Force2d = played?.UI ?? false;
		}
	}

	protected override void OnUpdate()
	{
		var (normal, muffled) = Targets( Scene.Camera?.WorldPosition ?? WorldPosition );
		normalVolume = Set( Normal, normalVolume, normal );
		muffledVolume = Set( Muffled, muffledVolume, muffled );
	}

	(float Normal, float Muffled) Targets( Vector3 camera )
	{
		var silent = Box( SilentArea );
		if ( !silent.Contains( camera ) ) return (0, 0);
		var full = Box( FullVolumeArea );
		if ( full.Contains( camera ) ) return (1, 0);
		// Out of the inner box the sound fades over half the difference between the boxes, heard through the shut doors.
		float fade = (SilentArea - FullVolumeArea) / 2 * Space.Scale;
		var nearest = camera.Clamp( full.Mins, full.Maxs );
		return (0, 1 - Math.Clamp( camera.DistanceSquared( nearest ) / (fade * fade), 0, 1 ));
	}

	BBox Box( float area )
	{
		var half = new Vector3( area, area, Height ) * Space.Scale / 2;
		return new BBox( WorldPosition - half, WorldPosition + half );
	}

	float Set( List<SoundPointComponent> sounds, float current, float target )
	{
		float volume = current.Approach( target, VolumeSpeed * Time.Delta );
		foreach ( var sound in sounds.Where( s => s.IsValid() ) )
		{
			sound.Volume = baseVolumes.GetValueOrDefault( sound, 1 ) * volume;
			sound.Enabled = volume > 0;
		}
		return volume;
	}
}

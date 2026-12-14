using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

sealed class SurfaceSoundLoader( Content content, Dictionary<string, KV> events, KV sound, string track ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( Application.IsHeadless ) return null;

		var data = Parameters();
		var files = SelectWaves( data );
		if ( files.Count == 0 ) return null;

		float Value( string key, float fallback = 0 ) => Convert.ToSingle( data.GetValueOrDefault( key ) ?? fallback );
		var volume = Value( "volume", Value( "vgraph_volume_mult", 1 ) );
		var pitch = Value( "pitch", 1 );
		var low = Host.SoundVolume( volume + Value( "volume_random_min" ) );
		var high = Host.SoundVolume( volume + Value( "volume_random_max" ) );
		var result = new SoundEvent
		{
			Sounds = files,
			Volume = new RangedFloat( MathF.Max( 0, MathF.Min( low, high ) ), MathF.Max( 0, MathF.Max( low, high ) ) ),
			Pitch = new RangedFloat( pitch + Value( "pitch_random_min", Value( "pitch_rand_min" ) ),
				pitch + Value( "pitch_random_max", Value( "pitch_rand_max" ) ) ),
			MinDistance = Value( "volume_falloff_min" )
		};
		if ( Value( "volume_falloff_max" ) > 0 ) result.Distance = Value( "volume_falloff_max" );
		if ( data.GetValueOrDefault( "use_distance_volume_mapping_curve" ) is true
			&& data.GetValueOrDefault( "distance_volume_mapping_curve" ) is object[] curve )
			ApplyFalloff( result, curve );

		return result;
	}

	KV Parameters()
	{
		// An event can override individual parameters or just reference a base event.
		var data = sound;
		if ( sound.ContainsKey( "base" ) )
		{
			data = new KV( sound );
			var seen = new HashSet<KV> { sound };
			var entry = sound;
			while ( entry.GetValueOrDefault( "base" ) is string parent && events.TryGetValue( parent, out entry ) && seen.Add( entry ) )
			{
				foreach ( var (key, value) in entry ) data.TryAdd( key, value );
			}
		}

		return data;
	}

	List<SoundFile> SelectWaves( KV data )
	{
		if ( track is "hard" or "soft" )
		{
			// Some games ship the event but omit samples from individual bands.
			foreach ( var band in track == "hard" ? "dcba" : "abcd" )
			{
				if ( !data.TryGetValue( $"vsnd_files_{band}", out var samples ) ) continue;
				var files = LoadFiles( Samples( samples ) );
				if ( files.Count > 0 ) return files;
			}
			return [];
		}

		if ( track is not null ) return LoadFiles( Samples( data.GetValueOrDefault( $"vsnd_files_{track}" ) ) );
		if ( data.TryGetValue( "vsnd_files", out var primary ) ) return LoadFiles( Samples( primary ) );
		return LoadFiles( data.Where( p => p.Key.StartsWith( "vsnd_files_", StringComparison.Ordinal ) )
			.SelectMany( p => Samples( p.Value ) ) );

		static IEnumerable<string> Samples( object value ) => value is object[] files ? files.OfType<string>() : value is string file ? [file] : [];
	}

	List<SoundFile> LoadFiles( IEnumerable<string> waves ) => waves
		.Select( wave => content.FindDependency( wave, ResourceType.Sound ) )
		.Where( path => path is not null ).Distinct().Select( path => SoundFile.Load( path ) )
		.Where( file => file is { IsValid: true } ).ToList();

	static void ApplyFalloff( SoundEvent sound, object[] curve )
	{
		if ( curve.Length < 2 || curve[^1] is not object[] { Length: >= 4 } last ) return;
		float distance = Convert.ToSingle( last[0] );
		if ( distance <= 0 ) return;

		// Source 2 stores distances in world units. Curve uses normalized time and reversed incoming tangents.
		var frames = new Curve.Frame[curve.Length];
		for ( int i = 0; i < frames.Length; i++ )
		{
			if ( curve[i] is not object[] { Length: >= 4 } point ) return;
			frames[i] = new( Convert.ToSingle( point[0] ) / distance, Convert.ToSingle( point[1] ),
				-Convert.ToSingle( point[2] ) * distance, Convert.ToSingle( point[3] ) * distance );
		}

		sound.Distance = distance;
		sound.FalloffMode = SoundFalloffMode.Curve;
		sound.Falloff = new Curve( frames );
	}
}

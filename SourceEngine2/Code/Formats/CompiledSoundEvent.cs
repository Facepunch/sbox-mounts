using SourceEngine2.Base;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Formats;

readonly record struct CompiledSoundEvent( IReadOnlyList<string> Sounds, float Volume, float Pitch, float Distance, bool Is2D )
{
	public static CompiledSoundEvent Read( IReadOnlyDictionary<string, KV> events, string name )
	{
		var merged = new KV();
		for ( var depth = 0; depth < 8 && name is not null && events.TryGetValue( name, out var values ); depth++ )
		{
			foreach ( var (key, value) in values )
				merged.TryAdd( key, value );
			name = values.Text( "base" );
		}

		var sounds = (merged.GetValueOrDefault( "vsnd_files" ) ?? merged.GetValueOrDefault( "vsnd_files_track_01" )) switch
		{
			string single => [single],
			object[] many => many.OfType<string>().ToArray(),
			_ => Array.Empty<string>()
		};

		var distance = merged.Number( "volume_falloff_max" );
		if ( merged.Items( "distance_volume_mapping_curve" ).LastOrDefault() is object[] { Length: > 0 } point )
			distance = Convert.ToSingle( point[0] );

		var type = merged.Text( "type" ) ?? "";
		return new(
			sounds.Where( x => x.EndsWith( ".vsnd" ) ).ToArray(),
			merged.Number( "volume", 1 ),
			merged.Number( "pitch", 1 ),
			distance,
			type.Contains( "2d" ) || type.Contains( "_ui" ) );
	}
}

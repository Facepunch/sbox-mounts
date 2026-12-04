namespace CreationEngine.Formats;

/// <summary>
/// Something that happens during an animation.
/// </summary>
/// <param name="Time">In seconds from its start.</param>
/// <param name="Name">What happens.</param>
public readonly record struct HkxEvent( float Time, string Name );

/// <summary>
/// What a behavior plays an animation as.
/// </summary>
/// <param name="Animation">The name of the animation's file, in lower case and without its extension.</param>
/// <param name="Start">How much of the animation is left out before it starts.</param>
/// <param name="Events">What happens during it. Those that count back from its end are left out.</param>
public sealed record HkxClip( string Animation, float Start, HkxEvent[] Events );

/// <summary>
/// Reads when things happen during animations, which either they or the behaviors that play them know.
/// </summary>
public static class HkxEvents
{
	const int AnnotationTrackSize = 24, AnnotationSize = 16, TriggerSize = 32;

	/// <summary>What an animation itself has happen.</summary>
	public static HkxEvent[] ReadAnimation( byte[] bytes )
	{
		var file = new HkxFile( bytes );
		int animation = file.Objects( "hkaSplineCompressedAnimation" ).FirstOrDefault( -1 );
		if ( animation < 0 )
			return [];

		var events = new List<HkxEvent>();
		var tracks = file.Array( animation + 40 );
		for ( int i = 0; i < tracks.Count; i++ )
		{
			var annotations = file.Array( tracks.Start + i * AnnotationTrackSize + 8 );
			for ( int j = 0; j < annotations.Count; j++ )
			{
				int annotation = annotations.Start + j * AnnotationSize;
				events.Add( new HkxEvent( file.Single( annotation ), file.String( file.Pointer( annotation + 8 ) ) ) );
			}
		}
		return events.OrderBy( x => x.Time ).ToArray();
	}

	/// <summary>Every clip that a behavior plays.</summary>
	public static IEnumerable<HkxClip> ReadBehavior( byte[] bytes )
	{
		var file = new HkxFile( bytes );
		int strings = file.Objects( "hkbBehaviorGraphStringData" ).FirstOrDefault( -1 );
		var names = strings < 0 ? default : file.Array( strings + 16 );

		foreach ( int clip in file.Objects( "hkbClipGenerator" ) )
		{
			var events = new List<HkxEvent>();
			int list = file.Pointer( clip + 80 );
			var triggers = list < 0 ? default : file.Array( list + 16 );
			for ( int i = 0; i < triggers.Count; i++ )
			{
				int trigger = triggers.Start + i * TriggerSize;
				int id = file.Int32( trigger + 8 );
				bool fromEnd = file.Bytes( trigger + 24, 1 )[0] != 0;
				if ( !fromEnd && (uint)id < (uint)names.Count )
					events.Add( new HkxEvent( file.Single( trigger ), file.String( file.Pointer( names.Start + id * 8 ) ) ) );
			}

			var path = file.String( file.Pointer( clip + 72 ) ).Replace( '\\', '/' );
			yield return new HkxClip( Path.GetFileNameWithoutExtension( path ).ToLowerInvariant(), file.Single( clip + 88 ), events.OrderBy( x => x.Time ).ToArray() );
		}
	}
}

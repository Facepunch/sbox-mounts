using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Finds out when attacks hit. Some of their animations say, and the behaviors that play the others do.
/// </summary>
/// <param name="read">Reads a file.</param>
/// <param name="behaviors">The paths of the behaviors that play the animations.</param>
public sealed class SkyrimSwings( Func<string, byte[]> read, IEnumerable<string> behaviors )
{
	/// <summary>For what no one knows about: how far through it hits, and how much earlier it's heard.</summary>
	const float DefaultHit = 0.4f, DefaultSwing = 0.1f;

	const float PowerStrength = 2;

	readonly Lazy<ILookup<string, HkxClip>> clips = new( () => behaviors.SelectMany( x => TryRead( x, read ) ).ToLookup( x => x.Animation ) );

	static IEnumerable<HkxClip> TryRead( string path, Func<string, byte[]> read )
	{
		try
		{
			return HkxEvents.ReadBehavior( read( path ) ).ToArray();
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or ArgumentException or IndexOutOfRangeException )
		{
			return [];
		}
	}

	/// <param name="path">The path of the attack's animation.</param>
	/// <param name="start">How much of the animation to leave out.</param>
	public MeleeAttack Read( string path, float start = 0 )
	{
		var bytes = read( path );
		var name = SkyrimClips.NameOf( path );
		float duration = HkxAnimation.ReadDuration( bytes );

		IEnumerable<HkxEvent> events = HkxEvents.ReadAnimation( bytes );
		if ( Times( events, "hitFrame" ).Count == 0 && clips.Value[name].FirstOrDefault( x => x.Start == 0 && Times( x.Events, "hitFrame" ).Count > 0 ) is { } clip )
			events = events.Concat( clip.Events ).OrderBy( x => x.Time );

		var hits = Times( events, "hitFrame" ).Where( x => x < duration ).ToList();
		if ( hits.Count == 0 ) hits.Add( duration * DefaultHit );
		var swings = Times( events, "weaponSwing" ).Concat( Times( events, "weaponLeftSwing" ) ).Where( x => x < duration ).ToList();
		if ( swings.Count == 0 ) swings.Add( Math.Max( hits[0] - DefaultSwing, 0 ) );
		float recovery = Times( events, "attackWinStart" ).Concat( Times( events, "attackWinStartLeft" ) ).Where( x => x > hits[^1] ).DefaultIfEmpty( duration ).Min();

		start = Math.Min( start, Math.Min( hits[0], swings[0] ) );
		return new MeleeAttack
		{
			Clip = name,
			Start = start,
			Duration = duration - start,
			Recovery = recovery - start,
			Hits = hits.Select( x => x - start ).ToList(),
			Swings = swings.Select( x => x - start ).ToList(),
			Strength = name.Contains( "power" ) ? PowerStrength : 1,
		};
	}

	static List<float> Times( IEnumerable<HkxEvent> events, string name ) => events.Where( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Select( x => x.Time ).ToList();
}

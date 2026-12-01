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

	/// <summary>When arrows are seen as they're drawn, for what no one knows about.</summary>
	const float DefaultAttach = 0.4f;

	/// <summary>When bows start to be pulled, from where arrows are seen.</summary>
	const float PullDelay = 0.5f;

	/// <summary>
	/// From when on the next bolt is in the hand as a crossbow is let go, and when it's in place. Nothing says, but both
	/// kinds of crossbow are about the same. What's animated goes elsewhere before and afterwards.
	/// </summary>
	const float BoltTaken = 0.7f, BoltLoaded = 1.78f;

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

	/// <param name="ranged">The animations.</param>
	public RangedAttack ReadRanged( SkyrimRangedClips ranged )
	{
		var draw = ReadEvents( ranged.Draw );
		var release = ReadEvents( ranged.Release );
		float drawTime = HkxAnimation.ReadDuration( read( ranged.Draw ) ), duration = HkxAnimation.ReadDuration( read( ranged.Release ) );

		// Crossbows have the next bolt put in as soon as they've been shot, and only need to be aimed again.
		float attach = Times( draw, "arrowAttach" ).DefaultIfEmpty( DefaultAttach ).First();
		float reattach = Times( release, "arrowAttach" ).FirstOrDefault();
		bool isPulled = reattach == 0 && Times( draw, "arrowAttach" ).Count > 0;
		float nock = !isPulled ? drawTime : Times( draw, "bowDrawStart" ).DefaultIfEmpty( attach + PullDelay ).First();

		// Both hands can cast, each with events of its own.
		float released = new[] { "arrowRelease", "spellfire", "MRh_SpellFire_Event", "MLh_SpellFire_Event" }.SelectMany( x => Times( release, x ) ).FirstOrDefault();
		return new RangedAttack
		{
			DrawClip = SkyrimClips.NameOf( ranged.Draw ),
			HoldClip = SkyrimClips.NameOf( ranged.Hold ),
			ReleaseClip = SkyrimClips.NameOf( ranged.Release ),
			DrawTime = drawTime,
			NockTime = Math.Min( nock, drawTime ),
			AttachTime = attach,
			ReleaseTime = released,
			ReleaseDuration = duration,
			Recovery = Times( release, "attackWinStart" ).Where( x => x > released ).DefaultIfEmpty( duration ).First(),
			ReattachTime = reattach > 0 ? Math.Max( reattach, BoltTaken ) : 0,
			LoadTime = reattach > 0 ? BoltLoaded : 0
		};
	}

	/// <summary>When an animation has sounds played and stopped, by their names.</summary>
	public IEnumerable<(float Time, string Sound, bool IsCut)> ReadSounds( string path )
	{
		const string Play = "SoundPlay.", Stop = "SoundStop.";

		var events = ReadEvents( path );
		var stopped = events.Where( x => x.Name.StartsWith( Stop ) ).Select( x => x.Name[Stop.Length..] ).ToHashSet();
		return events.Where( x => x.Name.StartsWith( Play ) ).Select( x => (x.Time, x.Name[Play.Length..]) ).Distinct()
			.Select( x => (x.Time, x.Item2, stopped.Contains( x.Item2 )) );
	}

	/// <summary>What happens during an animation, going by both itself and the behaviors that play it.</summary>
	HkxEvent[] ReadEvents( string path ) =>
		HkxEvents.ReadAnimation( read( path ) ).Concat( clips.Value[SkyrimClips.NameOf( path )].Where( x => x.Start == 0 ).SelectMany( x => x.Events ) ).OrderBy( x => x.Time ).ToArray();

	static List<float> Times( IEnumerable<HkxEvent> events, string name ) => events.Where( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Select( x => x.Time ).ToList();
}

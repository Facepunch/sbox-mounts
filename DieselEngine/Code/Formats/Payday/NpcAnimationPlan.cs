namespace Diesel;

/// <summary>Source playback and blend masks for the states exposed by the Sandbox NPC adapter.</summary>
sealed class NpcAnimationPlan
{
	public sealed record Layer( string Source, float Weight, IReadOnlyDictionary<string, float> Mask );
	public string State { get; private init; }
	public string Source { get; private init; }
	public bool Loop { get; private init; }
	public Layer[] Layers { get; private init; }
	public float DefaultBlend { get; private init; }
	public float ExitBlend { get; private init; }
	public (string Group, float Duration)[] Transitions { get; private init; }

	public float BlendFrom( string state )
		=> Transitions.Where( t => state == t.Group || state?.StartsWith( t.Group + "/", StringComparison.Ordinal ) == true )
			.Select( t => (float?)t.Duration ).FirstOrDefault() ?? DefaultBlend;

	internal static NpcAnimationPlan Read( string stateName, string source, IReadOnlyDictionary<string, XmlNode> states,
		IReadOnlyDictionary<string, XmlNode> animations, IReadOnlyDictionary<string, IReadOnlyDictionary<string, float>> masks,
		IReadOnlyDictionary<string, float> values, string timebase )
	{
		// Diesel animation-state frame times use its 30 Hz animation timebase.
		float seconds = timebase == "frames" ? 1f / 30 : 1;
		var prefixes = stateName.Split( '/' );
		var hierarchy = Enumerable.Range( 1, prefixes.Length ).Select( i => string.Join( "/", prefixes.Take( i ) ) )
			.Where( states.ContainsKey ).Select( n => states[n] ).ToArray();
		float duration = 0;
		foreach ( var state in hierarchy )
			if ( state.Element( "default" )?.Attribute( "blend" ) is { } blend )
				duration = AnimationStateClips.Weight( blend, values ) * seconds;
		var type = states[stateName].Attribute( "type" );
		if ( type is not ("loop" or "mixloop" or "once" or "mix") )
			throw new InvalidDataException( $"Unsupported NPC animation state type: {stateName}/{type}" );
		var layers = states[stateName].Elements( "anim" )
			.Select( a => (Node: a, Weight: AnimationStateClips.Weight( a.Attribute( "weight" ), values )) )
			.Where( a => a.Weight > 0 ).Select( a =>
			{
				var animation = animations[a.Node.Attribute( "name" )];
				string mask = animation.Attribute( "blend_set" );
				if ( mask is null || !masks.TryGetValue( mask, out var weights ) )
					throw new InvalidDataException( $"Missing animation blend set: {stateName}/{mask}" );
				return new Layer( animation.Attribute( "file" ), a.Weight, weights );
			} ).ToArray();
		// An inherited exit selecting the same deterministic variant loops playback.
		var exits = hierarchy.Reverse().Select( s => s.Elements( "exit" ).ToArray() ).FirstOrDefault( e => e.Length > 0 ) ?? [];
		var repeat = exits.Select( e => (Node: e, Weight: AnimationStateClips.Weight( e.Attribute( "weight" ), values )) )
			.Where( e => e.Weight > 0 ).OrderByDescending( e => e.Weight ).FirstOrDefault();
		string exitState = repeat.Node?.Attribute( "name" );
		bool returnsToSelf = exitState is not null && (stateName == exitState || stateName.StartsWith( exitState + "/", StringComparison.Ordinal ))
			&& AnimationStateClips.ResolveState( exitState,
			states, animations.ToDictionary( a => a.Key, a => a.Value.Attribute( "file" ) ), values ).State == stateName;
		float exitBlend = 0;
		if ( states[stateName].Element( "exit" )?.Attribute( "name" ) is { } exit && states.TryGetValue( exit, out var target ) )
		{
			var transition = target.Elements( "from_group" ).FirstOrDefault( t =>
				stateName == t.Attribute( "name" ) || stateName.StartsWith( t.Attribute( "name" ) + "/", StringComparison.Ordinal ) );
			exitBlend = AnimationStateClips.Weight( transition?.Attribute( "blend" ) ?? target.Element( "default" )?.Attribute( "blend" ) ?? "0", values ) * seconds;
		}
		return new()
		{
			State = stateName, Source = source, Loop = type is "loop" or "mixloop" || returnsToSelf, Layers = layers, DefaultBlend = duration, ExitBlend = exitBlend,
			Transitions = hierarchy.Reverse().SelectMany( s => s.Elements( "from_group" ) )
				.Select( t => (t.Attribute( "name" ), AnimationStateClips.Weight( t.Attribute( "blend" ), values ) * seconds) ).ToArray()
		};
	}
}

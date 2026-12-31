using Sandbox.Animation;

namespace ModernWarfareTwo;

/// <summary>
/// An animation graph that blends to whichever clip its state parameter names. Clips don't run by themselves: each has a
/// parameter for how far along it is, so sounds and hits that go by the same clock can't get out of step.
/// </summary>
/// <param name="spares">Clips that are only for some places. They take turns in two states of the graph, or it would get far too big.</param>
/// <param name="prepare">Reads the clips ahead of time, on a worker thread.</param>
sealed class ClipGraph( string skeleton, (string Name, string Path)[] clips, Func<string, float> blendTo, Action prepare, (string Name, string Path)[] spares = null ) : ResourceLoader<GameMount>
{
	public const string State = "state";
	public static string TimeOf( string clip ) => $"time_{clip}";
	/// <summary>The two states for spare clips, and the parameters that say which clip each of them shows.</summary>
	public static string SpareState( int turn ) => $"spare_{turn}";
	public static string SpareClip( int turn ) => $"spare_clip_{turn}";
	const float SpareBlend = 0.15f;

	/// <summary>Load a graph without holding up the game: its animations are read on a worker thread first.</summary>
	public static async Task<Graph> LoadPreparedAsync( string path )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is ClipGraph loader && !loader._ready )
		{
			await GameTask.RunInThreadAsync( loader.Prepare );
			await GameTask.MainThread();
			loader._ready = true;
		}
		return Graph.Load( path );
	}

	bool _ready;

	void Prepare() => prepare();

	protected override object Load()
	{
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( skeleton ) );
		var state = builder.IdParameter( State, clips.Select( x => x.Name ).Concat( spares is null ? [] : new[] { SpareState( 0 ), SpareState( 1 ) } ).ToArray() );
		var times = clips.Select( x => builder.FloatParameter( TimeOf( x.Name ), 0, 1 ) ).ToArray();
		// Every parameter has to be there before anything else
		var spareTimes = (spares ?? []).Select( x => builder.FloatParameter( TimeOf( x.Name ), 0, 1 ) ).ToArray();
		var picks = spares is null ? [] : Enumerable.Range( 0, 2 ).Select( turn => builder.IdParameter( SpareClip( turn ), spares.Select( x => x.Name ).ToArray() ) ).ToArray();
		var machine = builder.StateMachine();
		var states = clips.Select( ( x, i ) => machine.AddState( builder.TimeControlledClip( Clip.Load( x.Path ), times[i], new() { SampleRootMotion = false } ) ) ).ToArray();
		var names = clips.Select( x => x.Name ).ToArray();
		if ( spares is not null )
		{
			var loaded = spares.Select( ( x, i ) => (x.Name, Clip: Clip.Load( x.Path ), Time: spareTimes[i]) ).ToArray();
			states = states.Concat( Enumerable.Range( 0, 2 ).Select( turn =>
			{
				var options = loaded.Select( x => (x.Name, builder.TimeControlledClip( x.Clip, x.Time, new() { SampleRootMotion = false } )) ).ToArray();
				return machine.AddState( builder.IdBasedSelector( picks[turn], options, builder.ReferencePose() ) );
			} ) ).ToArray();
			names = [.. names, SpareState( 0 ), SpareState( 1 )];
		}
		for ( int to = 0; to < states.Length; to++ )
		{
			var chosen = builder.IdCompare( state, names[to] );
			for ( int from = 0; from < states.Length; from++ )
				if ( from != to ) machine.AddTransition( states[from], states[to], chosen, new GraphBuilder.TransitionSettings { Duration = to < clips.Length ? blendTo( names[to] ) : SpareBlend } );
		}
		return builder.Create( machine.Build(), Path );
	}
}

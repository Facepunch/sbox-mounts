using Sandbox.Animation;

namespace BlackOps2;

/// <summary>
/// An animation graph that blends to whichever clip its state parameter names. Clips don't run by themselves: each has a
/// parameter for how far along it is, so sounds and hits that go by the same clock can't get out of step.
/// </summary>
/// <param name="prepare">Reads the clips ahead of time, on a worker thread.</param>
sealed class ClipGraph( string skeleton, (string Name, string Path)[] clips, Func<string, float> blendTo, Action prepare ) : ResourceLoader<GameMount>
{
	public const string State = "state";
	public static string TimeOf( string clip ) => $"time_{clip}";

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
		var state = builder.IdParameter( State, clips.Select( x => x.Name ).ToArray() );
		var times = clips.Select( x => builder.FloatParameter( TimeOf( x.Name ), 0, 1 ) ).ToArray();
		var machine = builder.StateMachine();
		var states = clips.Select( ( x, i ) => machine.AddState( builder.TimeControlledClip( Clip.Load( x.Path ), times[i], new() { SampleRootMotion = false } ) ) ).ToArray();
		for ( int to = 0; to < states.Length; to++ )
		{
			var chosen = builder.IdCompare( state, clips[to].Name );
			for ( int from = 0; from < states.Length; from++ )
				if ( from != to ) machine.AddTransition( states[from], states[to], chosen, new GraphBuilder.TransitionSettings { Duration = blendTo( clips[to].Name ) } );
		}
		return builder.Create( machine.Build(), Path );
	}
}

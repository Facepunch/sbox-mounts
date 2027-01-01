using Sandbox.Animation;
using static Sandbox.Animation.GraphBuilder.StateMachineBuilder;

namespace UnrealEngine5;

/// <summary>Play each slot as a native graph. Only trimmed segments or those with extra events need their own clip.</summary>
internal sealed class MontageLoader( Package package ) : ResourceLoader<GameMount>
{
	volatile MontageData data;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.AnimationClip;
		var montage = data;
		if ( montage is null || !name.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) ||
			!int.TryParse( name.AsSpan( 0, name.Length - 5 ), out int index ) || (uint)index >= montage.Segments.Count )
			return null;

		var animation = montage.Segments[index].Animation;
		return animation is null ? null : new AnimationLoader( animation, montage, index );
	}

	protected override object Load()
	{
		var data = new MontageData( new PackageData( Host.Pak, package ) );
		// Montage events use absolute time. An event on the second pass must only fire there.
		if ( data.Notifies.Count > 0 && data.Segments is [{ Loops: > 1 } repeated] )
		{
			if ( repeated.Loops > MaxStates ) throw new NotSupportedException( "Too many distinct montage passes." );
			data.Segments.Clear();
			for ( int i = 0; i < repeated.Loops; i++ )
				data.Segments.Add( repeated with { Start = i * data.Length / repeated.Loops, Loops = 1 } );
		}

		// Publish the complete segment list before requesting any derived clips.
		this.data = data;
		var clips = new Clip[data.Segments.Count];
		Skeleton skeleton = null;
		for ( int i = 0; i < clips.Length; i++ )
		{
			var segment = data.Segments[i];
			if ( segment.Animation is null ) continue;
			if ( segment.From == 0 && segment.Rate == 1 && (segment.Slot != 0 ||
				!data.Notifies.Any( n => n.Time + n.Duration >= segment.Start && n.Time <= segment.Start + segment.To )) )
			{
				var clip = Clip.Load( Host.ClipPath( segment.Animation ) );
				if ( clip is { IsError: false } && Math.Abs( clip.Duration - segment.To ) < 0.0001f ) clips[i] = clip;
			}

			clips[i] ??= Clip.Load( $"{Path}/{i}.anim" );
			if ( clips[i] is not { IsError: false } ) return null;
			skeleton ??= clips[i].Skeleton;
		}

		// Empty slots in the cooked game have no motion.
		if ( skeleton is null && data.Skeleton is not null ) skeleton = Skeleton.Load( Host.SkeletonPath( data.Skeleton ) );
		if ( skeleton is not { IsError: false } ) return null;
		var graph = Graph.Builder.WithSkeleton( skeleton );
		GraphBuilder.Node pose = null;
		foreach ( var slot in Enumerable.Range( 0, clips.Length ).Where( i => clips[i] is not null ).GroupBy( i => data.Segments[i].Slot ) )
		{
			var indices = slot.OrderBy( i => data.Segments[i].Start ).ToArray();
			var layer = Track( graph, clips, indices );
			int first = indices[0];
			if ( clips[first].IsAdditive )
			{
				var mode = Host.BlendMode( data.Segments[first].Animation );
				pose = graph.Layers( pose ?? graph.ReferencePose() ).AddLayer( layer, new() { BlendMode = mode } );
			}
			else pose = layer;
		}
		return graph.Create( pose ?? graph.ReferencePose(), Path );
	}

	GraphBuilder.Node Track( GraphBuilder graph, Clip[] clips, int[] indices )
	{
		if ( indices.Length == 1 && data.Segments[indices[0]].Loops == 1 )
			return graph.Clip( clips[indices[0]], new() { Speed = data.Rate, Looping = false } );

		// Preserve segment boundaries and root motion without expanding repeated clips into frames.
		var machine = graph.StateMachine();
		var cut = new GraphBuilder.TransitionSettings { Duration = 0 };
		State previous = null;
		GraphBuilder.Node done = null;
		foreach ( int i in indices )
		{
			int loops = data.Segments[i].Loops;
			var state = machine.AddState( graph.Clip( clips[i], new() { Speed = data.Rate, Looping = loops > 1 } ) );
			if ( previous is null ) machine.SetDefaultState( state );
			else machine.AddTransition( previous, state, done, cut );
			previous = state;
			if ( i == indices[^1] && loops == 1 ) break;
			done = loops == 1 ? machine.Completed( state ) : machine.TimeCondition( state, new()
			{
				Type = TimeComparisonType.TimeInState, Comparison = TimeComparison.GreaterThanEqual,
				Value = clips[i].Duration * loops / data.Rate
			} );
			if ( loops > 1 && i == indices[^1] )
			{
				var end = machine.AddState( graph.Pose( clips[i], new GraphBuilder.PoseSettings { FixedTime = 1 } ) );
				machine.AddTransition( state, end, done, cut );
			}
		}
		return machine;
	}
}

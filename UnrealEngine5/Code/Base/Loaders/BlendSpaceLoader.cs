using Sandbox.Animation;

namespace UnrealEngine5;

internal sealed class BlendSpaceLoader( Package package ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = new BlendSpaceData( new PackageData( Host.Pak, package ) );
		if ( Skeleton.Load( Host.SkeletonPath( data.Skeleton ) ) is not { IsError: false } skeleton )
			return null;

		var graph = Graph.Builder.WithSkeleton( skeleton );
		var points = data.Samples.Select( sample => sample.Point ).ToArray();
		var nodes = new GraphBuilder.Node[points.Length];
		if ( points.Length == 0 ) return null;

		GraphBuilder.Node Parameter( int index )
		{
			var axis = data.Axes[index];
			return graph.FloatParameter( axis.Name, axis.Min, axis.Max );
		}

		bool x = points.Any( p => p.x != points[0].x );
		bool y = points.Any( p => p.y != points[0].y );
		var horizontal = x ? Parameter( 0 ) : null;
		var vertical = y ? Parameter( 1 ) : null;
		for ( int i = 0; i < points.Length; i++ )
		{
			var sample = data.Samples[i];
			if ( Clip.Load( Host.ClipPath( sample.Animation ) ) is not { IsError: false } clip )
				return null;
			nodes[i] = graph.Clip( clip, new() { Speed = sample.Rate } );
		}

		var pose = nodes[0];
		if ( x && y )
		{
			if ( !GraphBuilder.TriangulateBlendSpace( points, out var triangles, out var hull ) ) return null;
			pose = graph.BlendSpace2D( horizontal, vertical, new GraphBuilder.BlendSpace2DSettings
			{
				Positions = points, Sources = nodes, Looping = true, HullIndices = hull,
				Indices = data.Triangles.Count == 0 ? triangles : data.Triangles
			} );
		}
		else if ( x || y )
		{
			var blend = graph.BlendSpace( horizontal ?? vertical );
			for ( int i = 0; i < points.Length; i++ ) blend.Add( x ? points[i].x : points[i].y, nodes[i] );
			pose = blend;
		}

		if ( data.MeshSpace )
			pose = graph.Layers( graph.ReferencePose() ).AddLayer( pose, new() { BlendMode = GraphBuilder.LayerBlendMode.ModelSpaceAdditive } );
		return graph.Create( pose, Path );
	}
}

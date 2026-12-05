namespace IdTech3.jedi;
/// <summary>Bone-local influence bounds used by s&box to cull an animated mesh.</summary>
public static class GhoulRenderBounds
{
	public static BBox[] Calculate( GlaSkeleton skeleton, GlmMesh.Surface[] surfaces )
	{
		var points = Enumerable.Range( 0, skeleton.Bones.Length ).Select( _ => new List<Vector3>() ).ToArray();
		foreach ( var vertex in surfaces.SelectMany( s => s.Vertices ) )
		{
			for ( int i = 0; i < vertex.Bones.Length; i++ )
			{
				if ( vertex.Weights[i] <= 0 )
					continue;
				int bone = vertex.Bones[i];
				var bind = skeleton.Bones[bone].Bind;
				// Import rotation cancels between the model-space point and bone bind transform.
				points[bone].Add( bind.Rotation.Inverse * (vertex.Position - bind.Position) );
			}
		}

		return points.Select( p =>
		{
			if ( p.Count == 0 )
				return new BBox( Vector3.Zero, Vector3.Zero );
			var bounds = BBox.FromPoints( p );
			// Small rounding margin, rather than a large artificial model-wide culling box.
			return new BBox( bounds.Mins - Vector3.One * .125f, bounds.Maxs + Vector3.One * .125f );
		} ).ToArray();
	}
}

namespace IWEngine;

/// <summary>Boxes around someone's limbs, so that bullets hit the body and not the air around it. Which points belong to which limb is up to each game's skeleton.</summary>
static class Limbs
{
	/// <summary>Share of a limb's points to leave out on each side, as straps stick out.</summary>
	const float Trim = 0.02f;
	const int FewestPoints = 12;

	/// <param name="points">Every limb's points from its own bone, by that bone's number.</param>
	public static Dictionary<string, BBox> Measure( BoneAt[] bones, Dictionary<int, List<Vector3>> points ) =>
		points.Where( x => x.Value.Count >= FewestPoints ).ToDictionary( x => bones[x.Key].Name, x => new BBox( Edge( x.Value, Trim ), Edge( x.Value, 1 - Trim ) ), StringComparer.OrdinalIgnoreCase );

	static Vector3 Edge( List<Vector3> points, float share )
	{
		int at = (int)((points.Count - 1) * share);
		return new( points.Select( p => p.x ).Order().ElementAt( at ), points.Select( p => p.y ).Order().ElementAt( at ), points.Select( p => p.z ).Order().ElementAt( at ) );
	}

	public static void AddTo( ModelBuilder builder, IReadOnlyDictionary<string, BBox> limbs )
	{
		var set = builder.AddHitboxSet();
		foreach ( var (name, box) in limbs )
		{
			var hitbox = set.AddBox( name, name, box ).WithSurface( "flesh" );
			// Other weapons in Sandbox count hits on boxes with this tag twice
			if ( name.EndsWith( "head" ) || name.EndsWith( "neck" ) ) hitbox.AddTag( "head" );
		}
	}

	/// <summary>Everything that makes a model someone who can be shot in different places and falls over.</summary>
	public static void AddBody( ModelBuilder builder, BoneAt[] bones, IReadOnlyCollection<MeshPiece> pieces, Dictionary<string, BBox> limbs )
	{
		AddTo( builder, limbs );
		ModelShapes.AddShape( builder, pieces, !BodyRagdoll.AddTo( builder, bones, limbs ) );
	}
}

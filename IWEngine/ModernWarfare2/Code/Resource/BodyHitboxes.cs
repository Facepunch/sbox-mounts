using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>Wraps a character's limbs in boxes, so bullets hit the body and not the air around it.</summary>
static class BodyHitboxes
{
	/// <summary>The bones that get a box. Smaller ones such as fingers belong to the nearest of these above them.</summary>
	static string[] Limbs => ["mainroot", "spine4", "head", "neck", "shoulder_le", "shoulder_ri", "elbow_le", "elbow_ri", "wrist_le", "wrist_ri",
		"hip_le", "hip_ri", "knee_le", "knee_ri", "ankle_le", "ankle_ri"];
	/// <summary>Share of a limb's points to leave out on each side, as straps and rags stick out.</summary>
	const float Trim = 0.02f;
	const int FewestPoints = 12;

	/// <summary>The size of every limb around its bone.</summary>
	public static Dictionary<string, BBox> Measure( ZoneBone[] bones, ModelPiece[] pieces )
	{
		var names = Limbs;
		var limbs = bones.Select( ( x, i ) => FindLimb( names, bones, i ) ).ToArray();
		// Armor hangs from the hips however high it is, so the torso goes by height
		int hips = Find( bones, "j_mainroot" ), belly = Find( bones, "j_spineupper" ), chest = Find( bones, "j_spine4" ), head = Find( bones, "j_head" );
		int torso( float height ) => head >= 0 && height > bones[head].Z ? head : belly >= 0 && chest >= 0 && height > bones[belly].Z ? chest : hips;
		var points = new Dictionary<int, List<Vector3>>();
		foreach ( var piece in pieces )
		{
			for ( int i = 0; i < piece.Vertices.Length; i++ )
			{
				if ( piece.Skins is null || limbs[piece.Skins[i].Bone0] is not (>= 0 and var limb) ) continue;
				if ( limb == hips ) limb = torso( piece.Vertices[i].Position.z );
				if ( !points.TryGetValue( limb, out var own ) ) points[limb] = own = [];
				own.Add( bones[limb].Place().PointToLocal( piece.Vertices[i].Position ) );
			}
		}

		return points.Where( x => x.Value.Count >= FewestPoints ).ToDictionary( x => bones[x.Key].Name, x => new BBox( Edge( x.Value, Trim ), Edge( x.Value, 1 - Trim ) ), StringComparer.OrdinalIgnoreCase );
	}

	public static void AddTo( ModelBuilder builder, IReadOnlyDictionary<string, BBox> limbs )
	{
		var set = builder.AddHitboxSet();
		foreach ( var (name, box) in limbs )
		{
			var hitbox = set.AddBox( name, name, box ).WithSurface( "flesh" );
			// Other weapons in Sandbox count hits on boxes with this tag twice
			if ( IsHead( name ) ) hitbox.AddTag( "head" );
		}
	}

	public static bool HasHead( ZoneBone[] bones ) => bones.Any( x => x.Name.Equals( "j_head", StringComparison.OrdinalIgnoreCase ) );

	static bool IsHead( string bone ) => bone.EndsWith( "head" ) || bone.EndsWith( "neck" );

	static int FindLimb( string[] names, ZoneBone[] bones, int bone )
	{
		while ( bone >= 0 && !names.Any( x => bones[bone].Name.Equals( "j_" + x, StringComparison.OrdinalIgnoreCase ) ) ) bone = bones[bone].Parent;
		return bone;
	}

	static int Find( ZoneBone[] bones, string name ) => Array.FindIndex( bones, x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	static Vector3 Edge( List<Vector3> points, float share )
	{
		int at = (int)((points.Count - 1) * share);
		return new( points.Select( p => p.x ).Order().ElementAt( at ), points.Select( p => p.y ).Order().ElementAt( at ), points.Select( p => p.z ).Order().ElementAt( at ) );
	}
}
